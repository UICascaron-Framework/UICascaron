using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using UICascaron.Core.Auth;

namespace UICascaron.Shell.Auth;

/// <summary>
/// Primera entrada (el PO, 20/12/2026) — Recibe «{esquema}://alta?codigo=…» (decisión 1 de la presidencia: el QR lleva
/// un enlace que abre la app, sin dependencias). Como CallbackDeAutenticacion, es una actividad de paso: deja el enlace
/// en EnlaceDeAlta y trae MainActivity al frente (ClearTop + SingleTop: si la app ya está abierta, la misma instancia,
/// sin una segunda ventana). El esquema sale de -p:FcEsquemaDeAlta por el marcador fcEsquemaDeAlta del .csproj.
/// Para probar sin cámara: adb shell am start -a android.intent.action.VIEW -d '{esquema}://alta?codigo=XXXX-XXXX-XXXX'.
/// </summary>
[Activity(NoHistory = true, Exported = true, Theme = "@android:style/Theme.Translucent.NoTitleBar")]
[IntentFilter([Intent.ActionView],
    Categories = [Intent.CategoryDefault, Intent.CategoryBrowsable],
    DataScheme = "${fcEsquemaDeAlta}",
    DataHost = CodigoDeAlta.HostDelEnlace)]
public sealed class AperturaDelEnlaceDeAlta : Activity
{
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        var esquema = IPlatformApplication.Current?.Services.GetService<ConfiguracionDelCascaron>()?.EsquemaDeAlta
            ?? PackageName ?? "";
        EnlaceDeAlta.Recibir(Intent?.DataString, esquema);
        var abrir = new Intent(this, typeof(MainActivity));
        abrir.AddFlags(ActivityFlags.ClearTop | ActivityFlags.SingleTop | ActivityFlags.NewTask);
        StartActivity(abrir);
        Finish();
    }
}
