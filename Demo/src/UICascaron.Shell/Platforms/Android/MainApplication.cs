using Android.App;
using Android.Runtime;
using UICascaron.Core.Fallas;

namespace UICascaron.Shell;

[Application]
public class MainApplication(IntPtr handle, JniHandleOwnership ownership) : MauiApplication(handle, ownership)
{
    protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();

    /// <summary>
    /// Captura de fallas en Android:
    ///   - una excepción administrada sin manejar que llega por Java (AndroidEnvironment.UnhandledExceptionRaiser) se
    ///     anota antes de que muera el proceso; no se marca como manejada: la app se cierra igual;
    ///   - al arrancar, la salida anterior que informa el sistema (ApplicationExitInfo, Android 11 o posterior), para
    ///     avisar un cierre inesperado una vez. En versiones anteriores no hay nada que leer.
    /// </summary>
    public override void OnCreate()
    {
        AndroidEnvironment.UnhandledExceptionRaiser += (_, e) => Fallas.SinManejo("sinManejoAndroid", e.Exception);
        base.OnCreate();   // MAUI arma la app acá: CreateMauiApp inicia la captura de fallas
        LeerLaSalidaAnterior();
    }

    private void LeerLaSalidaAnterior()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            Fallas.AlArrancar(null);
            return;
        }
        try
        {
            // La lista viene de la más reciente a la más vieja, y con el pid 0 trae las de todos los procesos del paquete:
            // la última suele ser la del proceso aislado del WebView, que muere después del nuestro. Se piden varias y se
            // toma la del proceso principal (SalidasDelSistema.DelProcesoPrincipal, probado en Core).
            var gestor = (ActivityManager?)GetSystemService(ActivityService);
            // Un bucle y no un Select: la guarda de versión de arriba no llega al analizador dentro de una lambda (CA1416).
            var salidas = new List<SalidaDeUnProceso>();
            foreach (var s in gestor?.GetHistoricalProcessExitReasons(PackageName, 0, SalidasDelSistema.CuantasPedir) ?? [])
                salidas.Add(new SalidaDeUnProceso(s.ProcessName, new SalidaDelSistema((int)s.Reason, s.Status, s.Timestamp, s.Description)));
            Fallas.AlArrancar(SalidasDelSistema.DelProcesoPrincipal(salidas, PackageName ?? ""));
        }
        catch (Exception ex)
        {
            Bitacora.Error("fallas: no se pudo leer la salida anterior (ApplicationExitInfo)", ex);
        }
    }
}
