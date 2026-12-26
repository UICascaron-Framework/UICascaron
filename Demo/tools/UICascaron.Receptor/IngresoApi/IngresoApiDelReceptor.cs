using UICascaron.Core.Auth;
using System.Globalization;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using UICascaron.Core.Update;

namespace UICascaron.Receptor.IngresoApi;

/// <summary>
/// ADR-0002, pieza B — El receptor didáctico atiende el contrato del ingreso Api (--ingreso-api &lt;archivo de cuentas&gt;),
/// el mismo que usa el cascarón (Core/Auth/IngresoApi.cs):
///
///   POST /sesion/ingreso     {"usuario","clave"} → 200 sesión · 401 {"error":"credenciales"} · 429 + Retry-After
///   POST /sesion/renovacion  {"renovacion"}      → 200 sesión (rota) · 401 {"error":"renovacion"}
///   POST /sesion/cierre      {"renovacion"}      → 204
///   GET  /sesion/formas                          → 200 {"codigo","cuentaDelTelefono":false} (--formas-de-alta)
///   POST /sesion/alta        {"codigo","clave","equipo"} → 200 sesión · 400 {"error":"codigo"|"clave-corta"} · 403 · 429
///
/// y valida «Authorization: Bearer» de los pedidos de datos con un esquema propio: el «sub» es el id de la cuenta, así
/// POST /respuestas y los GET de respuestas guardan y filtran por dueño igual que con --oidc-emisor.
/// NO es una referencia para producción (ADR-0002 §5): tokens en memoria, cuentas en un archivo.
/// </summary>
internal static class IngresoApiDelReceptor
{
    public const string Esquema = "ingreso-api";

