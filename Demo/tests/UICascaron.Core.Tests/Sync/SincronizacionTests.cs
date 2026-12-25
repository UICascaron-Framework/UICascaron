using System.Net;
using UICascaron.Core.Auth;
using UICascaron.Core.Contracts.Encuestas;
using UICascaron.Core.Outbox;
using UICascaron.Core.Red;
using UICascaron.Core.Sync;

namespace UICascaron.Core.Tests.Sync;

/// <summary>
/// ADR-0004, regla 5 y K3 2, 3 y 10 — La hora del servidor, el comprobante, la automática con su red, la bajada y la
/// fila «recibida, en revisión», con un reloj y un manejador HTTP falsos.
/// </summary>
[TestFixture]
public class SincronizacionTests
{
    private static readonly DateTimeOffset T = new(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);

    private sealed class RelojFalso(DateTimeOffset ahora) : TimeProvider
    {
        public DateTimeOffset Ahora { get; set; } = ahora;
        public override DateTimeOffset GetUtcNow() => Ahora;
    }

    private sealed class ServidorFalso(DateTimeOffset? date) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var r = new HttpResponseMessage(HttpStatusCode.OK);
            if (date is { } d) r.Headers.Date = d;
            return Task.FromResult(r);
        }
    }

    [Test, Description("Regla 5 — El desfase sale del Date de la respuesta; el reloj del servidor es el del teléfono más el desfase")]
    public async Task El_desfase_se_lee_del_Date_y_el_reloj_lo_suma()
    {
        var telefono = new RelojFalso(T);
        var reloj = new RelojDelServidor(telefono);
        Assert.That(reloj.Ahora, Is.EqualTo(T), "sin desfase conocido, la hora del teléfono");
        using var http = new HttpClient(new ManejadorDeHoraDelServidor(reloj) { InnerHandler = new ServidorFalso(T.AddMinutes(7)) });
        await http.GetAsync("http://servidor.invalid/");
        Assert.Multiple(() =>
        {
            Assert.That(reloj.DesfaseSeg, Is.EqualTo(420));
            Assert.That(reloj.UltimaRespuesta, Is.EqualTo(T.AddMinutes(7)));
        });
        telefono.Ahora = T.AddMinutes(1);
        Assert.That(reloj.Ahora, Is.EqualTo(T.AddMinutes(8)));
        using var sinDate = new HttpClient(new ManejadorDeHoraDelServidor(reloj) { InnerHandler = new ServidorFalso(null) });
        await sinDate.GetAsync("http://servidor.invalid/");
        Assert.That(reloj.DesfaseSeg, Is.EqualTo(420), "una respuesta sin Date no cambia nada");
    }

    [TestCase(3600), TestCase(-3600)]
    [Description("Regla 5 — Con ±1 h de desfase, la sesión vence en la hora del servidor aunque la persona corrija el reloj del teléfono")]
    public void La_sesion_vence_en_la_hora_del_servidor(int desfaseSeg)
    {
        var telefono = new RelojFalso(T);
        var reloj = new RelojDelServidor(telefono);
        reloj.Registrar(T.AddSeconds(desfaseSeg));
        var tokens = FlujoOidc.LeerRespuestaDeTokens("""{"access_token":"a","expires_in":300,"refresh_token":"r","refresh_expires_in":1800}""", reloj.Ahora);
        // A los 10 minutos reales, la persona corrige el teléfono (lleva su hora a la del servidor) y llega otra respuesta.
        telefono.Ahora = T.AddMinutes(10).AddSeconds(desfaseSeg);
        reloj.Registrar(telefono.Ahora);
        Assert.That(reloj.YaPaso(tokens.RefreshExpiraEn!.Value), Is.False, "pasaron 10 de 30 minutos: la renovación sigue viva");
        // A los 40 minutos reales ya venció, haya corregido o no.
        telefono.Ahora = T.AddMinutes(40).AddSeconds(desfaseSeg);
        Assert.That(reloj.YaPaso(tokens.RefreshExpiraEn!.Value), Is.True);
    }

    [Test, Description("Regla 5 — El aviso de hora sale sobre el umbral, para los dos lados; es sólo un dato, no bloquea nada")]
    public void El_aviso_de_hora_va_por_umbral()
    {
        var reloj = new RelojDelServidor(new RelojFalso(T));
        Assert.That(reloj.FueraDeUmbral(300), Is.False, "sin desfase no hay aviso");
        reloj.Registrar(T.AddSeconds(300));
        Assert.That(reloj.FueraDeUmbral(300), Is.False);
        reloj.Registrar(T.AddSeconds(-301));
        Assert.That(reloj.FueraDeUmbral(300), Is.True);
    }

    [Test, Description("Comprobante completa: nada pendiente y la bajada no falló; fin en ms Unix de la hora del servidor")]
    public void Comprobante_completa()
    {
        var c = Comprobante.Armar(true, 3, [new("plan", 4)], [], 0, 2, 1, T);
        Assert.Multiple(() =>
        {
            Assert.That(c.Resultado, Is.EqualTo("completa"));
            Assert.That(c.Texto, Is.EqualTo("Datos sincronizados"));
            Assert.That(c.Fin, Is.EqualTo(T.ToUnixTimeMilliseconds()));
            Assert.That(c.OtrosDuenos, Is.EqualTo(2), "los pendientes de otras cuentas no hacen incompleta la propia");
            Assert.That(c.EnRevision, Is.EqualTo(1), "en revisión no es pendiente");
        });
    }

    [TestCase(false, 0, "", "sin conexión")]
    [TestCase(true, 2, "", "quedan 2 por enviar")]
    [TestCase(true, 1, "", "queda 1 por enviar")]
    [TestCase(true, 0, "plan", "no se pudo bajar plan")]
    [TestCase(true, 2, "plan", "quedan 2 por enviar; no se pudo bajar plan")]
    [Description("Comprobante incompleta, con el motivo en palabras de la persona")]
    public void Comprobante_incompleta(bool conServidor, int pendientes, string noBajado, string motivo)
    {
        var c = Comprobante.Armar(conServidor, 0, [], noBajado == "" ? [] : [noBajado], pendientes, 0, 0, T);
        Assert.That(c.Resultado, Is.EqualTo("incompleta"));
        Assert.That(c.Texto, Is.EqualTo("Sincronización incompleta: " + motivo));
    }

    [TestCase(RedDeLaAutomatica.Apagada, EstadoDeRed.EnLinea, false)]
    [TestCase(RedDeLaAutomatica.Wifi, EstadoDeRed.EnLinea, true)]
    [TestCase(RedDeLaAutomatica.Wifi, EstadoDeRed.EnLineaMedida, false)]
    [TestCase(RedDeLaAutomatica.WifiYDatos, EstadoDeRed.EnLineaMedida, true)]
    [TestCase(RedDeLaAutomatica.WifiYDatos, EstadoDeRed.RedSinServidor, false)]
    [Description("K3 2 — La automática envía sola según su red; el botón no pasa por esta regla")]
    public void La_automatica_respeta_su_red(RedDeLaAutomatica red, EstadoDeRed estado, bool envia) =>
        Assert.That(PoliticaDeSincronizacion.EnviaSola(red, estado), Is.EqualTo(envia));

    [Test, Description("K3 2 y 10 — Los valores de -p:Fc… y de sync.setAutomatic se leen sin distinguir mayúsculas; uno desconocido es null")]
    public void Los_valores_se_leen()
    {
        Assert.Multiple(() =>
        {
            Assert.That(PoliticaDeSincronizacion.LeerRed("wifiYDatos"), Is.EqualTo(RedDeLaAutomatica.WifiYDatos));
            Assert.That(PoliticaDeSincronizacion.Texto(RedDeLaAutomatica.WifiYDatos), Is.EqualTo("wifiYDatos"));
            Assert.That(PoliticaDeSincronizacion.LeerRed("datos"), Is.Null);
            Assert.That(PoliticaDeSincronizacion.LeerBajada("automatica"), Is.EqualTo(ModoDeBajada.Automatica));
            Assert.That(PoliticaDeSincronizacion.LeerBajada("2"), Is.Null);
        });
    }

    [Test, Description("K3 10, bajada manual — Se avisa sólo lo que el servidor tiene más nuevo que el teléfono")]
    public void La_bajada_manual_avisa_lo_mas_nuevo()
    {
        var telefono = new Dictionary<string, int> { ["plan"] = 3, ["zonas"] = 2 };
        var servidor = new Dictionary<string, int> { ["plan"] = 4, ["zonas"] = 2, ["otro"] = 9 };
        Assert.That(PoliticaDeSincronizacion.Novedades(telefono, servidor), Is.EqualTo(new[] { "plan" }));
    }

    [Test, Description("K3 3 — 202 sin paquete, o versión retirada sin faltantes: en revisión; con faltantes, se aceptó y se suben")]
    public void El_202_de_una_version_retirada_es_en_revision()
    {
        Assert.Multiple(() =>
        {
            Assert.That(EnvioConFotos.ResultadoDeAceptada(202, null), Is.EqualTo(ResultadoDeEnvio.EnRevision));
            Assert.That(EnvioConFotos.ResultadoDeAceptada(202, new RespuestaDelPaquete(EstadoDelPaquete.VersionRetirada, [])), Is.EqualTo(ResultadoDeEnvio.EnRevision));
            Assert.That(EnvioConFotos.ResultadoDeAceptada(202, new RespuestaDelPaquete(EstadoDelPaquete.VersionRetirada, ["f1"])), Is.EqualTo(ResultadoDeEnvio.Aceptada));
            Assert.That(EnvioConFotos.ResultadoDeAceptada(200, null), Is.EqualTo(ResultadoDeEnvio.Aceptada));
            Assert.That(EnvioConFotos.ResultadoDeAceptada(201, new RespuestaDelPaquete(EstadoDelPaquete.Completo, [])), Is.EqualTo(ResultadoDeEnvio.Aceptada));
        });
    }
}
