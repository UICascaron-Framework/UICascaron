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

    /// <summary>El esquema de la credencial del teléfono: «Authorization: Equipo &lt;credencial&gt;» (el PO, 21/12/2026, K3 1).</summary>
    public const string EsquemaDeEquipo = "credencial-de-equipo";
    public const string PrefijoDeEquipo = "Equipo ";

    /// <summary>El claim que marca una identidad que viene de la credencial del teléfono: sólo vale en los puntos de subida.</summary>
    public const string ClaimDeEquipo = "credencial-de-equipo";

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
        var dias = SesionesDelReceptor.DiasDeLaCredencialPorDefecto;
        if (builder.Configuration["credencial-dias"] is { } textoDias
            && (!int.TryParse(textoDias, NumberStyles.None, CultureInfo.InvariantCulture, out dias) || dias < 1))
            throw new InvalidOperationException($"--credencial-dias: «{textoDias}» no sirve. Son días enteros, desde 1 (180 por defecto).");
        builder.Services.AddSingleton(new SesionesDelReceptor(cuentas, reloj, formas.Contains("codigo"), claveMinima) { VidaDeLaCredencial = TimeSpan.FromDays(dias) });
        builder.Services.AddAuthentication(Esquema)
            .AddScheme<AuthenticationSchemeOptions, ValidacionDelToken>(Esquema, null)
            .AddScheme<AuthenticationSchemeOptions, ValidacionDeLaCredencial>(EsquemaDeEquipo, null);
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

        // El PO, 21/12/2026, K3 1 — La credencial propia del teléfono, para que el envío siga con la app cerrada. La pide
        // una sesión con cuenta (no otra credencial: la política común la rechaza con 403) para el equipo del cuerpo, que
        // tiene que ser el de la sesión si ésta lo trae. Pedirla otra vez reemplaza la anterior.
        app.MapPost("/sesion/credencial-de-equipo", async (HttpContext http) =>
        {
            var equipo = Texto(await LeerAsync(http), "equipo")?.Trim();
            if (string.IsNullOrEmpty(equipo)) return Results.Json(new { error = "equipo" }, statusCode: StatusCodes.Status400BadRequest);
            if (http.User.FindFirst("equipo")?.Value is { Length: > 0 } deLaSesion && deLaSesion != equipo)
                return Results.Json(new { error = "equipo" }, statusCode: StatusCodes.Status403Forbidden);
            if (sesiones.EmitirCredencial(http.User.FindFirst("sub")!.Value, equipo) is not { } credencial)
                return Results.Json(new { error = "cuenta" }, statusCode: StatusCodes.Status401Unauthorized);
            app.Logger.LogInformation("ingreso api: credencial de equipo emitida para {Usuario}", http.User.FindFirst("sub")!.Value);
            return Results.Json(new { credencial });
        }).RequireAuthorization(AutenticacionDelReceptor.Politica);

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
            return Task.FromResult(AuthenticateResult.Success(Ticket(identidad, Esquema)));
        }
    }

    private static AuthenticationTicket Ticket(IdentidadDelToken identidad, string esquema)
    {
        var claims = new List<Claim> { new("sub", identidad.UsuarioId) };
        if (identidad.Nombre is { } nombre) claims.Add(new Claim("preferred_username", nombre));
        if (identidad.Equipo is { Length: > 0 } equipo) claims.Add(new Claim("equipo", equipo));
        if (esquema == EsquemaDeEquipo) claims.Add(new Claim(ClaimDeEquipo, "subida"));
        return new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims, esquema, "preferred_username", null)), esquema);
    }

    /// <summary>Authorization: Equipo — la credencial del teléfono. Autentica, pero sólo la política de subida la acepta.</summary>
    private sealed class ValidacionDeLaCredencial(IOptionsMonitor<AuthenticationSchemeOptions> opciones, ILoggerFactory registro, UrlEncoder codificador, SesionesDelReceptor sesiones)
        : AuthenticationHandler<AuthenticationSchemeOptions>(opciones, registro, codificador)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var encabezado = Request.Headers.Authorization.ToString();
            if (!encabezado.StartsWith(PrefijoDeEquipo, StringComparison.OrdinalIgnoreCase)) return Task.FromResult(AuthenticateResult.NoResult());
            return Task.FromResult(sesiones.ValidarCredencial(encabezado[PrefijoDeEquipo.Length..].Trim()) is { } identidad
                ? AuthenticateResult.Success(Ticket(identidad, EsquemaDeEquipo))
                : AuthenticateResult.Fail("credencial de equipo vencida, revocada o desconocida"));
        }
    }
}
