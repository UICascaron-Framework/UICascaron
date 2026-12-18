using UICascaron.Core.Contracts.Puente;

namespace UICascaron.Core.Auth;

/// <summary>
/// Un auth.* que no terminó: la persona canceló (navegador cerrado, diálogo del sistema cancelado) o el ingreso falló
/// (invalid_grant, clave invalidada, sin bloqueo de pantalla, emisor inalcanzable). El despachador del puente la
/// devuelve como error del sobre con <see cref="Codigo"/> (DISENO §6.4); el mensaje es para la persona.
/// </summary>
public sealed class ExcepcionDeAutenticacion(int codigo, string mensaje, Exception? causa = null) : Exception(mensaje, causa)
{
    /// <summary>
    /// <see cref="CodigosDeError.AutenticacionCancelada"/>, <see cref="CodigosDeError.AutenticacionFallida"/> o, para un
    /// ingreso que este cascarón no tiene, <see cref="CodigosDeError.CapacidadNoDisponible"/>.
    /// </summary>
    public int Codigo { get; } = codigo;

    public static ExcepcionDeAutenticacion Cancelada(string mensaje) => new(CodigosDeError.AutenticacionCancelada, mensaje);

    public static ExcepcionDeAutenticacion Fallida(string mensaje, Exception? causa = null) =>
        new(CodigosDeError.AutenticacionFallida, mensaje, causa);

    /// <summary>
    /// ADR-0002 — auth.signInWithPassword en un cascarón sin -p:FcIngreso=Api: el ingreso con usuario y clave sólo existe
    /// contra la API del producto (no hay canje de clave contra un emisor OIDC, RFC 9700 §2.4).
    /// </summary>
    public static ExcepcionDeAutenticacion SinIngresoConClave() =>
        new(CodigosDeError.CapacidadNoDisponible, ParametrosDeSesion.MotivoSinIngresoConClave);

    /// <summary>ADR-0002, pieza A — auth.enableUnlock o auth.lock en un cascarón con -p:FcDesbloqueo=Ninguno.</summary>
    public static ExcepcionDeAutenticacion SinDesbloqueo() =>
        new(CodigosDeError.CapacidadNoDisponible, ParametrosDeSesion.MotivoSinDesbloqueo);
}
