namespace UICascaron.Core.Contracts.Encuestas;

/// <summary>
/// ADR-0004, K2-8 — Un adjunto del manifiesto de una respuesta: lo que el teléfono declara al guardar la fila, para que
/// el receptor deduzca solo cuándo tiene el paquete completo y verifique cada adjunto que llega.
/// </summary>
/// <param name="Id">El id del adjunto (32 hex en minúscula, como <c>FotoCapturada.Id</c>); el mismo de la ruta
/// <c>PUT respuestas/{clave}/fotos/{id}</c>.</param>
/// <param name="Tipo">El tipo como MIME: <c>image/jpeg</c> para una foto, <c>audio/…</c> para un audio, otro para lo demás.</param>
/// <param name="Bytes">El tamaño exacto del archivo, en bytes.</param>
/// <param name="Sha256">La huella SHA-256 del archivo, en hexadecimal y en minúsculas.</param>
public sealed record AdjuntoDelManifiesto(string Id, string Tipo, long Bytes, string Sha256);

/// <summary>
/// ADR-0004, K2-8 — En qué estado está el paquete de una respuesta en el receptor. Lo deduce el servidor, no el
/// teléfono. Sólo <see cref="Completo"/> y <see cref="CerradoSinAdjunto"/> cuentan en totales y exportes (respuesta 12 del PO).
/// </summary>
public enum EstadoDelPaquete
{
    /// <summary>Llegaron los datos y falta al menos un adjunto del manifiesto (o uno llegó mal y se rechazó).</summary>
    Incompleto,

    /// <summary>Llegaron los datos y todos los adjuntos, cada uno con los bytes y la huella que declaró el teléfono.</summary>
    Completo,

    /// <summary>Se tomó con una versión de la definición que ya se retiró: queda visible para revisarla.</summary>
    VersionRetirada,

    /// <summary>El receptor la rechazó (definición no publicada o valores inválidos): queda visible, nunca se borra.</summary>
    CartaMuerta,

    /// <summary>
    /// Respuesta 14 del PO — El administrador la cerró a mano sin un adjunto que no va a llegar, con motivo y firma.
    /// Cuenta, pero no es un <see cref="Completo"/>.
    /// </summary>
    CerradoSinAdjunto
}

/// <summary>
/// ADR-0004, K2-8 — Lo que el receptor contesta, con la pieza encendida, a la respuesta y a cada adjunto, en el campo
/// <c>paquete</c> del cuerpo: <c>{"paquete": {"estado": "incompleto", "faltan": ["…"]}}</c>. El teléfono guarda los
/// archivos hasta el <see cref="EstadoDelPaquete.Completo"/> y vuelve a subir sólo los de <see cref="Faltan"/>. Si el
/// campo no llega (receptor viejo o pieza apagada), el teléfono hace lo de siempre.
/// </summary>
/// <param name="Estado">El estado del paquete (en JSON, camelCase: <c>incompleto</c>, <c>completo</c>, …).</param>
/// <param name="Faltan">Los ids de los adjuntos que todavía no llegaron bien; vacío si no falta ninguno.</param>
public sealed record RespuestaDelPaquete(EstadoDelPaquete Estado, IReadOnlyList<string> Faltan);
