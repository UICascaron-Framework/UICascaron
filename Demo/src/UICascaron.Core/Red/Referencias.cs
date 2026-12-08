using System.Text.Json;

namespace UICascaron.Core.Red;

/// <summary>
/// T1-6, faltante 2 de §6.6 — Un conjunto de datos de referencia bajado del servidor (el plan del día, las zonas de
/// interés): su versión, cuándo se bajó y los datos tal cual. Es la forma de «ConjuntoDeReferencia» en el puente
/// (referencias.actualizar, referencias.get).
/// </summary>
/// <param name="Id">Id del conjunto («plan»).</param>
/// <param name="Version">La que dice el servidor. Sube cuando el conjunto cambia.</param>
/// <param name="BajadoEl">Cuándo lo bajó ESTE teléfono: de acá sale la vigencia.</param>
/// <param name="Datos">El JSON del servidor, sin interpretar: lo lee el contenido.</param>
public sealed record ConjuntoDeReferencia(string Id, int Version, DateTimeOffset BajadoEl, JsonElement Datos)
{
    public EstadoDeConjunto Estado => new(Id, Version, BajadoEl);
}

/// <summary>Lo que devuelve el servidor al pedir un conjunto: <c>GET {receptor}/referencias/{id}</c> → <c>{ version, datos }</c>.</summary>
public sealed record ConjuntoDelServidor(int Version, JsonElement Datos);

/// <summary>
/// T1-6, faltante 3 de §6.6 — Lo que se envía por una acción de la app (<c>POST {receptor}/acciones/{accion}</c>). Generaliza
/// <c>versionDefinicion</c>: además de la versión de contenido, lleva las versiones de los datos de referencia que la
/// acción declara, para que el servidor decida con ellas si la acepta, la acepta con observación o la rechaza.
/// </summary>
/// <param name="ClaveIdempotencia">De cada ejecución: el receptor deduplica por ella (P13.6).</param>
/// <param name="IdDelDocumento">El documento local que la acción crea o cambia (dos acciones sobre la misma acta llevan
/// el mismo id y claves distintas).</param>
/// <param name="VersionesDeReferencia">Conjunto → versión con que se tomó. Vacío si la acción no declara datos.</param>
public sealed record EnvioDeAccion(
    string Accion,
    string Coleccion,
    string IdDelDocumento,
    string ClaveIdempotencia,
    string VersionContenido,
    IReadOnlyDictionary<string, int> VersionesDeReferencia,
    JsonElement Datos);

/// <summary>Lo que devuelve <c>acciones.ejecutar</c>.</summary>
/// <param name="Encolada">Encolable: quedó en el outbox (sale cuando haya red y sesión).</param>
/// <param name="Aceptada">SoloEnLinea o SoloWiFi: el servidor la aceptó y el documento quedó guardado.</param>
/// <param name="Motivo">Si el servidor la rechazó, por qué (el texto de su respuesta, recortado).</param>
public sealed record ResultadoDeAccion(
    string Accion,
    string ClaveIdempotencia,
    bool Encolada,
    bool Aceptada,
    IReadOnlyDictionary<string, int> VersionesDeReferencia,
    string? Motivo = null);
