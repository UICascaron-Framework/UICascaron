using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace UICascaron.Core.Auth;

// ADR-0002, pieza B — Ingreso sencillo «Api» (-p:FcIngreso=Api): usuario y clave contra la API del producto, que es la
// dueña de sus cuentas y emite su propio token de sesión, con vencimiento, renovación y el identificador estable del
// usuario. No hay canje de clave contra un emisor OIDC (RFC 9700 §2.4: el password grant «MUST NOT be used»).
//
// El contrato del lado del teléfono es fijo (el contenido, el receptor didáctico y los documentos lo usan tal cual):
//   POST {api}/sesion/ingreso     {"usuario","clave"} → 200 SesionDeLaApi · 401 {"error":"credenciales"} · 429 + Retry-After
//   POST {api}/sesion/renovacion  {"renovacion"}      → 200 SesionDeLaApi (rota la renovación) · 401 = rechazada
//   POST {api}/sesion/cierre      {"renovacion"}      → 204, de mejor esfuerzo
//   200 = {"accessToken","expiraEn"(s),"renovacion","renovacionExpiraEn"(s),"usuario":{"id","nombre"}}
// Los pedidos de datos llevan Authorization: Bearer {accessToken}. El token y la renovación viven en memoria (o la
// renovación sellada en el cofre con el desbloqueo activado) y NUNCA cruzan el puente.

/// <summary>Lo que el cascarón sabe de la API del producto, fijado al compilar (-p:FcApiUrl, por defecto -p:FcReceptorUrl).</summary>
/// <param name="Base">Raíz de la API; las rutas de la sesión se resuelven contra ella.</param>
public sealed record ConfiguracionApi(Uri Base);

/// <summary>Respuesta 200 del ingreso o de la renovación. El ToString no muestra el token ni la renovación.</summary>
/// <param name="AccessToken">Va en Authorization: Bearer. Sólo en memoria.</param>
/// <param name="ExpiraEn">Vencimiento del token (ahora + expiraEn).</param>
/// <param name="Renovacion">NUNCA cruza el puente. Sólo en memoria o sellada en el cofre.</param>
/// <param name="RenovacionExpiraEn">Vencimiento de la renovación (ahora + renovacionExpiraEn).</param>
/// <param name="UsuarioId">Identificador estable del usuario: el dueño de lo pendiente es «api:{id}».</param>
/// <param name="UsuarioNombre">Lo que se muestra a la persona.</param>
public sealed record SesionDeLaApi(
    string AccessToken, DateTimeOffset ExpiraEn, string Renovacion, DateTimeOffset RenovacionExpiraEn, string UsuarioId, string? UsuarioNombre)
{
    /// <summary>La misma forma que usa la sesión para los dos modos con cuenta (sin id_token: la identidad ya viene acá).</summary>
    public RespuestaDeTokens ComoTokens() => new(AccessToken, Renovacion, null, ExpiraEn, RenovacionExpiraEn);

    // Un registro de bitácora con este objeto no debe llevar secretos.
    private bool PrintMembers(StringBuilder texto)
    {
        texto.Append(CultureInfo.InvariantCulture, $"UsuarioId = {UsuarioId}, ExpiraEn = {ExpiraEn:O}, RenovacionExpiraEn = {RenovacionExpiraEn:O}");
        return true;
    }
}

/// <summary>Por qué la API dijo que no (y no fue una falla de red o del servidor).</summary>
public enum RechazoDeLaApi
{
    /// <summary>401 al ingreso: usuario o clave mal (la API no dice cuál).</summary>
    Credenciales,

    /// <summary>429: demasiados intentos (RFC 6585 §4); <see cref="RechazoDeLaApiException.ReintentarEn"/> sale de Retry-After.</summary>
    DemasiadosIntentos,

    /// <summary>401 a la renovación: la API la revocó o venció. La sesión pasa a Revocada o Vencida.</summary>
    RenovacionRechazada
}

