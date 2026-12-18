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
