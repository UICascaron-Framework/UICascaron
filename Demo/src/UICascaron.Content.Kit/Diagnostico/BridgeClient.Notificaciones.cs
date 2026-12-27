namespace UICascaron.Content.Bridge;

// Puente 2.7.0: los avisos del teléfono («notifications.local» 1.0.0, opcional en la declaración del contenido). D4: el
// permiso se pide en el uso, con el motivo antes, y se trata igual que el de la cámara (capítulo 02, §2.9).
public sealed partial class BridgeClient
{
    /// <summary>
    /// notifications.status — Si el sistema deja que la app publique avisos. Sin permiso, la app y Diagnóstico muestran
    /// «sin avisos» y el trabajo de fondo no puede avisar de lo pendiente (K2-6).
    /// </summary>
    public Task<EstadoDeLosAvisos> NotificationsStatusAsync() => CallAsync<EstadoDeLosAvisos>("notifications.status");

    /// <summary>
    /// notifications.request — Pide el permiso: el cascarón muestra el motivo y después el diálogo del sistema.
    /// </summary>
    /// <exception cref="BridgeException">
    /// <see cref="BridgeException.EsPermisoDenegado"/>: la persona no dio permiso; <see cref="BridgeException.Mensaje"/> es
    /// el texto del cascarón para mostrarle (puede decirle que lo active en Ajustes), como en camera.capture.
    /// </exception>
    public Task<EstadoDeLosAvisos> NotificationsRequestAsync() => CallAsync<EstadoDeLosAvisos>("notifications.request");
}

/// <summary>Puente 2.7.0 — La respuesta de notifications.status y notifications.request.</summary>
public sealed record EstadoDeLosAvisos(bool Permitidas);
