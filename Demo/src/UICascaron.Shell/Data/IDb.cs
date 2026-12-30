using UICascaron.Core.Contracts.Encuestas;

namespace UICascaron.Shell.Data;

/// <summary>
/// P5 — Todo lo que el cascarón guarda en el teléfono pasa por esta interfaz (D-05: EF Core SQLite detrás de IDb).
/// Así el resto del código no sabe que hay EF Core abajo, y cambiar de motor (S1 o S3, condición de revisión de P5)
/// no toca a nadie más.
/// </summary>
public interface IDb
{
    /// <summary>Crea la base si no existe y comprueba el número de esquema. Lanza <see cref="EsquemaIncompatibleException"/>.</summary>
    Task AbrirAsync(CancellationToken ct = default);

    // --- Documentos del contenido ---
    Task<FilaDeDocumento?> ObtenerDocumentoAsync(string coleccion, string id, CancellationToken ct = default);
    Task<IReadOnlyList<FilaDeDocumento>> ListarDocumentosAsync(string coleccion, CancellationToken ct = default);

    /// <summary>Crea o reemplaza. Con <paramref name="versionEsperada"/> lanza <see cref="ConflictoDeVersionException"/> si no coincide.</summary>
    Task<int> GuardarDocumentoAsync(string coleccion, string id, int versionDeForma, string json, int? versionEsperada, CancellationToken ct = default);

    Task<bool> BorrarDocumentoAsync(string coleccion, string id, CancellationToken ct = default);

    /// <summary>
    /// P5 — Guarda el documento y su fila del outbox en UNA transacción: o quedan los dos o ninguno.
    /// Devuelve false si la clave de idempotencia ya estaba (no se duplica).
    /// </summary>
    Task<bool> GuardarYEncolarAsync(FilaDeDocumento documento, FilaDeOutbox fila, CancellationToken ct = default);

    // --- Outbox ---
    Task<IReadOnlyList<FilaDeOutbox>> ListarOutboxSinEnviarAsync(CancellationToken ct = default);
    /// <summary>02 §2.8, outbox.items — Las filas sin terminar y las enviadas o en revisión desde <paramref name="enviadasDesde"/> (ms Unix).</summary>
    Task<IReadOnlyList<FilaDeOutbox>> ListarOutboxParaEstadosAsync(long enviadasDesde, CancellationToken ct = default);
    Task ActualizarFilaAsync(FilaDeOutbox fila, CancellationToken ct = default);
    /// <summary>02 §2.9 — La fila del outbox con esa clave de idempotencia, en cualquier estado; null si no está.</summary>
    Task<FilaDeOutbox?> ObtenerFilaDeOutboxAsync(string clave, CancellationToken ct = default);
    /// <summary>02 §2.9 — Encola una fila sola (la anulación, sin documento). False si la clave ya estaba.</summary>
    Task<bool> GuardarFilaDeOutboxAsync(FilaDeOutbox fila, CancellationToken ct = default);
    Task<(int Pendientes, int Rechazadas)> ContarOutboxAsync(CancellationToken ct = default);

    /// <summary>
    /// P4, folio 038 — Como <see cref="ContarOutboxAsync"/>, sólo las filas de <paramref name="dueno"/> (las de otra identidad
    /// son invisibles). Con null cuenta todas, como en A3.
    /// </summary>
    Task<(int Pendientes, int Rechazadas)> ContarOutboxDeAsync(string? dueno, CancellationToken ct = default);

    /// <summary>
    /// K3 4 (el PO, 21/12/2026) — Cuántas filas pendientes son de otros dueños que <paramref name="duenoVisible"/>, sin
    /// leer nada de ellas (PropiedadDelOutbox.EsDeOtroDueno). Con null (modo Dispositivo), 0.
    /// </summary>
    Task<int> ContarPendientesDeOtrosAsync(string? duenoVisible, CancellationToken ct = default);

    /// <summary>
    /// Propuesta del expediente 0003, §3.2 — Lo que cuenta el comprobante: pendientes y «en revisión» (K3 3) de
    /// <paramref name="dueno"/>, y los pendientes de las otras cuentas del teléfono (respuesta 4 del PO). Con
    /// <paramref name="dueno"/> null (sin cuenta), todas las filas y ningún otro dueño.
    /// </summary>
    Task<(int Pendientes, int EnRevision, int OtrosDuenos)> ContarParaComprobanteAsync(string? dueno, CancellationToken ct = default);

    // --- Definiciones (P13.3) ---
    Task GuardarDefinicionAsync(DefinicionEncuesta definicion, string json, CancellationToken ct = default);
    Task<FilaDeDefinicion?> ObtenerDefinicionAsync(string encuestaId, int version, CancellationToken ct = default);
    Task<IReadOnlyList<FilaDeDefinicion>> ListarDefinicionesAsync(string? encuestaId = null, CancellationToken ct = default);

    // --- Versión de contenido y configuración ---
    Task AnotarVersionDeContenidoAsync(string version, string evento, CancellationToken ct = default);
    Task<IReadOnlyList<FilaDeVersionDeContenido>> UltimosEventosDeContenidoAsync(int cantidad, CancellationToken ct = default);
    Task<string?> LeerConfiguracionAsync(string clave, CancellationToken ct = default);
    Task EscribirConfiguracionAsync(string clave, string valor, CancellationToken ct = default);

    /// <summary>ADR-0005 — Todas las filas de la tabla «ajustes».</summary>
    Task<IReadOnlyList<FilaDeAjuste>> ListarAjustesAsync(CancellationToken ct = default);
    /// <summary>Guarda una fila de «ajustes»; con valor null la borra.</summary>
    Task GuardarAjusteAsync(string dueno, string clave, string? valor, CancellationToken ct = default);
    /// <summary>Pieza 2.2 — Borra la elección de esa clave para todos los dueños del equipo (volver a lo sugerido).</summary>
    Task BorrarEleccionesDeClaveAsync(string clave, CancellationToken ct = default);
}

/// <summary>La base del teléfono tiene otro número de esquema: este binario no arranca sobre ella (C-1, VPI §2.7 cláusula 2).</summary>
public sealed class EsquemaIncompatibleException(int encontrado, int exigido)
    : Exception($"La base local tiene el esquema {encontrado} y este cascarón exige el {exigido}.")
{
    public int Encontrado { get; } = encontrado;
    public int Exigido { get; } = exigido;
}

/// <summary>Otro cambió el documento: la versión esperada no coincide (D-04).</summary>
public sealed class ConflictoDeVersionException(int esperada, int actual)
    : Exception($"Se esperaba la versión {esperada} y el documento está en la {actual}.");
