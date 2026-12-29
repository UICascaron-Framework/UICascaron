using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using UICascaron.Core.Contracts;
using UICascaron.Core.Contracts.Encuestas;
using UICascaron.Core.Update;
using UICascaron.Receptor;

namespace UICascaron.Gate.Tests.Receptor;

/// <summary>
/// 07 §2.6, el PO 20/12/2026 — POST /respuestas/{clave}/anulacion por HTTP, con el receptor levantado en un Kestrel
/// local (puerto libre). 200 «anulada»; la misma, 200 «repetida»; con reemplazadaPor nuevo, 200 «completada»; otro
/// motivo, 409; sin respuesta todavía, 404; sin firma o con código inválido, 400; sin token, lo mismo que el cierre.
/// </summary>
[TestFixture]
public class AnulacionPorHttpTests
{
    private static readonly DateTimeOffset Ahora = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    private sealed class Reloj : IReloj
    {
        public DateTimeOffset Ahora => AnulacionPorHttpTests.Ahora;
    }

    private string _datos = null!;
    private AlmacenDeRespuestas _almacen = null!;
    private WebApplication _app = null!;
    private HttpClient _http = null!;

    private async Task Levantar(bool conAutenticacion)
    {
        _datos = Directory.CreateTempSubdirectory("fc-receptor-anulacion-").FullName;
        _almacen = new AlmacenDeRespuestas(_datos);
        var reloj = new Reloj();
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        // Un emisor que nunca se consulta: sin token, el portador contesta sin pedir el descubrimiento.
        if (conAutenticacion) builder.Configuration["oidc-emisor"] = "https://emisor.invalido";
        var activada = AutenticacionDelReceptor.Configurar(builder, reloj);
        _app = builder.Build();
        AutenticacionDelReceptor.Usar(_app, activada);
        RecepcionDeRespuestas.Mapear(_app, _almacen, new RegistroDeDefiniciones(_datos, reloj), reloj, activada);
        await _app.StartAsync();
        _http = new HttpClient { BaseAddress = new Uri(_app.Urls.First()) };
    }

    [TearDown]
    public async Task TearDown()
    {
        _http?.Dispose();
        if (_app is not null) await _app.DisposeAsync();
        if (_datos is not null) Directory.Delete(_datos, recursive: true);
    }

    private void Sembrar(string clave)
    {
        var envio = new EnvioDeRespuesta(clave, "poc-formulario", 1, VersionSemantica.Parse("1.0.0"), Ahora,
            new Dictionary<string, JsonElement>(), null, null);
        var r = new RespuestaRecibida(clave, 1, EstadoDeRecepcion.Aceptada, null, null, null, Ahora, null, 0, envio);
        _almacen.Con<bool>(rs => { rs[r.Clave] = r; return (true, true); });
    }

    private Task<HttpResponseMessage> Anular(string clave, object cuerpo) =>
        _http.PostAsJsonAsync($"/respuestas/{clave}/anulacion", cuerpo);

    private static object Cuerpo(string codigo = "error_de_carga", string? reemplazadaPor = null, string firma = "f-1") =>
        new { codigo, texto = "se cargó mal", el = 1_766_000_000_000L, reemplazadaPor, firma };

