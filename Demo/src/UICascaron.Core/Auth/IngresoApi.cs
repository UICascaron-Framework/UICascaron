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
    RenovacionRechazada,

    /// <summary>400 al canje del código de alta: venció, se usó, fue reemplazado o no existe (la API no dice cuál).</summary>
    CodigoDeAlta,

    /// <summary>400 {"error":"clave-corta"} al canje: la clave nueva no llega al mínimo del receptor, que viene en «minimo».</summary>
    ClaveCorta,

    /// <summary>403 al canje: el servidor no habilitó el ingreso con código de alta.</summary>
    FormaNoHabilitada
}

/// <summary>La API contestó un rechazo del contrato. El mensaje no lleva nada que haya mandado la API ni la clave.</summary>
public sealed class RechazoDeLaApiException(RechazoDeLaApi motivo, TimeSpan? reintentarEn = null, int? minimoDeLaClave = null)
    : Exception($"La API rechazó el pedido: {motivo}.")
{
    public RechazoDeLaApi Motivo { get; } = motivo;

    /// <summary>Sólo con <see cref="RechazoDeLaApi.DemasiadosIntentos"/>: cuánto esperar, si la API mandó Retry-After.</summary>
    public TimeSpan? ReintentarEn { get; } = reintentarEn;

    /// <summary>Sólo con <see cref="RechazoDeLaApi.ClaveCorta"/>: el largo mínimo que mandó el receptor en «minimo».</summary>
    public int? MinimoDeLaClave { get; } = minimoDeLaClave;
}

