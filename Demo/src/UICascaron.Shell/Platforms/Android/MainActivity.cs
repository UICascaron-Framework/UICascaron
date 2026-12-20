using Android.App;
using Android.Content.PM;
using Android.OS;
using UICascaron.Shell.Data;

namespace UICascaron.Shell;

// Maui.SplashTheme muestra el arranque de MauiSplashScreen (en Android 12 o posterior, la SplashScreen del sistema) y
// MauiAppCompatActivity pasa al tema principal al crear la actividad. Otro tema acá taparía el arranque.
[Activity(Theme = "@style/Maui.SplashTheme", MainLauncher = true, LaunchMode = LaunchMode.SingleTop,
    ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode
        | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
public class MainActivity : MauiAppCompatActivity
{
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        // R-0003 — «am start … --ez fc_autoprueba true» pide la autoprueba de datos en este arranque (Data/AutopruebaDeDatos).
        AutopruebaDeDatos.Pedida = Intent?.GetBooleanExtra("fc_autoprueba", false) ?? false;
        base.OnCreate(savedInstanceState);
        // ADR-0002, pieza A — Con -p:FcDesbloqueo=Sistema, FLAG_SECURE: el contenido no sale en la vista de recientes ni
        // en capturas o grabaciones de pantalla. La cubierta del cascarón al pasar a segundo plano llega tarde para la
        // miniatura de recientes; esta marca la corta desde el principio.
        if (IPlatformApplication.Current?.Services.GetService<ConfiguracionDelCascaron>() is { Piezas.ConDesbloqueo: true })
            Window?.SetFlags(Android.Views.WindowManagerFlags.Secure, Android.Views.WindowManagerFlags.Secure);
    }

    // camera.capture — La cámara del sistema vuelve acá, también cuando el proceso que la abrió ya murió y éste es uno
    // nuevo (entonces la foto la entrega camera.pending). Ver Catalogo/CamaraDelSistema.
    protected override void OnActivityResult(int requestCode, Result resultCode, Android.Content.Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        UICascaron.Shell.Catalogo.CamaraDelSistema.AlVolver(requestCode, resultCode);
    }
}
