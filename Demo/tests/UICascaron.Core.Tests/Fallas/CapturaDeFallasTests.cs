using System.Text.Json;
using UICascaron.Core.Contracts;
using UICascaron.Core.Fallas;

namespace UICascaron.Core.Tests.Fallas;

[TestFixture]
public class CapturaDeFallasTests : ConCarpetaTemporal
{
    private sealed class RelojFijo(DateTimeOffset ahora) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => ahora;
    }

    private static readonly DateTimeOffset Ahora = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);

    [Test]
    [Description("Un cierre inesperado al arrancar: queda en el registro y en la cola, y lastExit lo entrega una sola vez, también después de otro arranque")]
    public void CierreInesperadoSeAvisaUnaVez()
    {
        var captura = new CapturaDeFallas(Carpeta, new RelojFijo(Ahora));
        var salida = new SalidaDelSistema(3, 9, Ahora.ToUnixTimeMilliseconds() - 1000, "lmk");
        captura.AlArrancar(salida);

        var primero = captura.TomarCierreSinVer();
        var otroArranque = new CapturaDeFallas(Carpeta, new RelojFijo(Ahora));
        otroArranque.AlArrancar(salida);   // la misma salida: ya procesada
        Assert.Multiple(() =>
        {
            Assert.That(primero!.Clase, Is.EqualTo(ClaseDeCierre.BajoMemoria));
            Assert.That(otroArranque.TomarCierreSinVer(), Is.Null);
            Assert.That(captura.Registro.Leer().Single().Tipo, Is.EqualTo("cierreAnterior"));
            Assert.That(captura.Registro.Leer().Single().Origen, Is.EqualTo(OrigenDeFalla.Sistema));
            Assert.That(captura.Cola.Pendientes, Is.EqualTo(1));
            Assert.That(otroArranque.LeerEstadoDelCierre().Cierre, Is.Not.Null, "Diagnóstico lo sigue mostrando, ya visto");
        });
    }

    [Test]
    [Description("Una salida esperada queda en el registro, pero no en la cola ni como aviso")]
    public void SalidaEsperadaSoloSeRegistra()
    {
        var captura = new CapturaDeFallas(Carpeta, new RelojFijo(Ahora));
        captura.AlArrancar(new SalidaDelSistema(10, 0, 1000));
        Assert.Multiple(() =>
        {
            Assert.That(captura.Registro.Leer().Single().Tipo, Is.EqualTo("salidaEsperada"));
            Assert.That(captura.Cola.Pendientes, Is.Zero);
            Assert.That(captura.TomarCierreSinVer(), Is.Null);
        });
    }

    [Test]
    [Description("Una excepción sin manejar: registro con la pila, cola, y cierre sin ver de falla administrada con el tipo")]
    public void SinManejoQuedaComoCierre()
    {
        var captura = new CapturaDeFallas(Carpeta, new RelojFijo(Ahora));
        Exception excepcion;
        try { throw new InvalidOperationException("se rompió"); }
        catch (InvalidOperationException ex) { excepcion = ex; }

        var falla = captura.AnotarSinManejo("sinManejo", excepcion);
        var cierre = new CapturaDeFallas(Carpeta).TomarCierreSinVer();
        Assert.Multiple(() =>
        {
            Assert.That(falla.Mensaje, Is.EqualTo("System.InvalidOperationException: se rompió"));
            Assert.That(falla.Detalle, Does.Contain(nameof(SinManejoQuedaComoCierre)));
            Assert.That(captura.Cola.Pendientes, Is.EqualTo(1));
            Assert.That(cierre!.Clase, Is.EqualTo(ClaseDeCierre.FallaAdministrada));
            Assert.That(cierre.Detalle, Is.EqualTo("System.InvalidOperationException"));
            Assert.That(cierre.Fecha, Is.EqualTo(Ahora));
        });
    }

    [Test]
    [Description("Un error manejado sólo va al registro; una falla del contenido va al registro y a la cola, con su pantalla")]
    public void QueSeReporta()
    {
        var captura = new CapturaDeFallas(Carpeta, new RelojFijo(Ahora));
        captura.Anotar(OrigenDeFalla.Cascaron, "error", "manejado");
        captura.Anotar(OrigenDeFalla.Contenido, "contenido", "la pantalla falló", "pila", "/formulario", reportar: true);
        Assert.Multiple(() =>
        {
            Assert.That(captura.Registro.Leer(), Has.Count.EqualTo(2));
            Assert.That(captura.Cola.Entradas.Single().Falla.Pantalla, Is.EqualTo("/formulario"));
        });
    }

    [Test]
    [Description("Puente 2.4 — CierreAnterior cruza el puente con los nombres del contrato (los que usa el puente simulado)")]
    public void ElCierreCruzaConLosNombresDelContrato()
    {
        var cierre = new CierreAnterior(ClaseDeCierre.BajoMemoria, CausaDeCierre.Texto(ClaseDeCierre.BajoMemoria), Ahora, 3, 9);
        var json = JsonDocument.Parse(JsonDelContrato.Escribir(new { cierre })).RootElement.GetProperty("cierre");
        Assert.Multiple(() =>
        {
            Assert.That(json.GetProperty("clase").GetString(), Is.EqualTo("bajoMemoria"));
            Assert.That(json.GetProperty("texto").GetString(), Is.EqualTo("el teléfono se quedó sin memoria y el sistema la cerró"));
            Assert.That(json.GetProperty("codigo").GetInt32(), Is.EqualTo(3));
            Assert.That(json.TryGetProperty("descripcion", out _), Is.False, "lo que falta no se escribe");
            Assert.That(JsonDelContrato.Leer<CierreAnterior>(json.GetRawText()), Is.EqualTo(cierre));
            Assert.That(JsonDelContrato.Escribir(new { cierre = (CierreAnterior?)null }), Does.Not.Contain("cierre"), "sin cierre, el campo falta");
        });
    }
}
