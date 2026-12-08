using UICascaron.Core.Contracts;
using UICascaron.Core.Red;
using UICascaron.Shell.Data;

namespace UICascaron.Shell.Red;

/// <summary>
/// T1-6, faltante 2 de §6.6 — Los conjuntos de datos de referencia del teléfono, con versión y hora de bajada.
///
/// Viven en la tabla de documentos, en la colección reservada <see cref="Coleccion"/>: así no cambia el esquema del
/// cascarón (C-1, folio 023: un cambio de esquema sale por tienda). El contenido no puede escribir ahí: el
/// despachador rechaza documents.put y documents.delete sobre colecciones que empiezan con «_».
/// </summary>
public sealed class AlmacenDeReferencias(IDb db, TimeProvider reloj)
{
    /// <summary>La colección reservada del cascarón.</summary>
    public const string Coleccion = "_referencias";

    /// <summary>Cambió un conjunto (se bajó o se actualizó). La guardia reevalúa las acciones.</summary>
    public event Action<EstadoDeConjunto>? Cambio;

    public async Task<ConjuntoDeReferencia?> ObtenerAsync(string conjunto, CancellationToken ct = default)
    {
        var fila = await db.ObtenerDocumentoAsync(Coleccion, conjunto, ct);
        return fila is null ? null : JsonDelContrato.Leer<ConjuntoDeReferencia>(fila.Json);
    }

    /// <summary>Versión y hora de bajada de todos los conjuntos: lo que la guardia le pasa al evaluador.</summary>
    public async Task<IReadOnlyDictionary<string, EstadoDeConjunto>> EstadosAsync(CancellationToken ct = default)
    {
        var filas = await db.ListarDocumentosAsync(Coleccion, ct);
        return filas
            .Select(f => JsonDelContrato.Leer<ConjuntoDeReferencia>(f.Json).Estado)
            .ToDictionary(e => e.Id, StringComparer.Ordinal);
    }

    /// <summary>Guarda lo que devolvió el servidor, con la hora de ahora como hora de bajada.</summary>
    public async Task<ConjuntoDeReferencia> GuardarAsync(string conjunto, ConjuntoDelServidor delServidor, CancellationToken ct = default)
    {
        var guardado = new ConjuntoDeReferencia(conjunto, delServidor.Version, reloj.GetUtcNow(), delServidor.Datos);
        await db.GuardarDocumentoAsync(Coleccion, conjunto, 1, JsonDelContrato.Escribir(guardado), null, ct);
        Bitacora.Log($"referencias: «{conjunto}» v{guardado.Version} bajado");
        Cambio?.Invoke(guardado.Estado);
        return guardado;
    }

    /// <summary>Las colecciones que empiezan con «_» son del cascarón: el contenido no las escribe.</summary>
    public static bool EsReservada(string coleccion) => coleccion.StartsWith('_');
}
