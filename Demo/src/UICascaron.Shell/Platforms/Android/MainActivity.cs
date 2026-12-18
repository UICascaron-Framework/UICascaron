using Android.App;
using Android.Content.PM;
using Android.OS;
using UICascaron.Shell.Data;

namespace UICascaron.Shell;

[Activity(Theme = "@style/Maui.MainTheme.NoActionBar", MainLauncher = true, LaunchMode = LaunchMode.SingleTop,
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
}
