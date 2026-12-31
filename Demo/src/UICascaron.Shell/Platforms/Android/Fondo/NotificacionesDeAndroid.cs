using Android.App;
using Android.Content;
using AndroidX.Core.App;
using UICascaron.Core.Sync;
using UICascaron.Shell.Sync;

namespace UICascaron.Shell.Fondo;

/// <summary>
/// notifications.local 1.0.0 en Android (D4). Desde Android 13 la notificación pide el permiso POST_NOTIFICATIONS y
/// viene apagada; antes, la persona igual puede apagarla en Ajustes. Por eso <see cref="Permitidas"/> pregunta al
/// sistema si están habilitadas (areNotificationsEnabled), y no sólo por el permiso. Sin ellas, «sin avisos» (regla 6).
/// </summary>
public sealed class NotificacionesDeAndroid : INotificacionesLocales
{
    private const string Canal = "pendientes";
    private const int IdDelAviso = 2071;

    public bool Permitidas => NotificationManagerCompat.From(Android.App.Application.Context)!.AreNotificationsEnabled();

    /// <summary>Se mostró alguna vez el diálogo del sistema (Android 13 o más): sin eso, que no sugiera el motivo no dice nada.</summary>
    private const string DialogoMostrado = "avisos.dialogoMostrado";

    /// <summary>
    /// D4 — Ya no se puede pedir: desde Android 13, se pidió antes y el sistema no sugiere el motivo (ShouldShowRationale
    /// da false después de la segunda negativa, y también antes del primer pedido: por eso la marca). Antes de Android
    /// 13 no hay diálogo: si están apagadas, sólo se encienden en Ajustes. En el hilo principal.
    /// </summary>
    public bool BloqueadasPorElSistema =>
        !Permitidas && (!OperatingSystem.IsAndroidVersionAtLeast(33)
                        || (Preferences.Default.Get(DialogoMostrado, false) && !Permissions.ShouldShowRationale<Permissions.PostNotifications>()));

    /// <summary>En el uso, con el motivo antes del diálogo del sistema cuando conviene, como la cámara (capítulo 02, §2.9).</summary>
    public async Task<bool> PedirAsync()
    {
        if (Permitidas) return true;
        // D4 — El motivo va siempre antes del diálogo del sistema, también la primera vez (notifications.request: «el
        // cascarón muestra el motivo y después el diálogo del sistema»). Antes sólo salía si el sistema lo sugería
        // (ShouldShowRationale), que en el primer pedido da false.
        if (Microsoft.Maui.Controls.Application.Current?.Windows.FirstOrDefault()?.Page is { } pagina
            && !await pagina.DisplayAlertAsync(PoliticaDelTrabajoDeFondo.TituloDelMotivo, PoliticaDelTrabajoDeFondo.Motivo, "Continuar", "Ahora no"))
            return false;
        if (OperatingSystem.IsAndroidVersionAtLeast(33)) Preferences.Default.Set(DialogoMostrado, true);
        var estado = await Permissions.RequestAsync<Permissions.PostNotifications>();
        Bitacora.Log($"avisos: permiso → {estado}; habilitadas: {Permitidas}");
        return Permitidas;
    }

    public void AvisarPendientes(int pendientes)
    {
        var contexto = Android.App.Application.Context;
        var gestor = NotificationManagerCompat.From(contexto)!;
        if (pendientes <= 0)
        {
            gestor.Cancel(IdDelAviso);
            return;
        }
        if (!gestor.AreNotificationsEnabled()) return;
        if (OperatingSystem.IsAndroidVersionAtLeast(26)
            && contexto.GetSystemService(Context.NotificationService) is NotificationManager sistema)
            sistema.CreateNotificationChannel(new NotificationChannel(Canal, "Envíos pendientes", NotificationImportance.Default));

        var abrir = contexto.PackageManager?.GetLaunchIntentForPackage(contexto.PackageName ?? "");
        var alTocar = abrir is null ? null
            : PendingIntent.GetActivity(contexto, 0, abrir, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
        var constructor = new NotificationCompat.Builder(contexto, Canal);
        constructor.SetSmallIcon(global::Android.Resource.Drawable.StatSysUpload);
        constructor.SetContentTitle(PoliticaDelTrabajoDeFondo.TextoDelAviso(pendientes));
        constructor.SetContentIntent(alTocar);
        constructor.SetAutoCancel(true);
        constructor.SetOnlyAlertOnce(true);
        var aviso = constructor.Build()!;
        // Regla 6 — El permiso se puede quitar entre la consulta y el aviso: sin permiso no hay aviso, y no es un error.
        try { gestor.Notify(IdDelAviso, aviso); }
        catch (Java.Lang.SecurityException ex) { Bitacora.Log("fondo: sin permiso para avisar: " + ex.Message); }
    }
}