/// <summary>La API contestó un rechazo del contrato. El mensaje no lleva nada que haya mandado la API ni la clave.</summary>
public sealed class RechazoDeLaApiException(RechazoDeLaApi motivo, TimeSpan? reintentarEn = null)
    : Exception($"La API rechazó el pedido: {motivo}.")
{
    public RechazoDeLaApi Motivo { get; } = motivo;

    /// <summary>Sólo con <see cref="RechazoDeLaApi.DemasiadosIntentos"/>: cuánto esperar, si la API mandó Retry-After.</summary>
    public TimeSpan? ReintentarEn { get; } = reintentarEn;
}

/// <summary>Las piezas puras del contrato (rutas, cuerpos, lectura de respuestas), para probarlas en Core.Tests/Auth.</summary>
public static class ContratoDeLaApi
{
    public const string RutaDelIngreso = "sesion/ingreso";
    public const string RutaDeLaRenovacion = "sesion/renovacion";
    public const string RutaDelCierre = "sesion/cierre";

    /// <summary>Prefijo del dueño de lo pendiente con el ingreso Api: «api:{usuario.id}».</summary>
    public const string PrefijoDelDueno = "api:";

    /// <summary>La URL de una ruta de la sesión; la base puede tener o no la barra final.</summary>
    public static Uri Url(ConfiguracionApi configuracion, string ruta) =>
        new(new Uri(configuracion.Base.OriginalString.TrimEnd('/') + "/"), ruta);

    /// <summary>{"usuario","clave"}. La clave vive lo que dura el POST: no se registra ni se guarda.</summary>
    public static string CuerpoDelIngreso(string usuario, string clave) =>
        JsonSerializer.Serialize(new Dictionary<string, string>(StringComparer.Ordinal) { ["usuario"] = usuario, ["clave"] = clave });

    /// <summary>{"renovacion"}: el mismo cuerpo para la renovación y para el cierre.</summary>
    public static string CuerpoConRenovacion(string renovacion) =>
        JsonSerializer.Serialize(new Dictionary<string, string>(StringComparer.Ordinal) { ["renovacion"] = renovacion });

    /// <summary>Lee la respuesta 200. Lo que falte o no tenga su tipo es <see cref="FormatException"/> (una falla, no un rechazo).</summary>
    public static SesionDeLaApi LeerSesion(string json, DateTimeOffset ahora)
    {
        using var documento = JsonDocument.Parse(json);
        var r = documento.RootElement;
        if (r.ValueKind != JsonValueKind.Object) throw new FormatException("La respuesta de la API no es un objeto.");
        var usuario = r.TryGetProperty("usuario", out var u) && u.ValueKind == JsonValueKind.Object
            ? u : throw new FormatException("La respuesta de la API no trae usuario.");
        return new SesionDeLaApi(
            TextoObligatorio(r, "accessToken"),
            ahora.AddSeconds(SegundosObligatorios(r, "expiraEn")),
            TextoObligatorio(r, "renovacion"),
            ahora.AddSeconds(SegundosObligatorios(r, "renovacionExpiraEn")),
            TextoObligatorio(usuario, "id"),
            usuario.TryGetProperty("nombre", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null);
    }

    /// <summary>Retry-After en segundos o como fecha HTTP (RFC 9110 §10.2.3). null si no vino o no se entiende.</summary>
    public static TimeSpan? LeerRetryAfter(RetryConditionHeaderValue? encabezado, DateTimeOffset ahora) =>
        encabezado switch
        {
            { Delta: { } delta } => delta,
            { Date: { } fecha } => fecha > ahora ? fecha - ahora : TimeSpan.Zero,
            _ => null
        };

    private static string TextoObligatorio(JsonElement e, string nombre) =>
        e.TryGetProperty(nombre, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } texto
            ? texto
            : throw new FormatException($"La respuesta de la API no trae «{nombre}».");

    private static double SegundosObligatorios(JsonElement e, string nombre) =>
        e.TryGetProperty(nombre, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var s) && s > 0
            ? s
            : throw new FormatException($"La respuesta de la API no trae «{nombre}» en segundos.");
}

/// <summary>
/// ADR-0002, pieza B — El transporte del ingreso Api. Quien lo crea le pasa el HttpClient (en el cascarón, con el
/// registro de Diagnóstico y SIN el manejador de la sesión: estos pedidos no llevan el token de datos). Ni esta clase
/// ni el HttpClient registran cuerpos: la clave y la renovación sólo viajan en el cuerpo del POST.
/// </summary>
/// <param name="hora">ADR-0004, regla 5 — La hora con que se calculan los vencimientos: la del servidor. Sin ella, la del teléfono.</param>
public sealed class ClienteDeLaApi(HttpClient http, ConfiguracionApi configuracion, Func<DateTimeOffset>? hora = null)
{
    public ConfiguracionApi Configuracion { get; } = configuracion;

