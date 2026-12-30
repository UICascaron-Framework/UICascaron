using UICascaron.Core.Auth;
using UICascaron.Core.Contracts.Puente;
using UICascaron.Core.Sync;

namespace UICascaron.Core.Tests.Sync;

/// <summary>
/// ADR-0004, K2-6; K3 1 y 4 (el PO, 21/12/2026) — La decisión del trabajo de fondo (envía, avisa o apagado) según el
/// modo, el ajuste sync.segundoPlano y la credencial del teléfono; cuándo se programa; y qué fila cuenta como de otro dueño.
/// </summary>
[TestFixture]
public class TrabajoDeFondoTests
{
    [TestCase(ModoDeSesion.Dispositivo, SegundoPlano.Cualquiera, false, DecisionDeFondo.Envia)]
    [TestCase(ModoDeSesion.Dispositivo, SegundoPlano.Wifi, false, DecisionDeFondo.Envia)]
    [TestCase(ModoDeSesion.Api, SegundoPlano.Apagado, true, DecisionDeFondo.Avisa)]
    [TestCase(ModoDeSesion.Dispositivo, SegundoPlano.Apagado, false, DecisionDeFondo.Avisa)]
    [TestCase(ModoDeSesion.Api, SegundoPlano.Cualquiera, true, DecisionDeFondo.Envia)]
    [TestCase(ModoDeSesion.Api, SegundoPlano.Cualquiera, false, DecisionDeFondo.Avisa)]
    [TestCase(ModoDeSesion.Oidc, SegundoPlano.Wifi, true, DecisionDeFondo.Envia)]
    [TestCase(ModoDeSesion.Oidc, SegundoPlano.Wifi, false, DecisionDeFondo.Avisa)]
    public void LaDecisionSaleDelModoElAjusteYLaCredencial(ModoDeSesion modo, SegundoPlano ajuste, bool credencial, DecisionDeFondo esperada) =>
        Assert.That(PoliticaDelTrabajoDeFondo.Decidir(modo, ajuste, credencial), Is.EqualTo(esperada));

    [Test]
    public void ElAjusteSeLeeYUnValorDesconocidoEsApagado()
    {
        Assert.Multiple(() =>
        {
            Assert.That(PoliticaDelTrabajoDeFondo.Leer("cualquiera"), Is.EqualTo(SegundoPlano.Cualquiera));
            Assert.That(PoliticaDelTrabajoDeFondo.Leer("wifi"), Is.EqualTo(SegundoPlano.Wifi));
            Assert.That(PoliticaDelTrabajoDeFondo.Leer("WIFI"), Is.EqualTo(SegundoPlano.Apagado));
            Assert.That(PoliticaDelTrabajoDeFondo.Leer(null), Is.EqualTo(SegundoPlano.Apagado));
            Assert.That(PoliticaDelTrabajoDeFondo.SoloRedNoMedida(SegundoPlano.Wifi), Is.True);
            Assert.That(PoliticaDelTrabajoDeFondo.SoloRedNoMedida(SegundoPlano.Cualquiera), Is.False);
            Assert.That(PoliticaDelTrabajoDeFondo.Texto(DecisionDeFondo.Avisa), Is.EqualTo("avisa"));
        });
    }

    [Test]
    public void SeProgramaConPendientesAunqueElAjusteEsteApagado()
    {
        Assert.Multiple(() =>
        {
            Assert.That(PoliticaDelTrabajoDeFondo.DebeProgramarse(SegundoPlano.Cualquiera, 1), Is.True);
            Assert.That(PoliticaDelTrabajoDeFondo.DebeProgramarse(SegundoPlano.Cualquiera, 0), Is.False);
            Assert.That(PoliticaDelTrabajoDeFondo.DebeProgramarse(SegundoPlano.Apagado, 5), Is.True);
            Assert.That(PoliticaDelTrabajoDeFondo.DebeProgramarse(SegundoPlano.Apagado, 0), Is.False);
            Assert.That(PoliticaDelTrabajoDeFondo.TextoDelAviso(1), Is.EqualTo("Hay 1 pendiente: abrí la app"));
            Assert.That(PoliticaDelTrabajoDeFondo.TextoDelAviso(3), Is.EqualTo("Hay 3 pendientes: abrí la app"));
            Assert.That(PoliticaDelTrabajoDeFondo.TextoAntesDeCerrar(1), Does.StartWith("Queda 1 envío pendiente."));
            Assert.That(PoliticaDelTrabajoDeFondo.TextoAntesDeCerrar(2), Does.StartWith("Quedan 2 envíos pendientes."));
        });
    }

