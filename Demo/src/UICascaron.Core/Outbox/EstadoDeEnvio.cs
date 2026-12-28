using UICascaron.Core.Fotos;

namespace UICascaron.Core.Outbox;

/// <summary>
/// ADR-0004, K2-1 y K2-8 — Los adjuntos de un envío según el receptor: <c>subidos</c>, los que su <c>paquete</c> ya no
/// nombra en «faltan» (quedan con su marca en el almacén), y <c>faltan</c>, los demás. Sólo en filas con adjuntos.
/// ADR-0004, K2-12 (Propuesta §3.4) — <c>avance</c>, opcional: por cada adjunto pendiente que va por la subida reanudable,
/// sus bytes y los confirmados por el receptor (el último Upload-Offset). Null si ninguno va por partes.
/// </summary>
public sealed record AdjuntosDelEnvio(IReadOnlyList<string> Subidos, IReadOnlyList<string> Faltan,
    IReadOnlyList<AvanceDelAdjunto>? Avance = null);

/// <summary>K2-12 — El avance de un adjunto por la subida reanudable: id, bytes y bytes confirmados por el receptor.</summary>
public sealed record AvanceDelAdjunto(string Id, long Bytes, long Confirmados);

/// <summary>
/// Puente 2.5.0, outbox.items (02 §2.8) — El estado de un envío, por su clave de idempotencia. <c>enviadoEn</c> en ms
/// Unix; <c>motivo</c>, con palabras de la persona, sólo en <c>rechazado</c>. <c>anulada</c> (02 §2.9, el PO 20/12/2026),
/// opcional: la anulación de este envío, si el encuestador la anuló; la original sigue con su estado propio.
/// </summary>
public sealed record EstadoDeEnvio(string Clave, string Estado, int Intentos, long? EnviadoEn = null, string? Motivo = null,
    AdjuntosDelEnvio? Adjuntos = null, AnulacionDelEnvio? Anulada = null);

/// <summary>
/// 02 §2.8 — Cómo se informa una fila del outbox. Recibe el nombre del estado de la fila del cascarón (Pendiente,
/// Enviada, Rechazada, Error, EnRevision) para que la regla se pruebe sin la base.
/// </summary>
public static class EstadosDeEnvio
{
    public const string Pendiente = "pendiente";
    public const string Enviando = "enviando";
    public const string Enviado = "enviado";
    public const string Rechazado = "rechazado";
    public const string EnRevision = "enRevision";

    /// <summary>02 §2.8 — El recibo de lo enviado (y de lo que quedó en revisión) se ve 24 h.</summary>
    public static readonly TimeSpan DuracionDelRecibo = TimeSpan.FromHours(24);

    /// <summary>
    /// Pendiente, mientras sale, es <c>enviando</c>. Enviada (el receptor contestó completo o cerradoSinAdjunto, o no
    /// trajo paquete: la regla vive en el sincronizador, K2-8) es <c>enviado</c>. Rechazada y Error son los dos
    /// <c>rechazado</c>, con su motivo. EnRevision (K3 3) es <c>enRevision</c>: «recibida, en revisión».
    /// </summary>
    public static EstadoDeEnvio Desde(string clave, string estadoDeFila, int intentos, long? enviadaEn, string? ultimoError,
        bool enviando, AdjuntosDelEnvio? adjuntos = null) => estadoDeFila switch
    {
        "Pendiente" => new(clave, enviando ? Enviando : Pendiente, intentos, Adjuntos: adjuntos),
        "Enviada" => new(clave, Enviado, intentos, enviadaEn, Adjuntos: adjuntos),
        "EnRevision" => new(clave, EnRevision, intentos, enviadaEn, Adjuntos: adjuntos),
        "Rechazada" => new(clave, Rechazado, intentos, Motivo: ultimoError ?? "El servidor no la aceptó", Adjuntos: adjuntos),
        "Error" => new(clave, Rechazado, intentos, Motivo: ultimoError ?? "No se pudo enviar y reintentar no lo arregla", Adjuntos: adjuntos),
        _ => throw new ArgumentOutOfRangeException(nameof(estadoDeFila), estadoDeFila, "Estado de fila desconocido.")
    };

    /// <summary>
    /// P4 — Una fila entra en outbox.items sólo si es del dueño visible (sin dueño visible, todas, como outbox.status) y,
    /// si se pidieron claves, si su clave está entre ellas.
    /// </summary>
    public static bool Corresponde(string? duenoDeLaFila, string? duenoVisible, string clave, IReadOnlySet<string>? pedidas) =>
        (duenoVisible is null || duenoDeLaFila == duenoVisible) && (pedidas is null || pedidas.Contains(clave));

    /// <summary>Lo enviado o en revisión se ve mientras dura el recibo; lo que no terminó, siempre.</summary>
    public static bool SeVe(string estadoDeFila, long? enviadaEn, DateTimeOffset ahora) =>
        estadoDeFila is not ("Enviada" or "EnRevision")
        || enviadaEn is { } en && en >= ahora.Subtract(DuracionDelRecibo).ToUnixTimeMilliseconds();

    /// <summary>
    /// K2-1, K2-8 — Los adjuntos de la fila según las marcas del almacén; null si la fila no tiene. En una fila terminada
    /// (enviada o en revisión) una foto que ya no está cuenta como subida: sin paquete, el cascarón la borra al enviarla.
    /// </summary>
    public static AdjuntosDelEnvio? AdjuntosDe(string clave, IReadOnlyList<string> fotos, AlmacenDeFotos almacen, bool terminada)
    {
        if (fotos.Count == 0) return null;
        var subidos = fotos.Where(id => almacen.Estado(clave, id) is var e
                                        && (e == EstadoDeLaFoto.Enviada || terminada && e == EstadoDeLaFoto.Falta)).ToArray();
        // K2-12 — El avance de los pendientes que van por partes (el último Upload-Offset guardado después de cada 204).
        var avance = fotos.Except(subidos, StringComparer.Ordinal)
            .Where(id => almacen.Estado(clave, id) == EstadoDeLaFoto.Pendiente)
            .Select(id => almacen.SubidaDe(clave, id) is { Modo: EstadoDeSubida.Reanudable } s ? new AvanceDelAdjunto(id, s.L, s.Confirmados) : null)
            .OfType<AvanceDelAdjunto>().ToArray();
        return new(subidos, fotos.Except(subidos, StringComparer.Ordinal).ToArray(), avance.Length > 0 ? avance : null);
    }
}