/// <summary>Las piezas puras del contrato (rutas, cuerpos, lectura de respuestas), para probarlas en Core.Tests/Auth.</summary>
public static class ContratoDeLaApi
{
    /// <summary>
    /// El 400 del canje: {"error":"clave-corta","minimo":N} se distingue y trae el mínimo del receptor; cualquier otro
    /// cuerpo (vencido, usado, reemplazado, inexistente o ilegible) es el mismo código que no sirve.
    /// </summary>
    public static RechazoDeLaApiException LeerRechazoDelAlta(string cuerpo)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(cuerpo);
            var raiz = doc.RootElement;
            if (raiz.ValueKind == System.Text.Json.JsonValueKind.Object
                && raiz.TryGetProperty("error", out var error) && error.ValueKind == System.Text.Json.JsonValueKind.String
                && error.GetString() == "clave-corta")
            {
                int? minimo = raiz.TryGetProperty("minimo", out var m) && m.ValueKind == System.Text.Json.JsonValueKind.Number
                    && m.TryGetInt32(out var n) && n is > 0 and <= 1024 ? n : null;
                return new RechazoDeLaApiException(RechazoDeLaApi.ClaveCorta, minimoDeLaClave: minimo);
            }
        }
        catch (System.Text.Json.JsonException)
        {
        }
        return new RechazoDeLaApiException(RechazoDeLaApi.CodigoDeAlta);
    }

    public const string RutaDelIngreso = "sesion/ingreso";
    public const string RutaDeLaRenovacion = "sesion/renovacion";
    public const string RutaDelCierre = "sesion/cierre";
    /// <summary>La primera entrada con código de alta (el PO, 20/12/2026; PrimeraEntrada.cs).</summary>
    public const string RutaDelAlta = "sesion/alta";
    public const string RutaDeLasFormas = "sesion/formas";
    /// <summary>La credencial propia del teléfono, que sólo sirve para subir (el PO, 21/12/2026, K3 1).</summary>
    public const string RutaDeLaCredencial = "sesion/credencial-de-equipo";
    /// <summary>El esquema con que la credencial va en «Authorization» (el token de la sesión va como «Bearer»).</summary>
    public const string EsquemaDeLaCredencial = "Equipo";

    /// <summary>Prefijo del dueño de lo pendiente con el ingreso Api: «api:{usuario.id}».</summary>
    public const string PrefijoDelDueno = "api:";

    /// <summary>La URL de una ruta de la sesión; la base puede tener o no la barra final.</summary>
    public static Uri Url(ConfiguracionApi configuracion, string ruta) =>
        new(new Uri(configuracion.Base.OriginalString.TrimEnd('/') + "/"), ruta);

    /// <summary>{"usuario","clave"}. La clave vive lo que dura el POST: no se registra ni se guarda.</summary>
    /// El equipo (el id estable de la instalación) va para la traza de ingresos y la revocación por equipo.
    public static string CuerpoDelIngreso(string usuario, string clave, string? equipo = null) =>
        JsonSerializer.Serialize(ConEquipo(new Dictionary<string, string>(StringComparer.Ordinal) { ["usuario"] = usuario, ["clave"] = clave }, equipo));

    /// <summary>{"codigo","clave","equipo"}: el canje del código de alta. La clave, como en el ingreso, vive lo que dura el POST.</summary>
    public static string CuerpoDelAlta(string codigo, string clave, string? equipo) =>
        JsonSerializer.Serialize(ConEquipo(new Dictionary<string, string>(StringComparer.Ordinal) { ["codigo"] = codigo, ["clave"] = clave }, equipo));

    private static Dictionary<string, string> ConEquipo(Dictionary<string, string> cuerpo, string? equipo)
    {
        if (!string.IsNullOrEmpty(equipo)) cuerpo["equipo"] = equipo;
        return cuerpo;
    }

    /// <summary>{"equipo"}: el pedido de la credencial del teléfono.</summary>
    public static string CuerpoDeLaCredencial(string equipo) =>
        JsonSerializer.Serialize(new Dictionary<string, string>(StringComparer.Ordinal) { ["equipo"] = equipo });

    /// <summary>Lee {"credencial"}; si falta o no es texto, <see cref="FormatException"/>.</summary>
    public static string LeerCredencial(string json)
    {
        using var documento = JsonDocument.Parse(json);
        return documento.RootElement.ValueKind == JsonValueKind.Object
               && documento.RootElement.TryGetProperty("credencial", out var c) && c.ValueKind == JsonValueKind.String
               && c.GetString() is { Length: > 0 } credencial
            ? credencial
            : throw new FormatException("La respuesta de la credencial no trae «credencial».");
    }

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
    public Task<SesionDeLaApi> IngresarAsync(string usuario, string clave, CancellationToken ct, string? equipo = null) =>
        PostearSesionAsync(ContratoDeLaApi.RutaDelIngreso, ContratoDeLaApi.CuerpoDelIngreso(usuario, clave, equipo), RechazoDeLaApi.Credenciales, ct);

    /// <summary>
    /// POST {api}/sesion/alta: canjea el código de alta y fija la clave que eligió la persona. 400 → <see cref="RechazoDeLaApi.CodigoDeAlta"/>
    /// o <see cref="RechazoDeLaApi.ClaveCorta"/>; 403 → <see cref="RechazoDeLaApi.FormaNoHabilitada"/>; 429 → <see cref="RechazoDeLaApi.DemasiadosIntentos"/>.
    /// </summary>
    public Task<SesionDeLaApi> CanjearCodigoAsync(string codigo, string clave, string? equipo, CancellationToken ct) =>
        PostearSesionAsync(ContratoDeLaApi.RutaDelAlta, ContratoDeLaApi.CuerpoDelAlta(codigo, clave, equipo), RechazoDeLaApi.CodigoDeAlta, ct);

    /// <summary>GET {api}/sesion/formas. Sin red o con una respuesta que no se entiende, <see cref="FormasDeAlta.SinRed"/>: el servidor decide al canjear.</summary>
    public async Task<FormasDeAlta> ConsultarFormasAsync(CancellationToken ct)
    {
        try
        {
            using var respuesta = await http.GetAsync(ContratoDeLaApi.Url(Configuracion, ContratoDeLaApi.RutaDeLasFormas), ct).ConfigureAwait(false);
            return respuesta.StatusCode == HttpStatusCode.OK
                ? FormasDeAlta.Leer(await respuesta.Content.ReadAsStringAsync(ct).ConfigureAwait(false))
                : FormasDeAlta.SinRed;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or IOException
                                       || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            return FormasDeAlta.SinRed;
        }
    }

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

    /// <summary>
    /// POST {api}/sesion/credencial-de-equipo con el token de una sesión con cuenta: la credencial propia del teléfono
    /// para ese equipo, que reemplaza la anterior (el PO, 21/12/2026, K3 1). 401 → <see cref="RechazoDeLaApi.RenovacionRechazada"/>
    /// (la sesión ya no vale); otra cosa, una falla.
    /// </summary>
    public async Task<string> PedirCredencialAsync(string accessToken, string equipo, CancellationToken ct)
    {
        using var pedido = new HttpRequestMessage(HttpMethod.Post, ContratoDeLaApi.Url(Configuracion, ContratoDeLaApi.RutaDeLaCredencial))
        {
            Content = new StringContent(ContratoDeLaApi.CuerpoDeLaCredencial(equipo), Encoding.UTF8, "application/json")
        };
        pedido.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using var respuesta = await http.SendAsync(pedido, ct).ConfigureAwait(false);
        return respuesta.StatusCode switch
        {
            HttpStatusCode.OK => ContratoDeLaApi.LeerCredencial(await respuesta.Content.ReadAsStringAsync(ct).ConfigureAwait(false)),
            HttpStatusCode.Unauthorized => throw new RechazoDeLaApiException(RechazoDeLaApi.RenovacionRechazada),
            _ => throw new HttpRequestException($"La API contestó HTTP {(int)respuesta.StatusCode}.", null, respuesta.StatusCode)
        };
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
            case HttpStatusCode.BadRequest when ruta == ContratoDeLaApi.RutaDelAlta:
                // El mismo 400 para vencido, usado, reemplazado o inexistente; sólo la clave corta se distingue.
                throw ContratoDeLaApi.LeerRechazoDelAlta(await respuesta.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            case HttpStatusCode.Forbidden when ruta == ContratoDeLaApi.RutaDelAlta:
                throw new RechazoDeLaApiException(RechazoDeLaApi.FormaNoHabilitada);
            case HttpStatusCode.TooManyRequests:
                throw new RechazoDeLaApiException(RechazoDeLaApi.DemasiadosIntentos, ContratoDeLaApi.LeerRetryAfter(respuesta.Headers.RetryAfter, ahora));
            default:
                // Otra cosa (5xx, 404, el HTML de un proxy) es una falla: la sesión no cambia por eso.
                throw new HttpRequestException($"La API contestó HTTP {(int)respuesta.StatusCode}.", null, respuesta.StatusCode);
        }
    }
}
