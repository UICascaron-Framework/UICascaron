namespace UICascaron.Core.Contracts.Puente;

/// <summary>
/// Una capacidad del dispositivo que el cascarón implementa (P12): id estable, versión PROPIA de la
/// entrada (P7) y lo que declara en cada plataforma. El manifiesto de la app (AndroidManifest.xml,
/// Info.plist) declara sólo lo que este catálogo implementa; la compuerta lo compara (P8).
/// </summary>
/// <param name="Id">Estable, por ejemplo «device.info». No se reutiliza.</param>
/// <param name="Version">SemVer de la entrada. El contenido la pide en <c>requires</c> con un rango.</param>
/// <param name="PermisosAndroid">Permisos <c>uses-permission</c> que la entrada necesita.</param>
/// <param name="ClavesDeUsoIos">Claves <c>NS*UsageDescription</c> de Info.plist (rama iOS: diseño, NO VERIFICADO).</param>
/// <param name="ConsultasAndroid">Acciones de intent que la entrada declara en <c>&lt;queries&gt;</c> del AndroidManifest
/// (visibilidad de paquetes, API ≥ 30). La compuerta las compara con el manifiesto (P8).</param>
public sealed record EntradaDelCatalogo(
    string Id,
    VersionSemantica Version,
    IReadOnlyList<string> PermisosAndroid,
    IReadOnlyList<string> ClavesDeUsoIos,
    IReadOnlyList<string>? ConsultasAndroid = null)
{
    /// <summary><see cref="ConsultasAndroid"/> sin null: una entrada sin consultas devuelve una lista vacía.</summary>
    public IReadOnlyList<string> ConsultasAndroidDeclaradas => ConsultasAndroid ?? [];
}

/// <summary>Lo que el handshake informa de cada entrada: id y versión.</summary>
public sealed record EntradaVersionada(string Id, VersionSemantica Version);

