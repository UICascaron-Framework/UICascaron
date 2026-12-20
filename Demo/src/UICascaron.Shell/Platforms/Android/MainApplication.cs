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
            // La lista viene de la más reciente a la más vieja; con maxNum 1, sólo la última (pid 0: cualquiera).
            var gestor = (ActivityManager?)GetSystemService(ActivityService);
            var ultima = gestor?.GetHistoricalProcessExitReasons(PackageName, 0, 1)?.FirstOrDefault();
            Fallas.AlArrancar(ultima is null ? null
                : new SalidaDelSistema((int)ultima.Reason, ultima.Status, ultima.Timestamp, ultima.Description));
        }
        catch (Exception ex)
        {
            Bitacora.Error("fallas: no se pudo leer la salida anterior (ApplicationExitInfo)", ex);
        }
    }
}
