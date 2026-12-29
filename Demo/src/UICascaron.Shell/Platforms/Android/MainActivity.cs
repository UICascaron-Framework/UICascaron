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
        // CARTA-81 (falla 1c) — Sin autocompletado del sistema en toda la actividad. Quién lo pide: el campo HTML del
        // contenido, como hijo virtual del WebView (dumpsys autofill: «i=1073741824:65536», id:virtualId, servicio
        // com.google.android.gms y después el aumentado AiAiAugmentedAutofillService con la misma sesión), no el Entry
        // de IngresoPage (sería un id sin «:virtualId»). El noExcludeDescendants que ContenidoPage pone en el WebView
        // no alcanzó: Chromium avisa la entrada al campo con AutofillManager.notifyViewEntered(vista, idVirtual, …), y
        // esa marca gobierna el recorrido de la estructura, no ese aviso [SIN VERIFICAR en el código de Chromium].
        // Se excluye la raíz (DecorView) con IMPORTANT_FOR_AUTOFILL_NO_EXCLUDE_DESCENDANTS: «the view is not important
        // for autofill, and its children (if any) will not be traversed» (developer.android.com/reference/android/view/
        // View#IMPORTANT_FOR_AUTOFILL_NO_EXCLUDE_DESCENDANTS; guía: developer.android.com/identity/autofill/autofill-optimize,
        // «Ensure data is available»). autocomplete="off" en el HTML no alcanza: MDN, «autocomplete» — los navegadores
        // pueden ignorarlo en campos de ingreso. AutofillManager.disableAutofillServices() no se usa: apaga el servicio
        // del usuario para todo el teléfono. WebSettings.SaveFormData no sirve desde Android 8 (el guardado de
        // formularios del WebView quedó a cargo del autocompletado del sistema) [SIN VERIFICAR, cita de memoria].
        if (OperatingSystem.IsAndroidVersionAtLeast(26) && Window?.DecorView is { } raiz)
            raiz.ImportantForAutofill = Android.Views.ImportantForAutofill.NoExcludeDescendants;
    }

    // camera.capture — La cámara del sistema vuelve acá, también cuando el proceso que la abrió ya murió y éste es uno
    // nuevo (entonces la foto la entrega camera.pending). Ver Catalogo/CamaraDelSistema.
    protected override void OnActivityResult(int requestCode, Result resultCode, Android.Content.Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        UICascaron.Shell.Catalogo.CamaraDelSistema.AlVolver(requestCode, resultCode);
    }
}
