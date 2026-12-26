using System.Net;
using System.Text;
using System.Text.Json;
using UICascaron.Core.Auth;

namespace UICascaron.Core.Tests.Auth;

/// <summary>
/// La primera entrada con código de alta, el reseteo y la revocación (el PO, 20/12/2026), del lado del teléfono: el
/// formato del código y del enlace, el canje, la consulta de formas y el 401 tras el reseteo, que conserva lo pendiente.
/// La API es un receptor falso en un HttpMessageHandler.
/// </summary>
[TestFixture]
public class PrimeraEntradaTests
{
    private static string Sesion(string id = "u-7") =>
        $$$"""{"accessToken":"AT","expiraEn":300,"renovacion":"RT","renovacionExpiraEn":28800,"usuario":{"id":"{{{id}}}","nombre":"Encuestadora"}}""";

    private sealed class ReceptorFalso(Func<HttpRequestMessage, string?, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public List<(string Ruta, string? Cuerpo)> Pedidos { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var cuerpo = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            Pedidos.Add((request.RequestUri!.AbsolutePath, cuerpo));
            return responder(request, cuerpo);
        }
    }

    private static HttpResponseMessage Json(HttpStatusCode codigo, string cuerpo) =>
        new(codigo) { Content = new StringContent(cuerpo, Encoding.UTF8, "application/json") };

    private static ClienteDeLaApi Cliente(HttpMessageHandler handler) =>
        new(new HttpClient(handler), new ConfiguracionApi(new Uri("https://api.example/")));

