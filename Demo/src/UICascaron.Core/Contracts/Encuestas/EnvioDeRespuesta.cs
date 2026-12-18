using System.Text.Json;

namespace UICascaron.Core.Contracts.Encuestas;

/// <summary>
/// Lo que el outbox envía al receptor por cada respuesta (P5, P13).
///
/// — <see cref="ClaveIdempotencia"/>: única por respuesta; el receptor deduplica por ella, así reenviar no duplica.
/// — <see cref="EncuestaId"/> + <see cref="VersionDefinicion"/>: la definición con la que se tomó (P13.2). El
///   receptor acepta versiones publicadas y no retiradas, no sólo la vigente (P13.4).
/// — <see cref="VersionContenido"/>: para atribuir un error a versiones exactas (folio 023, ítem 4). Retirar una
///   versión de contenido NO rechaza las respuestas tomadas con ella (P13.10).
/// — <see cref="Fotos"/>: camera.capture 1.0.0. Los ids de las fotos que la persona adjuntó (FotoCapturada.Id). Las
///   fotos no viajan en este cuerpo: el cascarón las manda aparte, cada una a PUT respuestas/{clave}/fotos/{id}, y la
///   fila cuenta como enviada cuando llegaron la respuesta y todas sus fotos (Core/Outbox/EnvioConFotos.cs). Sin
///   fotos, el campo no se escribe y el cuerpo queda igual que antes.
/// La concurrencia (versión + 412 con If-Match, D-04) va en los encabezados HTTP, no en este cuerpo.
/// </summary>
public sealed record EnvioDeRespuesta(
    string ClaveIdempotencia,
    string EncuestaId,
    int VersionDefinicion,
    VersionSemantica VersionContenido,
    DateTimeOffset RegistradaEn,
    IReadOnlyDictionary<string, JsonElement> Valores,
    IReadOnlyList<string>? Fotos = null)
{
    public ReferenciaDeDefinicion Definicion => new(EncuestaId, VersionDefinicion);
}