/// <summary>
/// El catálogo es una CONSTANTE del cascarón (P7, P12). Vive en Core —y no en el proyecto MAUI— para que
/// la instantánea del contrato y la compuerta lo lean sin compilar Android; el cascarón lo usa tal cual.
/// Catálogo de la demo: sólo lo que su contenido usa (P12). El único permiso de tiempo de ejecución es el de la cámara
/// (camera.capture), y se pide en el uso.
/// </summary>
public static class CatalogoDeCapacidades
{
    public static IReadOnlyList<EntradaDelCatalogo> Entradas { get; } =
    [
        new("device.info", VersionSemantica.Parse("1.0.0"), [], []),
        // ACCESS_NETWORK_STATE es un permiso «normal»: se concede al instalar, no se pide en el uso.
        // 1.1.0 (incremento de red, folio 038): network.status y network.changed suman el estado combinado
        // (borrador §6) como campos opcionales. Menor de la entrada: el contenido que pide >=1.0.0 <2.0.0 sigue andando.
        new("network.status", VersionSemantica.Parse("1.1.0"), ["android.permission.ACCESS_NETWORK_STATE"], []),
        // auth.session 1.0.0 (folio 038, P4): sesión OIDC y desbloqueo con la seguridad del teléfono.
        //   USE_BIOMETRIC: permiso «normal» de BiometricPrompt (huella, rostro o credencial del dispositivo).
        //   <queries> CustomTabsService: con API ≥ 30 el cascarón no ve el navegador de Custom Tabs sin declararlo
        //   (visibilidad de paquetes); WebAuthenticator abre el navegador del sistema (RFC 8252).
        //   NSFaceIDUsageDescription: rama iOS, diseño (P9, NO VERIFICADO).
        // 1.1.0 (login tradicional, 2026-10-30): signInWithPassword, lock y modoDeIngreso. Menor de la entrada.
        // 2.0.0 (ADR-0002, pieza B): SesionInformada.modo admite «api» y signInWithPassword habla con la API del
        //   producto, no con un emisor. Mayor de la entrada: los enums del puente son estrictos y un contenido 1.x no
        //   sabe leer el valor nuevo. Por eso el puente pasa a 2.0.0 (P7: un contenido que pide auth.session <2.0.0
        //   dejaría de encontrarla y se abriría sin puerta). Con -p:FcIngreso=Api, además, el predicado exige
        //   auth.session ≥2.0.0 en requires (PiezasDeAutenticacion.RequisitosDelContenido): segunda defensa.
        // 2.1.0 (ADR-0002, pieza A): semántica nueva sin valores nuevos de enum. Con -p:FcDesbloqueo=Sistema la sesión
        //   «dispositivo» puede estar «bloqueada» y tener el desbloqueo «activado»; auth.lock y auth.unlock andan sin
        //   cuenta. Menor de la entrada (y del puente, P7). Un contenido 2.0.0 queda tapado por la pantalla de
        //   desbloqueo del cascarón, y el predicado sigue exigiendo ≥2.0.0 con Sistema.
        new("auth.session", VersionSemantica.Parse("2.1.0"), ["android.permission.USE_BIOMETRIC"], ["NSFaceIDUsageDescription"],
            ["android.support.customtabs.action.CustomTabsService"]),
        // camera.capture 1.0.0 (puente 2.2.0, entrada nueva: menor). Foto con la cámara del sistema (MediaPicker de MAUI).
        //   CAMERA: permiso «peligroso», se pide en el uso con su motivo y nunca al instalar (Fotos/FotoCapturada.cs,
        //   PermisoDeCamara). MAUI lo exige antes de abrir la cámara.
        //   WRITE_EXTERNAL_STORAGE, sólo con android:maxSdkVersion="32" en el manifiesto: MediaPicker.CapturePhotoAsync de
        //   MAUI 10 lo exige debajo de Android 13 (EnsureGrantedAsync<StorageWrite>); también se pide en el uso. Desde
        //   Android 13 el permiso no existe y no se declara.
        //   <queries> IMAGE_CAPTURE: con API ≥ 30, MAUI no encuentra la app de la cámara sin declararlo (visibilidad de paquetes).
        //   NSCameraUsageDescription: rama iOS, diseño (P9, NO VERIFICADO).
        new("camera.capture", VersionSemantica.Parse("1.0.0"),
            ["android.permission.CAMERA", "android.permission.WRITE_EXTERNAL_STORAGE"], ["NSCameraUsageDescription"],
            ["android.media.action.IMAGE_CAPTURE"]),

        // config.managed 1.0.0 (puente 2.6.0, entrada nueva: menor). ADR-0005, K2-5: la configuración en
        //   dos capas (fijo > usuario > sugerido > defecto) con el esquema de ajustes de la app en el contenedor. No toca
        //   el dispositivo: sin permisos. Apagada, la app usa sólo valores por defecto y del usuario.
        new("config.managed", VersionSemantica.Parse("1.0.0"), [], []),

        // notifications.local 1.0.0 (puente 2.9.0, entrada nueva: menor). D4, ADR-0004 regla 6: el aviso «hay N
        //   pendientes: abrí la app» del trabajo de fondo. POST_NOTIFICATIONS: permiso «peligroso» desde Android 13; se
        //   pide en el uso con su motivo, como camera.capture (Platforms/Android/Fondo/NotificacionesDeAndroid.cs). Sin
        //   él, «sin avisos». iOS no se miró: sin claves del Info.plist.
        new("notifications.local", VersionSemantica.Parse("1.0.0"), ["android.permission.POST_NOTIFICATIONS"], [])
    ];

    public static EntradaDelCatalogo? Buscar(string id) =>
        Entradas.FirstOrDefault(e => string.Equals(e.Id, id, StringComparison.Ordinal));

    public static IReadOnlyList<EntradaVersionada> Versionadas() =>
        [.. Entradas.Select(e => new EntradaVersionada(e.Id, e.Version))];
}
