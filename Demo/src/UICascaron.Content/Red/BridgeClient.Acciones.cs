using UICascaron.Core.Red;

namespace UICascaron.Content.Bridge;

// T1-6, §6.6 del plan — Filas del puente 1.4: acciones de la app y datos de referencia. Una función por fila.
public sealed partial class BridgeClient
{
    /// <summary>
    /// acciones.ejecutar — Una acción que declaró la app. Si el cascarón no la permite ahora, BridgeException con
    /// AccionBloqueada (el botón ya debería estar deshabilitado: es el doble cerrojo).
    /// </summary>
    /// <param name="clave">De idempotencia. Null: la genera el cascarón y la devuelve en el resultado. Para reintentar una
    /// SoloEnLinea que no se pudo confirmar, se manda la misma: el servidor no la duplica.</param>
    public async Task<ResultadoDeAccion> EjecutarAccionAsync(string accion, string coleccion, string id, object datos, string? clave = null) =>
        (await CallAsync<ResultadoDeEjecutar>("acciones.ejecutar", clave is null ? new { accion, coleccion, id, datos } : (object)new { accion, coleccion, id, datos, claveIdempotencia = clave })).Resultado;

    /// <summary>referencias.actualizar — Baja un conjunto (SoloEnLinea). Conjunto null y Motivo si el servidor no lo dio.</summary>
    public Task<ConjuntoActualizado> ActualizarReferenciaAsync(string conjunto) =>
        CallAsync<ConjuntoActualizado>("referencias.actualizar", new { conjunto });

    /// <summary>referencias.get — El conjunto como está en el teléfono, o null si nunca se bajó.</summary>
    public async Task<ConjuntoDeReferencia?> ObtenerReferenciaAsync(string conjunto) =>
        (await CallAsync<ConjuntoActualizado>("referencias.get", new { conjunto })).Conjunto;

    private sealed record ResultadoDeEjecutar(ResultadoDeAccion Resultado);
}

/// <summary>Respuesta de referencias.actualizar y referencias.get.</summary>
public sealed record ConjuntoActualizado(ConjuntoDeReferencia? Conjunto, string? Motivo = null);