    [Test]
    [Description("El código: 12 caracteres de Crockford en grupos de 4, de un generador criptográfico, distintos cada vez")]
    public void ElCodigoTieneElFormatoDeCrockford()
    {
        var codigos = Enumerable.Range(0, 200).Select(_ => CodigoDeAlta.Generar()).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(codigos, Has.All.Match("^[0-9A-HJKMNP-TV-Z]{4}-[0-9A-HJKMNP-TV-Z]{4}-[0-9A-HJKMNP-TV-Z]{4}$"));
            Assert.That(codigos.Distinct().Count(), Is.EqualTo(200));
            Assert.That(CodigoDeAlta.Alfabeto, Has.Length.EqualTo(32).And.Not.Contains("I").And.Not.Contains("L").And.Not.Contains("O").And.Not.Contains("U"));
        });
    }

    [TestCase("ABCD-EFGH-JKMN", "ABCD-EFGH-JKMN")]
    [TestCase("abcd efgh jkmn", "ABCD-EFGH-JKMN")]
    [TestCase("abcdefghjkmn", "ABCD-EFGH-JKMN")]
    [TestCase(" o0il-OILo-1234 ", "0011-0110-1234")]
    [TestCase("ABCD-EFGH-JKM", null)]
    [TestCase("ABCD-EFGH-JKMNP", null)]
    [TestCase("ABCD-EFGH-JKMU", null)]
    [TestCase("ABCD-EFGH-JKM*", null)]
    [TestCase("", null)]
    [Description("Al leerlo se ignoran mayúsculas, guiones y espacios; O es 0, I y L son 1; U o un largo distinto, no")]
    public void LaNormalizacionDelCodigo(string escrito, string? esperado) =>
        Assert.That(CodigoDeAlta.Normalizar(escrito), Is.EqualTo(esperado));

    [Test]
    [Description("El enlace del QR: {esquema}://alta?codigo=XXXX-XXXX-XXXX; leerlo devuelve el código; otro esquema u otra ruta, no")]
    public void ElEnlaceDelQr()
    {
        var enlace = CodigoDeAlta.Enlace("com.uicascaron.demo", "abcd efgh jkmn");
        Assert.Multiple(() =>
        {
            Assert.That(enlace, Is.EqualTo("com.uicascaron.demo://alta?codigo=ABCD-EFGH-JKMN"));
            Assert.That(CodigoDeAlta.LeerEnlace(enlace, "com.uicascaron.demo"), Is.EqualTo("ABCD-EFGH-JKMN"));
            Assert.That(CodigoDeAlta.LeerEnlace("com.uicascaron.demo://alta?codigo=abcd-efgh-jkmn", "com.uicascaron.demo"), Is.EqualTo("ABCD-EFGH-JKMN"));
            Assert.That(CodigoDeAlta.LeerEnlace(enlace, "com.otra.app"), Is.Null);
            Assert.That(CodigoDeAlta.LeerEnlace("com.uicascaron.demo://callback?codigo=ABCD-EFGH-JKMN", "com.uicascaron.demo"), Is.Null);
            Assert.That(CodigoDeAlta.Hash("abcd-efgh-jkmn"), Is.EqualTo(CodigoDeAlta.Hash("ABCDEFGHJKMN")).And.Not.Contain("ABCD"));
        });
    }

    [Test]
    [Description("El canje: POST {api}/sesion/alta con {codigo, clave, equipo}; 200 devuelve la sesión como el ingreso")]
    public async Task ElCanjeQueValeDevuelveLaSesion()
    {
        var falso = new ReceptorFalso((_, _) => Json(HttpStatusCode.OK, Sesion()));
        var sesion = await Cliente(falso).CanjearCodigoAsync("ABCD-EFGH-JKMN", "clave-nueva-larga-1", "equipo-1", CancellationToken.None);
        using var cuerpo = JsonDocument.Parse(falso.Pedidos[0].Cuerpo!);
        Assert.Multiple(() =>
        {
            Assert.That(falso.Pedidos[0].Ruta, Is.EqualTo("/sesion/alta"));
            Assert.That(cuerpo.RootElement.GetProperty("codigo").GetString(), Is.EqualTo("ABCD-EFGH-JKMN"));
            Assert.That(cuerpo.RootElement.GetProperty("clave").GetString(), Is.EqualTo("clave-nueva-larga-1"));
            Assert.That(cuerpo.RootElement.GetProperty("equipo").GetString(), Is.EqualTo("equipo-1"));
            Assert.That(sesion.UsuarioId, Is.EqualTo("u-7"));
        });
    }

    [TestCase("""{"error":"codigo"}""", RechazoDeLaApi.CodigoDeAlta, Description = "vencido, usado, reemplazado o inexistente: el mismo 400")]
    [TestCase("""{"error":"clave-corta","minimo":15}""", RechazoDeLaApi.ClaveCorta)]
    public void ElCanjeRechazadoNoDiceCualFue(string cuerpo, RechazoDeLaApi esperado)
    {
        var falso = new ReceptorFalso((_, _) => Json(HttpStatusCode.BadRequest, cuerpo));
        var ex = Assert.ThrowsAsync<RechazoDeLaApiException>(() => Cliente(falso).CanjearCodigoAsync("ABCD-EFGH-JKMN", "clave-nueva-larga-1", "e", CancellationToken.None));
        Assert.That(ex!.Motivo, Is.EqualTo(esperado));
    }

    [TestCase("""{"error":"clave-corta","minimo":15}""", 15)]
    [TestCase("""{"error":"clave-corta","minimo":"15"}""", null)]
    [TestCase("""{"error":"clave-corta"}""", null)]
    public void LaClaveCortaTraeElMinimoDelReceptor(string cuerpo, int? minimo)
    {
        var ex = ContratoDeLaApi.LeerRechazoDelAlta(cuerpo);
        Assert.Multiple(() =>
        {
            Assert.That(ex.Motivo, Is.EqualTo(RechazoDeLaApi.ClaveCorta));
            Assert.That(ex.MinimoDeLaClave, Is.EqualTo(minimo));
            Assert.That(ParametrosDeSesion.MotivoClaveCorta(ex.MinimoDeLaClave), Does.StartWith("La clave"));
        });
    }

    [TestCase("no es json")]
    [TestCase("""{"error":"otro","minimo":15}""")]
    public void UnCuerpoQueNoEsClaveCortaEsElMismoCodigoQueNoSirve(string cuerpo) =>
        Assert.That(ContratoDeLaApi.LeerRechazoDelAlta(cuerpo).Motivo, Is.EqualTo(RechazoDeLaApi.CodigoDeAlta));

    [Test]
    [Description("El freno del canje: 429 con Retry-After, como el de la clave; 403 si el servidor no habilitó la forma")]
    public void ElFrenoYLaFormaNoHabilitada()
    {
        var frenado = new ReceptorFalso((_, _) =>
        {
            var r = Json(HttpStatusCode.TooManyRequests, """{"error":"demasiados-intentos"}""");
            r.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(30));
            return r;
        });
        var ex = Assert.ThrowsAsync<RechazoDeLaApiException>(() => Cliente(frenado).CanjearCodigoAsync("ABCD-EFGH-JKMN", "clave-nueva-larga-1", "e", CancellationToken.None));
        var prohibido = new ReceptorFalso((_, _) => Json(HttpStatusCode.Forbidden, """{"error":"forma-no-habilitada"}"""));
        var ex403 = Assert.ThrowsAsync<RechazoDeLaApiException>(() => Cliente(prohibido).CanjearCodigoAsync("ABCD-EFGH-JKMN", "clave-nueva-larga-1", "e", CancellationToken.None));
        Assert.Multiple(() =>
        {
            Assert.That(ex!.Motivo, Is.EqualTo(RechazoDeLaApi.DemasiadosIntentos));
            Assert.That(ex.ReintentarEn, Is.EqualTo(TimeSpan.FromSeconds(30)));
            Assert.That(ex403!.Motivo, Is.EqualTo(RechazoDeLaApi.FormaNoHabilitada));
        });
    }

    [Test]
    [Description("GET /sesion/formas: lo que dice el servidor; sin red o con un error, se muestra el código y el servidor decide")]
    public async Task LaConsultaDeFormasConYSinRed()
    {
        var habilitado = await Cliente(new ReceptorFalso((_, _) => Json(HttpStatusCode.OK, """{"codigo":true,"cuentaDelTelefono":false}"""))).ConsultarFormasAsync(CancellationToken.None);
        var apagado = await Cliente(new ReceptorFalso((_, _) => Json(HttpStatusCode.OK, """{"codigo":false,"cuentaDelTelefono":true}"""))).ConsultarFormasAsync(CancellationToken.None);
        var sinRed = await Cliente(new ReceptorFalso((_, _) => throw new HttpRequestException("sin red"))).ConsultarFormasAsync(CancellationToken.None);
        var conError = await Cliente(new ReceptorFalso((_, _) => Json(HttpStatusCode.BadGateway, "<html>"))).ConsultarFormasAsync(CancellationToken.None);
        Assert.Multiple(() =>
        {
            Assert.That(habilitado, Is.EqualTo(new FormasDeAlta(true, false)));
            Assert.That(apagado, Is.EqualTo(new FormasDeAlta(false, false)), "la cuenta del teléfono no se ofrece aunque el servidor la anuncie");
            Assert.That(sinRed, Is.EqualTo(FormasDeAlta.SinRed).And.EqualTo(new FormasDeAlta(true, false)));
            Assert.That(conError, Is.EqualTo(FormasDeAlta.SinRed));
        });
    }

    [Test]
    [Description("El ingreso manda el equipo (el id estable de la instalación) para la traza y la revocación")]
    public async Task ElIngresoMandaElEquipo()
    {
        var falso = new ReceptorFalso((_, _) => Json(HttpStatusCode.OK, Sesion()));
        await Cliente(falso).IngresarAsync("encuestadora", "clave", CancellationToken.None, "equipo-1");
        Assert.That(falso.Pedidos[0].Cuerpo, Does.Contain("\"equipo\":\"equipo-1\""));
        Assert.That(ContratoDeLaApi.CuerpoDelIngreso("u", "c"), Does.Not.Contain("equipo"), "sin equipo, el cuerpo de siempre");
    }

    [Test]
    [Description("El 401 en la renovación tras el reseteo cierra la sesión sin borrar lo pendiente: con el código, en el mismo teléfono, sale")]
    public async Task El401TrasElReseteoConservaLoPendiente()
    {
        // El receptor falso: una cuenta «u-7»; el reseteo deja de aceptar la renovación y el código nuevo da otra sesión
        // de la MISMA cuenta (el id no cambia con el reseteo).
        var reseteada = false;
        var falso = new ReceptorFalso((pedido, _) => pedido.RequestUri!.AbsolutePath switch
        {
            "/sesion/ingreso" => Json(HttpStatusCode.OK, Sesion()),
            "/sesion/renovacion" when reseteada => Json(HttpStatusCode.Unauthorized, """{"error":"renovacion"}"""),
            "/sesion/renovacion" => Json(HttpStatusCode.OK, Sesion()),
            "/sesion/alta" => Json(HttpStatusCode.OK, Sesion()),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound)
        });
        var api = Cliente(falso);
        var antes = await api.IngresarAsync("encuestadora", "clave", CancellationToken.None, "equipo-1");
        var duenoDeLaFila = PropiedadDelOutbox.DuenoApi(antes.UsuarioId);

        reseteada = true;
        var ex = Assert.ThrowsAsync<RechazoDeLaApiException>(() => api.RenovarAsync(antes.Renovacion, CancellationToken.None));
        // Revocada: la fila no sale, pero sigue en la base (nadie la borra) y conserva su dueño.
        var revocada = new SesionInformada(ModoDeSesion.Api, EstadoDeSesion.Revocada, null, DesbloqueoLocal.NoDisponible, ParametrosDeSesion.MotivoReseteoORevocacion);

        var despues = await api.CanjearCodigoAsync("ABCD-EFGH-JKMN", "clave-nueva-larga-1", "equipo-1", CancellationToken.None);
        var activa = revocada with { Estado = EstadoDeSesion.Activa, Motivo = null };
        Assert.Multiple(() =>
        {
            Assert.That(ex!.Motivo, Is.EqualTo(RechazoDeLaApi.RenovacionRechazada));
            Assert.That(PropiedadDelOutbox.PuedeEnviarse(duenoDeLaFila, null, revocada), Is.False);
            Assert.That(PropiedadDelOutbox.DuenoApi(despues.UsuarioId), Is.EqualTo(duenoDeLaFila), "el dueño api:{id} no cambia con el reseteo");
            Assert.That(PropiedadDelOutbox.PuedeEnviarse(duenoDeLaFila, PropiedadDelOutbox.DuenoApi(despues.UsuarioId), activa), Is.True, "lo pendiente sale");
            Assert.That(ParametrosDeSesion.MotivoReseteoORevocacion,
                Is.EqualTo("Tu cuenta fue reseteada o este equipo fue revocado. Pedile un código al administrador."));
        });
    }
}
