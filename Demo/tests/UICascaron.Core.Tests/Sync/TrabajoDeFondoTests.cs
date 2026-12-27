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
    [TestCase(ModoDeSesion.Dispositivo, SegundoPlano.Apagado, false, DecisionDeFondo.Apagado)]
    [TestCase(ModoDeSesion.Dispositivo, SegundoPlano.Cualquiera, false, DecisionDeFondo.Envia)]
    [TestCase(ModoDeSesion.Dispositivo, SegundoPlano.Wifi, false, DecisionDeFondo.Envia)]
    [TestCase(ModoDeSesion.Api, SegundoPlano.Apagado, true, DecisionDeFondo.Apagado)]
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
    public void SeProgramaSoloConPendientesYElAjusteEncendido()
    {
        Assert.Multiple(() =>
        {
            Assert.That(PoliticaDelTrabajoDeFondo.DebeProgramarse(SegundoPlano.Cualquiera, 1), Is.True);
            Assert.That(PoliticaDelTrabajoDeFondo.DebeProgramarse(SegundoPlano.Cualquiera, 0), Is.False);
            Assert.That(PoliticaDelTrabajoDeFondo.DebeProgramarse(SegundoPlano.Apagado, 5), Is.False);
            Assert.That(PoliticaDelTrabajoDeFondo.TextoDelAviso(1), Is.EqualTo("Hay 1 pendiente: abrí la app"));
            Assert.That(PoliticaDelTrabajoDeFondo.TextoDelAviso(3), Is.EqualTo("Hay 3 pendientes: abrí la app"));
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
            Assert.That(ContratoDelPuente.Version.ToString(), Is.EqualTo("2.7.0"));
        });
    }
}