    /// <summary>POST {api}/sesion/ingreso. 401 → <see cref="RechazoDeLaApi.Credenciales"/>; 429 → <see cref="RechazoDeLaApi.DemasiadosIntentos"/>.</summary>
    public Task<SesionDeLaApi> IngresarAsync(string usuario, string clave, CancellationToken ct) =>
        PostearSesionAsync(ContratoDeLaApi.RutaDelIngreso, ContratoDeLaApi.CuerpoDelIngreso(usuario, clave), RechazoDeLaApi.Credenciales, ct);

    /// <summary>POST {api}/sesion/renovacion. La renovación vieja deja de valer. 401 → <see cref="RechazoDeLaApi.RenovacionRechazada"/>.</summary>
    public Task<SesionDeLaApi> RenovarAsync(string renovacion, CancellationToken ct) =>
        PostearSesionAsync(ContratoDeLaApi.RutaDeLaRenovacion, ContratoDeLaApi.CuerpoConRenovacion(renovacion), RechazoDeLaApi.RenovacionRechazada, ct);

    /// <summary>POST {api}/sesion/cierre. De mejor esfuerzo: devuelve el código HTTP y no interpreta la respuesta.</summary>
    public async Task<int> CerrarAsync(string renovacion, CancellationToken ct)
    {
        using var cuerpo = new StringContent(ContratoDeLaApi.CuerpoConRenovacion(renovacion), Encoding.UTF8, "application/json");
        using var respuesta = await http.PostAsync(ContratoDeLaApi.Url(Configuracion, ContratoDeLaApi.RutaDelCierre), cuerpo, ct).ConfigureAwait(false);
        return (int)respuesta.StatusCode;
    }

    private async Task<SesionDeLaApi> PostearSesionAsync(string ruta, string json, RechazoDeLaApi siEs401, CancellationToken ct)
    {
        using var cuerpo = new StringContent(json, Encoding.UTF8, "application/json");
        using var respuesta = await http.PostAsync(ContratoDeLaApi.Url(Configuracion, ruta), cuerpo, ct).ConfigureAwait(false);
        var ahora = hora?.Invoke() ?? DateTimeOffset.UtcNow;
        switch (respuesta.StatusCode)
        {
            case HttpStatusCode.OK:
                return ContratoDeLaApi.LeerSesion(await respuesta.Content.ReadAsStringAsync(ct).ConfigureAwait(false), ahora);
            case HttpStatusCode.Unauthorized:
                throw new RechazoDeLaApiException(siEs401);
            case HttpStatusCode.TooManyRequests:
                throw new RechazoDeLaApiException(RechazoDeLaApi.DemasiadosIntentos, ContratoDeLaApi.LeerRetryAfter(respuesta.Headers.RetryAfter, ahora));
            default:
                // Otra cosa (5xx, 404, el HTML de un proxy) es una falla: la sesión no cambia por eso.
                throw new HttpRequestException($"La API contestó HTTP {(int)respuesta.StatusCode}.", null, respuesta.StatusCode);
        }
    }
}