    private static async Task<string?> Detalle(HttpResponseMessage r) =>
        (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detalle").GetString();

    [Test]
    [Description("07 §2.6 — 200 «anulada», y la respuesta queda con la anulación guardada")]
    public async Task Aceptada()
    {
        await Levantar(conAutenticacion: false);
        Sembrar("c-1");
        var r = await Anular("c-1", Cuerpo());
        Assert.Multiple(async () =>
        {
            Assert.That(r.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(await Detalle(r), Is.EqualTo("anulada"));
            Assert.That(_almacen.Todas().Single().Anulacion?.Codigo, Is.EqualTo("error_de_carga"));
        });
    }

    [Test]
    [Description("07 §2.6 — La misma otra vez (reintento del teléfono): 200 «repetida», sin cambiar lo guardado")]
    public async Task RepetidaEsIdempotente()
    {
        await Levantar(conAutenticacion: false);
        Sembrar("c-1");
        await Anular("c-1", Cuerpo());
        var antes = _almacen.Todas().Single().Anulacion;
        var r = await Anular("c-1", Cuerpo());
        Assert.Multiple(async () =>
        {
            Assert.That(r.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(await Detalle(r), Is.EqualTo("repetida"));
            Assert.That(_almacen.Todas().Single().Anulacion, Is.EqualTo(antes));
        });
    }

    [Test]
    [Description("07 §2.6 — Con reemplazadaPor nuevo: 200 «completada»; ya completada, la misma otra vez: 200 «repetida»")]
    public async Task CompletadaYYaCompletada()
    {
        await Levantar(conAutenticacion: false);
        Sembrar("c-1");
        await Anular("c-1", Cuerpo());
        var completa = await Anular("c-1", Cuerpo(reemplazadaPor: "c-2"));
        var otraVez = await Anular("c-1", Cuerpo(reemplazadaPor: "c-2"));
        var sinReemplazo = await Anular("c-1", Cuerpo());
        Assert.Multiple(async () =>
        {
            Assert.That(completa.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(await Detalle(completa), Is.EqualTo("completada"));
            Assert.That(otraVez.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(await Detalle(otraVez), Is.EqualTo("repetida"));
            Assert.That(sinReemplazo.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(_almacen.Todas().Single().Anulacion?.ReemplazadaPor, Is.EqualTo("c-2"));
        });
    }

    [Test]
    [Description("07 §2.6, decisión 5 — La original todavía no llegó: 404, y el teléfono reintenta")]
    public async Task SinLaOriginalEs404()
    {
        await Levantar(conAutenticacion: false);
        var r = await Anular("no-llego", Cuerpo());
        Assert.That(r.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    [Description("07 §2.6 — Otro motivo, u otra que la reemplaza: 409, y no se pisa lo guardado")]
    public async Task ChoqueEs409()
    {
        await Levantar(conAutenticacion: false);
        Sembrar("c-1");
        await Anular("c-1", Cuerpo(reemplazadaPor: "c-2"));
        var otroMotivo = await Anular("c-1", Cuerpo(codigo: "duplicada"));
        var otroReemplazo = await Anular("c-1", Cuerpo(reemplazadaPor: "c-3"));
        Assert.Multiple(() =>
        {
            Assert.That(otroMotivo.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(otroReemplazo.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(_almacen.Todas().Single().Anulacion?.ReemplazadaPor, Is.EqualTo("c-2"));
        });
    }

    [Test]
    [Description("07 §2.6 — Cuerpo que no es JSON, código con espacios, sin firma o sin momento: 400")]
    public async Task InvalidaEs400()
    {
        await Levantar(conAutenticacion: false);
        Sembrar("c-1");
        var noJson = await _http.PostAsync("/respuestas/c-1/anulacion", new StringContent("{no", Encoding.UTF8, "application/json"));
        var codigo = await Anular("c-1", Cuerpo(codigo: "con espacio"));
        var sinFirma = await Anular("c-1", Cuerpo(firma: ""));
        var sinMomento = await Anular("c-1", new { codigo = "error_de_carga", el = 0, firma = "f-1" });
        Assert.Multiple(() =>
        {
            Assert.That(noJson.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(codigo.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(sinFirma.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(sinMomento.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(_almacen.Todas().Single().Anulacion, Is.Null);
        });
    }

    [Test]
    [Description("07 §2.6 — Misma autenticación que el cierre: sin token, el mismo código (401) y nada guardado")]
    public async Task SinTokenComoElCierre()
    {
        await Levantar(conAutenticacion: true);
        Sembrar("c-1");
        var anulacion = await Anular("c-1", Cuerpo());
        var cierre = await _http.PostAsync("/respuestas/c-1/cierre", new StringContent("{}", Encoding.UTF8, "application/json"));
        Assert.Multiple(() =>
        {
            Assert.That(anulacion.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(anulacion.StatusCode, Is.EqualTo(cierre.StatusCode));
            Assert.That(_almacen.Todas().Single().Anulacion, Is.Null);
        });
    }
}
