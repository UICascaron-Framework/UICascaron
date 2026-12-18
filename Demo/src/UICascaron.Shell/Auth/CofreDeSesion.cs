using System.Runtime.Versioning;
using Android.Content;
using Android.Hardware.Biometrics;
using Android.OS;
using Android.Security.Keystore;
using UICascaron.Core.Auth;
using Java.Lang;
using Java.Security;
using Javax.Crypto;
using Javax.Crypto.Spec;
using Exception = System.Exception;

namespace UICascaron.Shell.Auth;

/// <summary>
/// ADR-0002, pieza A — La clave del sistema del cofre en Android (<see cref="ISelloDelSistema"/>): protegida por el
/// hardware y atada a la autenticación del dispositivo (borrador §4 «Por plataforma», ajustado por P4:
/// setUserAuthenticationParameters, API ≥ 30). Sella SÓLO la clave de datos de <see cref="CofreDeLaSesion"/> (Core):
/// la renovación se cifra con la clave de datos, que queda en memoria mientras la app está desbloqueada, y así cada
/// rotación se vuelve a cifrar sin pedir la huella. DISENO-RED-Y-AUTENTICACION.md §3.4:
///
///   — clave AES-256-GCM en AndroidKeyStore, alias «fc.sesion.refresh», con setUserAuthenticationRequired(true) +
///     setUserAuthenticationParameters(0, AUTH_BIOMETRIC_STRONG | AUTH_DEVICE_CREDENTIAL): timeout 0 = cada uso de la
///     clave (sellar o abrir) pide autenticación, y la clave sólo sirve dentro de un CryptoObject del BiometricPrompt;
///   — sellar y abrir con android.hardware.biometrics.BiometricPrompt (de la plataforma, sin paquete AndroidX) y
///     autenticadores BIOMETRIC_STRONG | DEVICE_CREDENTIAL: huella, rostro, PIN o patrón, lo que el teléfono tenga;
///   — sólo con API ≥ 30 y bloqueo de pantalla (D-03 = T1, <see cref="ReglaDelDesbloqueo"/>); con -p:FcDesbloqueo=Sistema,
///     si el teléfono no cumple, la app no abre;
///   — KeyPermanentlyInvalidatedException → <see cref="ClaveInvalidadaException"/>, y la clave se borra. Sin cuenta, el
///     cofre se vuelve a configurar después de autenticar; con cuenta, se pide la cuenta.
///
/// La clave de datos sellada («iv.datos» en base64) la guarda SesionDelUsuario en la tabla de configuración; acá sólo
/// vive la clave del Keystore.
/// </summary>
public sealed class CofreDeSesion : ISelloDelSistema
{
    /// <summary>Alias de la clave en AndroidKeyStore.</summary>
    public const string Alias = "fc.sesion.refresh";

    private const string Proveedor = "AndroidKeyStore";
    private const string Transformacion = "AES/GCM/NoPadding";
    private const int BitsDeEtiqueta = 128;

    /// <summary>D-03 = T1 — ¿Se ofrece el desbloqueo? API ≥ 30 y KeyguardManager.IsDeviceSecure.</summary>
    public (DesbloqueoLocal Desbloqueo, string? Motivo) Evaluar(bool activado)
    {
        var contexto = Android.App.Application.Context;
        var guardia = contexto.GetSystemService(Context.KeyguardService) as Android.App.KeyguardManager;
        return ReglaDelDesbloqueo.Evaluar((int)Build.VERSION.SdkInt, guardia?.IsDeviceSecure == true, activado);
    }

