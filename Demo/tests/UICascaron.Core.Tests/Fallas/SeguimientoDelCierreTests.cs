using UICascaron.Core.Fallas;

namespace UICascaron.Core.Tests.Fallas;

[TestFixture]
public class SeguimientoDelCierreTests
{
    private static readonly DateTimeOffset Ahora = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
    private static SalidaDelSistema Salida(int codigo, long marca, int estado = 0) => new(codigo, estado, marca, "descripción");

    [Test]
    [Description("Sin salida del sistema (iOS, Android anterior al 11), el estado no cambia")]
    public void SinSalidaNadaCambia() =>
        Assert.That(SeguimientoDelCierre.AlArrancar(EstadoDelCierre.Vacio, null), Is.SameAs(EstadoDelCierre.Vacio));

    [Test]
    [Description("Una salida inesperada nueva pasa a ser el cierre sin ver, con su clase, texto, fecha y código")]
    public void SalidaInesperadaQuedaSinVer()
    {
        var estado = SeguimientoDelCierre.AlArrancar(EstadoDelCierre.Vacio, Salida(3, 1_766_000_000_000));
        Assert.Multiple(() =>
        {
            Assert.That(estado.HaySinVer, Is.True);
            Assert.That(estado.Cierre!.Clase, Is.EqualTo(ClaseDeCierre.BajoMemoria));
            Assert.That(estado.Cierre.Texto, Is.EqualTo(CausaDeCierre.Texto(ClaseDeCierre.BajoMemoria)));
            Assert.That(estado.Cierre.Fecha, Is.EqualTo(DateTimeOffset.FromUnixTimeMilliseconds(1_766_000_000_000)));
            Assert.That(estado.Cierre.Codigo, Is.EqualTo(3));
            Assert.That(estado.Cierre.Descripcion, Is.EqualTo("descripción"));
            Assert.That(estado.UltimaSalida!.MarcaMs, Is.EqualTo(1_766_000_000_000));
        });
    }

    [Test]
    [Description("La misma salida (o una más vieja) no se procesa dos veces: ya vista, no vuelve a avisarse")]
    public void LaMismaSalidaNoSeAvisaDosVeces()
    {
        var primera = SeguimientoDelCierre.AlArrancar(EstadoDelCierre.Vacio, Salida(5, 2000));
        var (cierre, vista) = SeguimientoDelCierre.Tomar(primera);
        Assert.Multiple(() =>
        {
            Assert.That(cierre!.Clase, Is.EqualTo(ClaseDeCierre.FallaNativa));
            Assert.That(SeguimientoDelCierre.AlArrancar(vista, Salida(5, 2000)), Is.SameAs(vista));
            Assert.That(SeguimientoDelCierre.AlArrancar(vista, Salida(6, 1000)), Is.SameAs(vista));
        });
    }

    [Test]
    [Description("Una salida esperada se anota como procesada y no tapa un cierre que todavía no se vio")]
    public void SalidaEsperadaNoTapaElCierreSinVer()
    {
        var conCierre = SeguimientoDelCierre.AlArrancar(EstadoDelCierre.Vacio, Salida(6, 1000));
        var despues = SeguimientoDelCierre.AlArrancar(conCierre, Salida(10, 2000));
        Assert.Multiple(() =>
        {
            Assert.That(despues.HaySinVer, Is.True);
            Assert.That(despues.Cierre!.Clase, Is.EqualTo(ClaseDeCierre.Anr));
            Assert.That(despues.UltimaSalida!.Codigo, Is.EqualTo(10));
        });
    }

    [Test]
    [Description("Tomar entrega el cierre sin ver una sola vez")]
    public void TomarEntregaUnaSolaVez()
    {
        var (primero, estado) = SeguimientoDelCierre.Tomar(SeguimientoDelCierre.AlArrancar(EstadoDelCierre.Vacio, Salida(3, 1000)));
        var (segundo, _) = SeguimientoDelCierre.Tomar(estado);
        Assert.Multiple(() =>
        {
            Assert.That(primero, Is.Not.Null);
            Assert.That(segundo, Is.Null);
            Assert.That(estado.Cierre, Is.Not.Null, "el cierre visto sigue guardado para la pantalla Diagnóstico");
        });
    }

    [Test]
    [Description("Una falla sin manejar anotada por el cascarón queda sin ver; si el sistema después informa CRASH, se conserva el tipo de la excepción")]
    public void LaFallaPropiaSeCompletaConElCodigoDelSistema()
    {
        var propia = SeguimientoDelCierre.AlFallarSinManejo(EstadoDelCierre.Vacio, "System.InvalidOperationException", Ahora);
        var completa = SeguimientoDelCierre.AlArrancar(propia, Salida(4, Ahora.ToUnixTimeMilliseconds() + 50));
        var otra = SeguimientoDelCierre.AlArrancar(propia, Salida(3, Ahora.ToUnixTimeMilliseconds() + 50));
        Assert.Multiple(() =>
        {
            Assert.That(propia.HaySinVer, Is.True);
            Assert.That(propia.Cierre!.Clase, Is.EqualTo(ClaseDeCierre.FallaAdministrada));
            Assert.That(propia.Cierre.Codigo, Is.Null);
            Assert.That(completa.Cierre!.Codigo, Is.EqualTo(4));
            Assert.That(completa.Cierre.Detalle, Is.EqualTo("System.InvalidOperationException"));
            Assert.That(otra.Cierre!.Clase, Is.EqualTo(ClaseDeCierre.BajoMemoria));
            Assert.That(otra.Cierre.Detalle, Is.Null, "otra causa no hereda el detalle");
        });
    }
}