    [Test]
    public void ElConteoDeOtrosDuenosSoloVeLasAjenas()
    {
        string?[] filas = ["api:1", "api:1", "api:2", "oidc:x"];
        int Otros(string? visible) => filas.Count(f => PropiedadDelOutbox.EsDeOtroDueno(f, visible));
        Assert.Multiple(() =>
        {
            Assert.That(Otros("api:1"), Is.EqualTo(2), "con cuenta: las de los demás dueños");
            Assert.That(Otros(null), Is.Zero, "modo Dispositivo: todas son visibles");
            Assert.That(Otros(""), Is.EqualTo(4), "con cuenta y sin nadie adentro: todas son de otros");
        });
    }

    [Test]
    public void ElPuente270SumaCamposOpcionalesYLaCapacidadDeAvisos()
    {
        var estado = TablaDeMetodos.Buscar("outbox.status")!.Respuesta;
        var cambio = TablaDeMetodos.Eventos.Single(e => e.Nombre == "outbox.changed").Parametros;
        Assert.Multiple(() =>
        {
            Assert.That(estado.Where(c => c.Nombre is "otrosDuenos" or "segundoPlano").All(c => c.Opcional), Is.True);
            Assert.That(cambio.Count(c => c.Nombre is "otrosDuenos" or "segundoPlano" && c.Opcional), Is.EqualTo(2));
            Assert.That(CatalogoDeCapacidades.Buscar("notifications.local")!.Version.ToString(), Is.EqualTo("1.0.0"));
            Assert.That(TablaDeMetodos.Buscar("notifications.request")!.Capacidad, Is.EqualTo("notifications.local"));
            Assert.That(ContratoDelPuente.Version.ToString(), Is.EqualTo("2.9.0"));
        });
    }

    [TestCase(401, true)]
    [TestCase(403, true)]
    [TestCase(400, false)]
    [TestCase(500, false)]
    [TestCase(null, false)]
    public void UnCuatrocientosUnoOTresALaCredencialEsRechazoDeLaCredencial(int? codigo, bool esperado) =>
        Assert.That(PoliticaDelTrabajoDeFondo.CredencialRechazada(codigo), Is.EqualTo(esperado));

    [Test]
    public void ElTramoGuardaElCodigoHttp()
    {
        Assert.Multiple(() =>
        {
            Assert.That(UICascaron.Core.Outbox.EnvioConFotos.TramoDeRespuesta(403, "").Codigo, Is.EqualTo(403));
            Assert.That(UICascaron.Core.Outbox.EnvioConFotos.TramoDeRespuesta(403, "").Resultado, Is.EqualTo(UICascaron.Core.Outbox.ResultadoDeEnvio.Rechazada));
        });
    }

    // D4 — El caso del teléfono real: instalación limpia, la configuración ya trae «cualquiera» al arrancar o al ingresar.
    // El ajuste no cambia, el aviso por el cambio no salta y el permiso nunca se pedía.
    [Test]
    public void ElPermisoDeAvisosSePideConElAjusteYaEncendidoAlArrancar()
    {
        Assert.Multiple(() =>
        {
            Assert.That(CredencialDelTelefono.HayQueRevisarlaAlCambiarElAjuste(SegundoPlano.Cualquiera, SegundoPlano.Cualquiera), Is.False,
                "el aviso por el cambio no salta: por eso no puede colgar de él");
            Assert.That(PoliticaDelTrabajoDeFondo.HayQuePedirElPermisoDeAvisos(SegundoPlano.Cualquiera, permitidas: false, yaSePidio: false, hayPantalla: true), Is.True);
            Assert.That(PoliticaDelTrabajoDeFondo.HayQuePedirElPermisoDeAvisos(SegundoPlano.Wifi, permitidas: false, yaSePidio: false, hayPantalla: true), Is.True);
        });
    }

    [TestCase(SegundoPlano.Apagado, false, false, true, TestName = "Apagado: no se pide")]
    [TestCase(SegundoPlano.Cualquiera, true, false, true, TestName = "Ya permitido: no se pide")]
    [TestCase(SegundoPlano.Cualquiera, false, true, true, TestName = "Ya pedido en este proceso: no se repite")]
    [TestCase(SegundoPlano.Cualquiera, false, false, false, TestName = "Sin pantalla (corrida sin actividad): no se pide")]
    public void ElPermisoDeAvisosNoSePide(SegundoPlano ajuste, bool permitidas, bool yaSePidio, bool hayPantalla) =>
        Assert.That(PoliticaDelTrabajoDeFondo.HayQuePedirElPermisoDeAvisos(ajuste, permitidas, yaSePidio, hayPantalla), Is.False);
}