    /// <summary>Crea una clave nueva (borra la anterior) y cifra <paramref name="texto"/> después del diálogo del sistema.</summary>
    /// <exception cref="ExcepcionDeAutenticacion">La persona canceló el diálogo, o el sistema no pudo autenticar.</exception>
    [SupportedOSPlatform("android30.0")]
    public async Task<string> SellarAsync(string texto, CancellationToken ct)
    {
        Borrar();
        CrearClave();
        var cifrador = Cipher.GetInstance(Transformacion)!;
        cifrador.Init(CipherMode.EncryptMode, Clave());   // el Keystore elige el IV
        var autorizado = await PedirAutenticacionAsync(cifrador, "Usar la seguridad del teléfono",
            "Confirmá para proteger la app con la seguridad de este teléfono.", ct);
        var datos = autorizado.DoFinal(System.Text.Encoding.UTF8.GetBytes(texto))!;
        return Convert.ToBase64String(autorizado.GetIV()!) + "." + Convert.ToBase64String(datos);
    }

    /// <summary>Descifra el texto sellado después del diálogo del sistema (huella, rostro, PIN o patrón).</summary>
    /// <exception cref="ClaveInvalidadaException">La clave no está o quedó invalidada: se borra.</exception>
    /// <exception cref="ExcepcionDeAutenticacion">La persona canceló el diálogo, o el sistema no pudo autenticar.</exception>
    [SupportedOSPlatform("android30.0")]
    public async Task<string> AbrirAsync(string sellado, CancellationToken ct)
    {
        var partes = sellado.Split('.');
        if (partes.Length != 2) throw new ClaveInvalidadaException("El texto sellado no tiene el formato esperado.");

        var clave = Clave();
        if (clave is null)
            // Hay texto sellado pero no clave: se restauró una copia en otro teléfono o se borró. Con -p:FcDesbloqueo=Sistema
            // la base queda fuera de la copia (ADR-0002 §5), así que esto es sobre todo una clave borrada.
            throw new ClaveInvalidadaException("La clave de este teléfono ya no está.");

        var cifrador = Cipher.GetInstance(Transformacion)!;
        try
        {
            cifrador.Init(CipherMode.DecryptMode, clave, new GCMParameterSpec(BitsDeEtiqueta, Convert.FromBase64String(partes[0])));
        }
        catch (KeyPermanentlyInvalidatedException ex)
        {
            // Bloqueo de pantalla quitado (una huella nueva no la invalida: SetInvalidatedByBiometricEnrollment(false)).
            Borrar();
            throw new ClaveInvalidadaException("La seguridad del teléfono cambió (se quitó el bloqueo de pantalla).", ex);
        }

        var autorizado = await PedirAutenticacionAsync(cifrador, "Desbloquear",
            "Usá la seguridad del teléfono para entrar.", ct);
        try
        {
            return System.Text.Encoding.UTF8.GetString(autorizado.DoFinal(Convert.FromBase64String(partes[1]))!);
        }
        catch (AEADBadTagException ex)
        {
            Borrar();
            throw new ClaveInvalidadaException("El texto sellado no corresponde a la clave de este teléfono.", ex);
        }
    }

    /// <summary>Borra la clave (cofre invalidado, o pasar a configurarlo de nuevo). Sin clave, lo sellado que quede es ilegible.</summary>
    public void Borrar()
    {
        try
        {
            var almacen = KeyStore.GetInstance(Proveedor)!;
            almacen.Load(null);
            if (almacen.ContainsAlias(Alias)) almacen.DeleteEntry(Alias);
        }
        catch (Exception ex)
        {
            Bitacora.Error("cofre: borrar la clave", ex);
        }
    }

    [SupportedOSPlatform("android30.0")]
    private static void CrearClave()
    {
        var especificacion = new KeyGenParameterSpec.Builder(Alias, KeyStorePurpose.Encrypt | KeyStorePurpose.Decrypt)
            .SetBlockModes(KeyProperties.BlockModeGcm)!
            .SetEncryptionPaddings(KeyProperties.EncryptionPaddingNone)!
            .SetKeySize(256)!
            .SetUserAuthenticationRequired(true)!
            // P4 — timeout 0: cada uso pide autenticación; vale la biometría fuerte o la credencial del dispositivo.
            .SetUserAuthenticationParameters(0, (int)(KeyPropertiesAuthType.BiometricStrong | KeyPropertiesAuthType.DeviceCredential))!
            // ADR-0002 §5 — Enrolar una huella nueva NO invalida la clave: vale también la credencial del dispositivo,
            // igual que .userPresence en la rama iOS. La invalidan quitar el bloqueo de pantalla o una copia restaurada.
            .SetInvalidatedByBiometricEnrollment(false)!
            .Build();
        var generador = KeyGenerator.GetInstance(KeyProperties.KeyAlgorithmAes, Proveedor)!;
        generador.Init(especificacion);
        generador.GenerateKey();
    }

