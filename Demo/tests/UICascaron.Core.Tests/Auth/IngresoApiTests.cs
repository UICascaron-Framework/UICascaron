using System.Net;
using System.Text;
using System.Text.Json;
using UICascaron.Core.Auth;

namespace UICascaron.Core.Tests.Auth;

/// <summary>
/// ADR-0002, pieza B — El contrato del ingreso Api del lado del teléfono: rutas, cuerpos, lectura de la respuesta y los
/// rechazos (401, 429 con Retry-After). El transporte se prueba con un HttpMessageHandler que anota lo que recibe.
/// </summary>
[TestFixture]
public class IngresoApiTests
{
    private const string RespuestaValida =
        """{"accessToken":"AT-1","expiraEn":300,"renovacion":"RT-1","renovacionExpiraEn":28800,"usuario":{"id":"u-42","nombre":"Encuestadora"}}""";

    private static (ClienteDeLaApi Cliente, Anotador Anotador) Cliente(string baseUrl, HttpStatusCode codigo, string cuerpo = "", Action<HttpResponseMessage>? ajustar = null)
    {
        var anotador = new Anotador(codigo, cuerpo, ajustar);
        return (new ClienteDeLaApi(new HttpClient(anotador), new ConfiguracionApi(new Uri(baseUrl))), anotador);
    }

