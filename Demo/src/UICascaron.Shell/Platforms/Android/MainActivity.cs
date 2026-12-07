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
    }
}