    private static IKey? Clave()
    {
        var almacen = KeyStore.GetInstance(Proveedor)!;
        almacen.Load(null);
        return almacen.GetKey(Alias, null);
    }

    /// <summary>
    /// El diálogo del sistema con el cifrador como CryptoObject: sólo después de autenticar, el Keystore deja usar la
    /// clave. Con DEVICE_CREDENTIAL no lleva botón negativo (lo pone el sistema).
    /// </summary>
    [SupportedOSPlatform("android30.0")]
    private static async Task<Cipher> PedirAutenticacionAsync(Cipher cifrador, string titulo, string subtitulo, CancellationToken ct)
    {
        var resultado = new TaskCompletionSource<Cipher>(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelacion = new CancellationSignal();
        await using var _ = ct.Register(cancelacion.Cancel);

        await MainThread.InvokeOnMainThreadAsync(() =>
        {
            var actividad = Platform.CurrentActivity
                ?? throw ExcepcionDeAutenticacion.Fallida("La app no está en primer plano: no se puede mostrar el diálogo del sistema.");
            var dialogo = new BiometricPrompt.Builder(actividad)
                .SetTitle(titulo)!
                .SetSubtitle(subtitulo)!
                .SetAllowedAuthenticators((int)(BiometricManagerAuthenticators.BiometricStrong | BiometricManagerAuthenticators.DeviceCredential))!
                .Build();
            dialogo.Authenticate(new BiometricPrompt.CryptoObject(cifrador), cancelacion, actividad.MainExecutor!, new Respuesta(resultado));
        });
        return await resultado.Task;
    }

    /// <summary>Lo que contesta el diálogo del sistema.</summary>
    [SupportedOSPlatform("android30.0")]
    private sealed class Respuesta(TaskCompletionSource<Cipher> resultado) : BiometricPrompt.AuthenticationCallback
    {
        public override void OnAuthenticationSucceeded(BiometricPrompt.AuthenticationResult? r)
        {
            if (r?.CryptoObject?.Cipher is { } cifrador) resultado.TrySetResult(cifrador);
            else resultado.TrySetException(ExcepcionDeAutenticacion.Fallida("El sistema autenticó pero no devolvió el cifrador."));
        }

        public override void OnAuthenticationError(BiometricErrorCode codigo, ICharSequence? texto)
        {
            Bitacora.Log($"cofre: diálogo del sistema terminó con {codigo} ({texto})");
            resultado.TrySetException(codigo is BiometricErrorCode.UserCanceled or BiometricErrorCode.Canceled
                ? ExcepcionDeAutenticacion.Cancelada("Cancelaste el desbloqueo.")
                : ExcepcionDeAutenticacion.Fallida($"El sistema no pudo autenticar: {texto}"));
        }

        // Un intento fallido (huella no reconocida): el diálogo sigue abierto y la persona puede reintentar.
        public override void OnAuthenticationFailed() => Bitacora.Log("cofre: intento no reconocido");
    }

    /// <summary>
    /// ¿Este sistema puede usar el cofre? API ≥ 30 (setUserAuthenticationParameters). SesionDelUsuario lo mira antes de
    /// sellar o abrir; el atributo le dice al analizador de plataforma (CA1416) que es la misma guarda que
    /// OperatingSystem.IsAndroidVersionAtLeast(30). La rama iOS (Platforms/iOS/Auth/CofreDeSesion.cs) tiene la suya.
    /// </summary>
    [SupportedOSPlatformGuard("android30.0")]
    public static bool SistemaAdmite => OperatingSystem.IsAndroidVersionAtLeast(30);
}