    /// <summary>Registra las cuentas, las sesiones y el esquema de autenticación del token propio.</summary>
    public static void Configurar(WebApplicationBuilder builder, string archivoDeCuentas, IReloj reloj)
    {
        var cuentas = CuentasDelReceptor.Leer(archivoDeCuentas);
        if (cuentas.Cantidad == 0)
            throw new InvalidOperationException(
                $"--ingreso-api: {archivoDeCuentas} no tiene cuentas. Creá una con: uicascaron-receptor cuenta-nueva --cuentas {archivoDeCuentas} --usuario <usuario>");
        // El PO, 20/12/2026 — Las formas de la primera entrada las habilita el administrador; hoy sólo «codigo» (la
        // cuenta del teléfono, pieza C, no va en esta versión).
        var formas = (builder.Configuration["formas-de-alta"] ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (formas.FirstOrDefault(f => f != "codigo") is { } otra)
            throw new InvalidOperationException($"--formas-de-alta: «{otra}» no es una forma disponible. Hoy sólo «codigo» (la cuenta del teléfono todavía no existe).");
        // NIST SP 800-63B-4 §3.1.1.2: 15 si la clave es el único factor; 8 sólo si va junto con otro factor.
        var claveMinima = CodigoDeAlta.ClaveMinimaPorDefecto;
        if (builder.Configuration["clave-minima"] is { } texto
            && (!int.TryParse(texto, NumberStyles.None, CultureInfo.InvariantCulture, out claveMinima) || claveMinima is < 8 or > 64))
            throw new InvalidOperationException($"--clave-minima: «{texto}» no sirve. Va de 8 a 64 (15 por defecto; 8 sólo si la clave se usa junto con otro factor).");
        builder.Services.AddSingleton(new SesionesDelReceptor(cuentas, reloj, formas.Contains("codigo"), claveMinima));
        builder.Services.AddAuthentication(Esquema).AddScheme<AuthenticationSchemeOptions, ValidacionDelToken>(Esquema, null);
    }

    public static void Mapear(WebApplication app, SesionesDelReceptor sesiones)
    {
        // RFC 6749 §5.1 y §5.2 — Las respuestas de /sesion/* (también 401 y 429) no se guardan en ningún caché.
        app.Use(async (http, siguiente) =>
        {
            if (http.Request.Path.StartsWithSegments("/sesion")) http.Response.Headers.CacheControl = "no-store";
            await siguiente();
        });
        app.MapPost("/sesion/ingreso", async (HttpContext http) =>
        {
            var cuerpo = await LeerAsync(http);
            var (resultado, sesion, esperar) = sesiones.Ingresar(Texto(cuerpo, "usuario"), Texto(cuerpo, "clave"), Texto(cuerpo, "equipo"));
            switch (resultado)
            {
                case ResultadoDelIngreso.Aceptado:
                    app.Logger.LogInformation("ingreso api: entró {Usuario}", sesion!.UsuarioId);
                    return Sesion(http, sesion);
                case ResultadoDelIngreso.Frenado:
                    // RFC 6585 §4 — «MAY include a Retry-After header indicating how long to wait».
                    http.Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(esperar.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
                    app.Logger.LogWarning("ingreso api: demasiados intentos fallidos; frenado {Segundos} s", (int)esperar.TotalSeconds);
                    return Results.Json(new { error = "demasiados-intentos" }, statusCode: StatusCodes.Status429TooManyRequests);
                default:
                    // El mismo 401 para usuario o clave mal. Nada de lo que mandó la persona va al registro.
                    app.Logger.LogInformation("ingreso api: credenciales rechazadas");
                    return Results.Json(new { error = "credenciales" }, statusCode: StatusCodes.Status401Unauthorized);
            }
        });

        // Público: el teléfono lo consulta al mostrar la pantalla de ingreso.
        app.MapGet("/sesion/formas", () => Results.Json(new { codigo = sesiones.Formas.Codigo, cuentaDelTelefono = false }));

        app.MapPost("/sesion/alta", async (HttpContext http) =>
        {
            var cuerpo = await LeerAsync(http);
            var (resultado, sesion, esperar) = sesiones.Canjear(Texto(cuerpo, "codigo"), Texto(cuerpo, "clave"), Texto(cuerpo, "equipo"));
            switch (resultado)
            {
                case ResultadoDelAlta.Aceptado:
                    app.Logger.LogInformation("ingreso api: alta con código de {Usuario}", sesion!.UsuarioId);
                    return Sesion(http, sesion);
                case ResultadoDelAlta.Frenado:
                    http.Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(esperar.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
                    app.Logger.LogWarning("ingreso api: demasiados códigos fallidos; frenado {Segundos} s", (int)esperar.TotalSeconds);
                    return Results.Json(new { error = "demasiados-intentos" }, statusCode: StatusCodes.Status429TooManyRequests);
                case ResultadoDelAlta.NoHabilitada:
                    return Results.Json(new { error = "forma-no-habilitada" }, statusCode: StatusCodes.Status403Forbidden);
                case ResultadoDelAlta.ClaveCorta:
                    return Results.Json(new { error = "clave-corta", minimo = sesiones.ClaveMinima }, statusCode: StatusCodes.Status400BadRequest);
                default:
                    // El mismo 400 para vencido, usado, reemplazado o inexistente. El código no va al registro.
                    app.Logger.LogInformation("ingreso api: código de alta rechazado");
                    return Results.Json(new { error = "codigo" }, statusCode: StatusCodes.Status400BadRequest);
            }
        });

        app.MapPost("/sesion/renovacion", async (HttpContext http) =>
            sesiones.Renovar(Texto(await LeerAsync(http), "renovacion")) is { } sesion
                ? Sesion(http, sesion)
                : Results.Json(new { error = "renovacion" }, statusCode: StatusCodes.Status401Unauthorized));

        app.MapPost("/sesion/cierre", async (HttpContext http) =>
        {
            sesiones.Cerrar(Texto(await LeerAsync(http), "renovacion"));
            return Results.NoContent();
        });

        app.Logger.LogInformation("receptor: ingreso Api activo (/sesion/ingreso, /sesion/renovacion, /sesion/cierre, /sesion/formas, /sesion/alta; código de alta {Codigo}); POST /respuestas exige su token", sesiones.Formas.Codigo ? "habilitado" : "no habilitado");
    }

    /// <summary>200 con la forma del contrato. RFC 6749 §5.1: una respuesta con tokens lleva Cache-Control: no-store.</summary>
    private static IResult Sesion(HttpContext http, SesionEmitida s)
    {
        http.Response.Headers.CacheControl = "no-store";
        return Results.Json(new
        {
            accessToken = s.AccessToken,
            expiraEn = s.ExpiraEn,
            renovacion = s.Renovacion,
            renovacionExpiraEn = s.RenovacionExpiraEn,
            usuario = new { id = s.UsuarioId, nombre = s.Nombre }
        });
    }

    private static async Task<JsonElement?> LeerAsync(HttpContext http)
    {
        try
        {
            using var documento = await JsonDocument.ParseAsync(http.Request.Body, cancellationToken: http.RequestAborted);
            return documento.RootElement.ValueKind == JsonValueKind.Object ? documento.RootElement.Clone() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Texto(JsonElement? cuerpo, string nombre) =>
        cuerpo is { } c && c.TryGetProperty(nombre, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    /// <summary>Authorization: Bearer {accessToken} → «sub» (id de la cuenta) y «preferred_username» (su nombre).</summary>
    private sealed class ValidacionDelToken(IOptionsMonitor<AuthenticationSchemeOptions> opciones, ILoggerFactory registro, UrlEncoder codificador, SesionesDelReceptor sesiones)
        : AuthenticationHandler<AuthenticationSchemeOptions>(opciones, registro, codificador)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var encabezado = Request.Headers.Authorization.ToString();
            if (!encabezado.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) return Task.FromResult(AuthenticateResult.NoResult());
            if (sesiones.Validar(encabezado["Bearer ".Length..].Trim()) is not { } identidad)
                return Task.FromResult(AuthenticateResult.Fail("token vencido, revocado o desconocido"));
            var claims = new List<Claim> { new("sub", identidad.UsuarioId) };
            if (identidad.Nombre is { } nombre) claims.Add(new Claim("preferred_username", nombre));
            var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, Esquema, "preferred_username", null));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Esquema)));
        }
    }
}