    [TestCase("https://api.example", "https://api.example/sesion/ingreso")]
    [TestCase("https://api.example/", "https://api.example/sesion/ingreso")]
    [TestCase("https://api.example/v1", "https://api.example/v1/sesion/ingreso")]
    [Description("POST {api}/sesion/ingreso con {\"usuario\",\"clave\"} en JSON, con o sin barra final en la base")]
    public async Task ElIngresoPosteaUsuarioYClaveEnJson(string baseUrl, string esperada)
    {
        var (cliente, anotador) = Cliente(baseUrl, HttpStatusCode.OK, RespuestaValida);

        await cliente.IngresarAsync("encuestadora", "CLAVE", CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(anotador.Metodo, Is.EqualTo(HttpMethod.Post));
            Assert.That(anotador.Url, Is.EqualTo(new Uri(esperada)));
            Assert.That(anotador.TipoDeContenido, Is.EqualTo("application/json"));
            Assert.That(Campos(anotador.Cuerpo!), Is.EqualTo(new Dictionary<string, string> { ["usuario"] = "encuestadora", ["clave"] = "CLAVE" }));
            Assert.That(anotador.Autorizacion, Is.Null, "el ingreso no lleva token");
        });
    }

    [Test]
    [Description("200: token, vencimientos relativos a ahora, renovación e identidad estable del usuario")]
    public async Task ElIngresoLeeLaSesion()
    {
        var (cliente, _) = Cliente("https://api.example", HttpStatusCode.OK, RespuestaValida);
        var antes = DateTimeOffset.UtcNow;

        var sesion = await cliente.IngresarAsync("encuestadora", "CLAVE", CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(sesion.AccessToken, Is.EqualTo("AT-1"));
            Assert.That(sesion.Renovacion, Is.EqualTo("RT-1"));
            Assert.That(sesion.UsuarioId, Is.EqualTo("u-42"));
            Assert.That(sesion.UsuarioNombre, Is.EqualTo("Encuestadora"));
            Assert.That(sesion.ExpiraEn - antes, Is.InRange(TimeSpan.FromSeconds(299), TimeSpan.FromSeconds(302)));
            Assert.That(sesion.RenovacionExpiraEn - antes, Is.InRange(TimeSpan.FromHours(8) - TimeSpan.FromSeconds(1), TimeSpan.FromHours(8) + TimeSpan.FromSeconds(2)));
            Assert.That(sesion.ComoTokens().IdToken, Is.Null);
            Assert.That(sesion.ComoTokens().RefreshToken, Is.EqualTo("RT-1"));
        });
    }

    [Test]
    [Description("401 al ingreso = credenciales (el mismo rechazo para usuario o clave mal)")]
    public void ElIngresoCon401EsCredenciales()
    {
        var (cliente, _) = Cliente("https://api.example", HttpStatusCode.Unauthorized, """{"error":"credenciales"}""");

        var ex = Assert.ThrowsAsync<RechazoDeLaApiException>(() => cliente.IngresarAsync("x", "CLAVE-SECRETA", CancellationToken.None));

        Assert.Multiple(() =>
        {
            Assert.That(ex!.Motivo, Is.EqualTo(RechazoDeLaApi.Credenciales));
            Assert.That(ex.Message, Does.Not.Contain("CLAVE-SECRETA"), "el mensaje no lleva la clave");
        });
    }

    [Test]
    [Description("429 con Retry-After en segundos (RFC 6585 §4): DemasiadosIntentos con la espera de la API")]
    public void ElIngresoCon429LeeRetryAfter()
    {
        var (cliente, _) = Cliente("https://api.example", HttpStatusCode.TooManyRequests, "",
            r => r.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(30)));

        var ex = Assert.ThrowsAsync<RechazoDeLaApiException>(() => cliente.IngresarAsync("x", "y", CancellationToken.None));

        Assert.Multiple(() =>
        {
            Assert.That(ex!.Motivo, Is.EqualTo(RechazoDeLaApi.DemasiadosIntentos));
            Assert.That(ex.ReintentarEn, Is.EqualTo(TimeSpan.FromSeconds(30)));
        });
    }

    [Test]
    public void ElIngresoCon429SinRetryAfterNoInventaLaEspera()
    {
        var (cliente, _) = Cliente("https://api.example", HttpStatusCode.TooManyRequests);

        var ex = Assert.ThrowsAsync<RechazoDeLaApiException>(() => cliente.IngresarAsync("x", "y", CancellationToken.None));

        Assert.That(ex!.ReintentarEn, Is.Null);
    }

    [Test]
    [Description("Renovación: POST {api}/sesion/renovacion con {\"renovacion\"}; 401 = rechazada (Revocada o Vencida)")]
    public async Task LaRenovacionPosteaLaRenovacionY401EsRechazo()
    {
        var (cliente, anotador) = Cliente("https://api.example", HttpStatusCode.OK, RespuestaValida);
        await cliente.RenovarAsync("RT-0", CancellationToken.None);
        Assert.Multiple(() =>
        {
            Assert.That(anotador.Url, Is.EqualTo(new Uri("https://api.example/sesion/renovacion")));
            Assert.That(Campos(anotador.Cuerpo!), Is.EqualTo(new Dictionary<string, string> { ["renovacion"] = "RT-0" }));
        });

        var (rechaza, _) = Cliente("https://api.example", HttpStatusCode.Unauthorized);
        var ex = Assert.ThrowsAsync<RechazoDeLaApiException>(() => rechaza.RenovarAsync("RT-0", CancellationToken.None));
        Assert.That(ex!.Motivo, Is.EqualTo(RechazoDeLaApi.RenovacionRechazada));
    }

    [Test]
    [Description("Cierre: POST {api}/sesion/cierre con {\"renovacion\"}, devuelve el código sin interpretarlo")]
    public async Task ElCierrePosteaLaRenovacion()
    {
        var (cliente, anotador) = Cliente("https://api.example", HttpStatusCode.NoContent);

        var codigo = await cliente.CerrarAsync("RT-9", CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(codigo, Is.EqualTo(204));
            Assert.That(anotador.Url, Is.EqualTo(new Uri("https://api.example/sesion/cierre")));
            Assert.That(Campos(anotador.Cuerpo!), Is.EqualTo(new Dictionary<string, string> { ["renovacion"] = "RT-9" }));
        });
    }

    [TestCase(HttpStatusCode.InternalServerError)]
    [TestCase(HttpStatusCode.NotFound)]
    [TestCase(HttpStatusCode.BadGateway)]
    [Description("Otro código es una falla (la sesión no cambia por eso), no un rechazo")]
    public void OtroCodigoEsFalla(HttpStatusCode codigo)
    {
        var (cliente, _) = Cliente("https://api.example", codigo, "<html>proxy</html>");

        Assert.ThrowsAsync<HttpRequestException>(() => cliente.IngresarAsync("x", "y", CancellationToken.None));
    }

    [TestCase("""{"expiraEn":300,"renovacion":"R","renovacionExpiraEn":10,"usuario":{"id":"u"}}""")]
    [TestCase("""{"accessToken":"A","expiraEn":300,"renovacionExpiraEn":10,"usuario":{"id":"u"}}""")]
    [TestCase("""{"accessToken":"A","expiraEn":"300","renovacion":"R","renovacionExpiraEn":10,"usuario":{"id":"u"}}""")]
    [TestCase("""{"accessToken":"A","expiraEn":300,"renovacion":"R","renovacionExpiraEn":10,"usuario":{"nombre":"n"}}""")]
    [TestCase("""{"accessToken":"A","expiraEn":300,"renovacion":"R","renovacionExpiraEn":10}""")]
    [TestCase("""[]""")]
    [Description("Una respuesta 200 incompleta es FormatException: no se adopta una identidad a medias")]
    public void UnaRespuestaIncompletaNoSeAdopta(string json) =>
        Assert.Throws<FormatException>(() => ContratoDeLaApi.LeerSesion(json, DateTimeOffset.UtcNow));

    [Test]
    [Description("El ToString de la sesión no muestra el token ni la renovación (un registro de bitácora no los filtra)")]
    public void ElTextoDeLaSesionNoLlevaSecretos()
    {
        var sesion = ContratoDeLaApi.LeerSesion(RespuestaValida, DateTimeOffset.UtcNow);

        Assert.That(sesion.ToString(), Does.Contain("u-42").And.Not.Contain("AT-1").And.Not.Contain("RT-1"));
    }

    [Test]
    public void RetryAfterComoFechaSeMideDesdeAhora()
    {
        var ahora = new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);
        var encabezado = new System.Net.Http.Headers.RetryConditionHeaderValue(ahora.AddSeconds(45));

        Assert.That(ContratoDeLaApi.LeerRetryAfter(encabezado, ahora), Is.EqualTo(TimeSpan.FromSeconds(45)));
    }

    private static Dictionary<string, string> Campos(string json) =>
        JsonSerializer.Deserialize<Dictionary<string, string>>(json)!;

    /// <summary>Contesta siempre lo mismo y anota el último pedido.</summary>
    private sealed class Anotador(HttpStatusCode codigo, string cuerpo, Action<HttpResponseMessage>? ajustar) : HttpMessageHandler
    {
        public HttpMethod? Metodo { get; private set; }
        public Uri? Url { get; private set; }
        public string? Cuerpo { get; private set; }
        public string? TipoDeContenido { get; private set; }
        public string? Autorizacion { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Metodo = request.Method;
            Url = request.RequestUri;
            Cuerpo = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            TipoDeContenido = request.Content?.Headers.ContentType?.MediaType;
            Autorizacion = request.Headers.Authorization?.ToString();
            var respuesta = new HttpResponseMessage(codigo) { Content = new StringContent(cuerpo, Encoding.UTF8, "application/json") };
            ajustar?.Invoke(respuesta);
            return respuesta;
        }
    }
}
