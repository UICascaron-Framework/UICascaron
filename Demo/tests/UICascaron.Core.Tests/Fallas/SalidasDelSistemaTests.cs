using UICascaron.Core.Fallas;

namespace UICascaron.Core.Tests.Fallas;

[TestFixture]
public class SalidasDelSistemaTests
{
    private const string Paquete = "com.ejemplo.app";

    [Test]
    public void SaltaLaDelProcesoAisladoDelWebViewQueVieneDelante()
    {
        // Como en el dispositivo: la #0 es del proceso aislado del WebView (OTHER 13), 52 ms después de la nuestra.
        var aislado = new SalidaDelSistema(13, 0, 1_052, "isolated not needed");
        var nuestra = new SalidaDelSistema(10, 0, 1_000, "kill background");
        var salidas = new[]
        {
            new SalidaDeUnProceso("com.google.android.webview:sandboxed_process0:org.chromium.content.app.SandboxedProcessService0:0", aislado),
            new SalidaDeUnProceso(Paquete, nuestra),
        };

        Assert.That(SalidasDelSistema.DelProcesoPrincipal(salidas, Paquete), Is.EqualTo(nuestra));
    }

    [Test]
    public void TomaLaMasRecienteDelProcesoPrincipal()
    {
        var reciente = new SalidaDelSistema(3, 9, 2_000, "lmk");
        var vieja = new SalidaDelSistema(10, 0, 1_000);
        var salidas = new[] { new SalidaDeUnProceso(Paquete, reciente), new SalidaDeUnProceso(Paquete, vieja) };

        Assert.That(SalidasDelSistema.DelProcesoPrincipal(salidas, Paquete), Is.EqualTo(reciente));
    }

    [Test]
    public void NoTomaUnProcesoSecundarioDelPaqueteNiUnoSinNombre()
    {
        var salidas = new[]
        {
            new SalidaDeUnProceso(Paquete + ":remoto", new SalidaDelSistema(13, 0, 3_000)),
            new SalidaDeUnProceso(null, new SalidaDelSistema(13, 0, 2_000)),
        };

        Assert.That(SalidasDelSistema.DelProcesoPrincipal(salidas, Paquete), Is.Null);
    }

    [Test]
    public void SinListaOVaciaEsNull()
    {
        Assert.That(SalidasDelSistema.DelProcesoPrincipal(null, Paquete), Is.Null);
        Assert.That(SalidasDelSistema.DelProcesoPrincipal([], Paquete), Is.Null);
    }
}
