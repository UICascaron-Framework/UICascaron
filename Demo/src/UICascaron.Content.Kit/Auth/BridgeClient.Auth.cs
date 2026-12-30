using UICascaron.Core.Auth;

namespace UICascaron.Content.Bridge;

// Folio 038 — Filas auth.* del puente 1.1 (DISENO-RED-Y-AUTENTICACION.md §6). Al contenido sólo le llega
// SesionInformada: nunca un token (P3). Archivo del constructor de autenticación.
public sealed partial class BridgeClient
{
    public async Task<SesionInformada> AuthStatusAsync() => (await CallAsync<ConSesion>("auth.status")).Sesion;

    /// <summary>Abre el navegador del sistema; la llamada vuelve cuando el navegador vuelve (o la persona lo cierra).</summary>
    public async Task<SesionInformada> AuthSignInAsync() => (await CallAsync<ConSesion>("auth.signIn")).Sesion;

    /// <summary>
    /// Ingreso con usuario y clave (modo Api, «auth.session» 2.0.0): la credencial cruza el puente UNA vez, por este
    /// método; el cascarón la lleva a la API del producto y la descarta. En otro modo el cascarón responde
    /// CapacidadNoDisponible (-32002); con credenciales rechazadas o demasiados intentos, AutenticacionFallida (-32007).
    /// No se registra: CallAsync no escribe parámetros en la consola.
    /// </summary>
    public async Task<SesionInformada> AuthSignInWithPasswordAsync(string usuario, string clave) =>
        (await CallAsync<ConSesion>("auth.signInWithPassword", new { usuario, clave })).Sesion;

    /// <summary>
    /// Primera entrada (puente 2.8.0; el PO, 20/12/2026): canjea el código de alta y elige la clave nueva. La clave cruza
    /// el puente UNA vez, como en <see cref="AuthSignInWithPasswordAsync"/>. Sin -p:FcIngreso=Api, CapacidadNoDisponible
    /// (-32002); código que no sirve, clave corta o demasiados intentos, AutenticacionFallida (-32007) con el texto para
    /// la persona. No se registra.
    /// </summary>
    public async Task<SesionInformada> AuthSignInWithCodeAsync(string codigo, string clave) =>
        (await CallAsync<ConSesion>("auth.signInWithCode", new { codigo, clave })).Sesion;

    /// <summary>
    /// Puente 1.2: bloquea ya; el desbloqueo es el diálogo del sistema (auth.unlock). Con «auth.session» 2.1.0 vale
    /// también sin cuenta (modo Dispositivo), si el cascarón trae el desbloqueo del sistema (ADR-0002, pieza A).
    /// </summary>
    public async Task<SesionInformada> AuthLockAsync() => (await CallAsync<ConSesion>("auth.lock")).Sesion;

    /// <summary>
    /// Fila de la tabla del puente. Con «auth.session» 2.1.0 el contenido no la necesita: con el desbloqueo del
    /// sistema el cascarón lo activa él solo en el primer arranque, y sin esa pieza responde CapacidadNoDisponible
    /// (-32002). La puerta del Kit ya no la llama; queda para quien hable con la tabla completa.
    /// </summary>
    public async Task<SesionInformada> AuthEnableUnlockAsync() => (await CallAsync<ConSesion>("auth.enableUnlock")).Sesion;

    /// <summary>El diálogo del sistema (huella, rostro, PIN o patrón). Con «auth.session» 2.1.0, con cuenta o sin ella.</summary>
    public async Task<SesionInformada> AuthUnlockAsync() => (await CallAsync<ConSesion>("auth.unlock")).Sesion;

    public async Task<(SesionInformada Sesion, int PendientesConservados)> AuthSignOutAsync()
    {
        var r = await CallAsync<CierreDeSesion>("auth.signOut");
        return (r.Sesion, r.PendientesConservados);
    }

    /// <summary>Primera entrada (puente 2.8.0): el código del último enlace de alta, una sola vez (null si no hay).</summary>
    public async Task<string?> AuthTakeSignupCodeAsync() =>
        (await CallAsync<ConCodigo>("auth.takeSignupCode", new { })).Codigo;

    private sealed record ConCodigo(string? Codigo);

    private sealed record ConSesion(SesionInformada Sesion);

    private sealed record CierreDeSesion(SesionInformada Sesion, int PendientesConservados);
}
