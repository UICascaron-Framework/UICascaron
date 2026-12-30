using UICascaron.Core.Auth;

namespace UICascaron.Shell.Auth;

/// <summary>
/// Primera entrada (el PO, 20/12/2026) — El enlace «{esquema}://alta?codigo=XXXX-XXXX-XXXX» que lleva el QR del panel del
/// producto. La cámara del sistema lo abre; en Android lo recibe AperturaDelEnlaceDeAlta (filtro de intents con el
/// esquema de -p:FcEsquemaDeAlta y el host «alta») y lo deja acá. El código queda pendiente hasta que la pantalla de
/// ingreso lo toma y abre el alta con él cargado: si ya está a la vista, enseguida (Llego); si la app recién arranca,
/// al aparecer. Un enlace con otro host o sin código se ignora y lo dice la bitácora. El código no va a la bitácora:
/// sirve una vez, pero mientras no se canjee abre la cuenta.
/// </summary>
public static class EnlaceDeAlta
{
    private static string? _pendiente;

    /// <summary>Llegó un código por enlace. Se dispara en el hilo que lo recibió.</summary>
    public static event Action? Llego;

    /// <summary>Recibe el enlace que abrió la app. Devuelve si traía un código de alta.</summary>
    public static bool Recibir(string? enlace, string esquema)
    {
        if (CodigoDeAlta.LeerEnlace(enlace, esquema) is not { } codigo)
        {
            var host = Uri.TryCreate(enlace, UriKind.Absolute, out var uri) ? uri.Host : "";
            Bitacora.Log($"alta: enlace ignorado (host «{host}»): no es «{esquema}://{CodigoDeAlta.HostDelEnlace}?codigo=…» o no trae un código");
            return false;
        }
        Interlocked.Exchange(ref _pendiente, codigo);
        Bitacora.Log("alta: llegó un enlace de alta; la pantalla de alta se abre con el código cargado");
        Llego?.Invoke();
        return true;
    }

    /// <summary>Hay un código esperando que el ingreso lo tome (sin tomarlo).</summary>
    public static bool HayPendiente => Volatile.Read(ref _pendiente) is not null;

    /// <summary>El código pendiente, una sola vez (null si no hay).</summary>
    public static string? Tomar() => Interlocked.Exchange(ref _pendiente, null);
}
