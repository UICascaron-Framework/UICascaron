using UICascaron.Core.Contracts.Puente;

namespace UICascaron.Core.Auth;

/// <summary>
/// ADR-0002, pieza A — Lo que el despachador del puente deja pasar mientras la app está bloqueada, con cuenta o sin
/// ella. Todo lo demás (lecturas incluidas) se rechaza con <see cref="CodigosDeError.AccionBloqueada"/> (-32005) y
/// <see cref="Mensaje"/>. Pasan: los auth.* (para desbloquear, ver el estado o cerrar la sesión), el saludo y el aviso
/// de listo del puente (el contenido tiene que poder arrancar y confirmar «Listo» debajo de la pantalla de
/// desbloqueo), device.info y network.status, y las lecturas del arranque del Kit que no traen datos de la persona:
/// outbox.status (cuentas) y actions.policy (la política de acciones). Función pura; se prueba en Gate.Tests.
/// </summary>
public static class PuertaDelDesbloqueo
{
    public const string Mensaje = "La app está bloqueada: desbloqueala con la seguridad del teléfono.";

    /// <summary>Los métodos permitidos con la app bloqueada, además de todo «auth.*».</summary>
    public static IReadOnlyList<string> Permitidos { get; } =
        ["bridge.handshake", "bridge.ready", "device.info", "network.status", "outbox.status", "actions.policy"];

    public static bool PermiteConLaAppBloqueada(string metodo) =>
        metodo.StartsWith("auth.", StringComparison.Ordinal) || Permitidos.Contains(metodo, StringComparer.Ordinal);

    /// <summary>¿El despachador rechaza <paramref name="metodo"/> con esta sesión?</summary>
    public static bool Rechaza(string metodo, SesionInformada sesion) =>
        sesion.Estado == EstadoDeSesion.Bloqueada && !PermiteConLaAppBloqueada(metodo);
}

/// <summary>Qué pantalla propia del cascarón va encima del contenido (Shell/Auth/PresentadorDeSesion.cs).</summary>
public enum PantallaDeSesion
{
    Ninguna,
    Ingreso,
    Desbloqueo
}

/// <summary>
/// La decisión del presentador, como función pura. Con -p:FcDesbloqueo=Sistema, Bloqueada tapa el contenido con la
/// pantalla de desbloqueo del cascarón siempre: sin cuenta y aunque -p:FcPantallasDeSesion sea Contenido (un contenido
/// 2.0.0 no sabe que «dispositivo» se bloquea). Lo demás sigue la regla de antes: sólo con cuenta y con
/// -p:FcPantallasDeSesion=Cascaron.
/// </summary>
public static class PantallasDeSesion
{
    public static PantallaDeSesion Buscada(SesionInformada sesion, bool pantallasEnElCascaron, bool conDesbloqueo)
    {
        if (sesion.Estado == EstadoDeSesion.Bloqueada && conDesbloqueo) return PantallaDeSesion.Desbloqueo;
        if (sesion.Modo == ModoDeSesion.Dispositivo || !pantallasEnElCascaron) return PantallaDeSesion.Ninguna;
        return sesion.Estado switch
        {
            EstadoDeSesion.SinCuenta or EstadoDeSesion.Ingresando => PantallaDeSesion.Ingreso,
            EstadoDeSesion.Bloqueada => PantallaDeSesion.Desbloqueo,
            _ => PantallaDeSesion.Ninguna
        };
    }
}

/// <summary>Cómo se entra a la app según la pieza de desbloqueo, la credencial del teléfono y el ingreso con cuenta.</summary>
public enum EntradaDeLaApp
{
    /// <summary>-p:FcDesbloqueo=Ninguno: sin puerta del sistema (Dispositivo, Activa; con cuenta, el ingreso).</summary>
    SinPuerta,
    /// <summary>Sistema y el teléfono tiene bloqueo de pantalla: el desbloqueo del sistema, y con cuenta la sesión se restaura en frío.</summary>
    DesbloqueoDelSistema,
    /// <summary>
    /// Sistema, el teléfono no tiene bloqueo de pantalla y hay ingreso (Api u Oidc): el ingreso con la cuenta en cada
    /// apertura. No se guarda nada atado a la autenticación del usuario: la renovación queda sólo en memoria.
    /// </summary>
    IngresoEnCadaApertura,
    /// <summary>Sistema, el teléfono no tiene bloqueo de pantalla y no hay ingreso: la app no abre y dice el motivo.</summary>
    NoAbre
}

/// <summary>
/// ADR-0002 §2, enmienda 1 — El teléfono sin credencial (sin PIN, patrón, contraseña ni huella). Una clave del Keystore
/// atada a la autenticación del usuario sólo se puede crear con bloqueo de pantalla, y queda invalidada para siempre
/// cuando se lo quita (KeyGenParameterSpec.Builder#setUserAuthenticationRequired). Con ingreso, la cuenta reemplaza a la
/// seguridad del teléfono: se pide en cada apertura. Sin ingreso no hay con qué probar que la persona está: la app no
/// abre. Función pura; se prueba en Gate.Tests (PuertaDelDesbloqueoTests).
/// </summary>
public static class SinCredencialDelDispositivo
{
    public const string MotivoIngresoEnCadaApertura =
        "Este teléfono no tiene bloqueo de pantalla: ingresá con tu cuenta cada vez que abras la app. Lo pendiente se conserva.";

    /// <param name="conDesbloqueo">-p:FcDesbloqueo=Sistema.</param>
    /// <param name="telefonoAdmite">El teléfono cumple <see cref="ReglaDelDesbloqueo"/> (Android 11 o más y bloqueo de pantalla).</param>
    /// <param name="modo">Dispositivo (-p:FcIngreso=Ninguno), Api u Oidc.</param>
    public static EntradaDeLaApp Entrada(bool conDesbloqueo, bool telefonoAdmite, ModoDeSesion modo) =>
        !conDesbloqueo ? EntradaDeLaApp.SinPuerta
        : telefonoAdmite ? EntradaDeLaApp.DesbloqueoDelSistema
        : modo == ModoDeSesion.Dispositivo ? EntradaDeLaApp.NoAbre
        : EntradaDeLaApp.IngresoEnCadaApertura;

    /// <summary>¿Se guarda la renovación (cifrada en el cofre) para restaurar la sesión en un arranque en frío?</summary>
    public static bool GuardaLaRenovacion(EntradaDeLaApp entrada) => entrada == EntradaDeLaApp.DesbloqueoDelSistema;

    /// <summary>
    /// El estado con cuenta en un arranque en frío. Con el desbloqueo del sistema, una identidad y su renovación
    /// cifrada, la sesión se restaura: Bloqueada, y el desbloqueo la deja Activa sin volver a ingresar. En cualquier
    /// otro caso, SinCuenta (el ingreso).
    /// </summary>
    public static EstadoDeSesion AlArrancarConCuenta(EntradaDeLaApp entrada, bool hayIdentidad, bool hayRenovacionCifrada, bool cofreActivado) =>
        GuardaLaRenovacion(entrada)
            ? TransicionesDeSesion.AlArrancar(hayIdentidad && hayRenovacionCifrada, cofreActivado)
            : EstadoDeSesion.SinCuenta;
}
