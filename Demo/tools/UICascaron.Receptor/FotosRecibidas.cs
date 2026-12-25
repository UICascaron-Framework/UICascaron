using UICascaron.Core.Contracts.Encuestas;
using UICascaron.Core.Fotos;
using UICascaron.Core.Update;

namespace UICascaron.Receptor;

/// <summary>Un adjunto que llegó para una respuesta: su id, tamaño, huella y cuándo; con el manifiesto, también su tipo.</summary>
/// <param name="Tipo">ADR-0004, K2-8 — El MIME con que llegó; null en las fotos guardadas antes del manifiesto (image/jpeg).</param>
public sealed record FotoRecibida(string Id, long Bytes, string Sha256, DateTimeOffset RecibidaEn, string? Tipo = null);

/// <summary>
/// camera.capture — Las fotos de las respuestas, junto a ellas: el archivo en {datos}/fotos/{clave}/{id}.jpg y la lista en
/// la respuesta (RespuestaRecibida.FotosRecibidas, en respuestas.json). Sin HTTP, para probarlo en Gate.Tests; la capa
/// HTTP (RecepcionDeFotos.cs) sólo lee el cuerpo y traduce el resultado.
///
/// Reglas de <c>PUT /respuestas/{clave}/fotos/{id}</c>:
///   — la respuesta tiene que haber llegado antes (404 si no) y nombrar esa foto en «fotos» (422 si no);
///   — con autenticación, sólo el dueño de la respuesta (403, como POST /respuestas);
///   — image/jpeg (415), hasta <see cref="LimiteDeBytes"/> (413), un JPEG de verdad y sin ubicación (422): el cascarón
///     la limpia antes de mandarla, y el receptor didáctico lo comprueba;
///   — idempotente por {clave, id}: la misma foto otra vez es 200 y no se duplica; otra foto con el mismo id, 409.
///
/// ADR-0004, K2-8 — Con la pieza del paquete completo encendida (ReglaDelPaqueteCompleto.cs) y un manifiesto en la
/// respuesta, la misma ruta recibe adjuntos de todo tipo (también en PUT /respuestas/{clave}/adjuntos/{id}): el tipo, los
/// bytes y la huella tienen que coincidir con el manifiesto (422 si no, y el adjunto sigue en «faltan»); la comprobación
/// de JPEG de arriba sigue para las fotos. Cada pedido del dueño deja el último contacto (respuesta 13 del PO) y la
/// contestación trae «paquete» = {estado, faltan}. Apagada, es lo de antes: sólo fotos de «fotos», sin «paquete».
/// </summary>
internal sealed class FotosRecibidas(AlmacenDeRespuestas almacen, string carpetaDeDatos, IReloj reloj, ReglaDelPaqueteCompleto? regla = null)
{
    public const long LimiteDeBytes = 10 * 1024 * 1024;

    private readonly ReglaDelPaqueteCompleto _regla = regla ?? ReglaDelPaqueteCompleto.PorDefecto;

    public string Carpeta { get; } = Path.Combine(carpetaDeDatos, "fotos");

    /// <summary>La forma de antes (status y detalle), para quien no mira el paquete.</summary>
    public (int Status, string Detalle) Recibir(string clave, string id, string? dueno, string? tipo, byte[] cuerpo)
    {
        var r = RecibirAdjunto(clave, id, dueno, tipo, cuerpo);
        return (r.Status, r.Detalle);
    }

    /// <summary>Recibe un adjunto y devuelve, con la pieza encendida, el estado del paquete (K2-8).</summary>
    public RecepcionDeAdjunto RecibirAdjunto(string clave, string id, string? dueno, string? tipo, byte[] cuerpo)
    {
        if (string.IsNullOrWhiteSpace(clave)) return new(400, "falta la clave de la respuesta", null);
        if (!IdDeFoto.EsValido(id)) return new(400, "el id de la foto no tiene la forma del cascarón (32 hex en minúscula)", null);
        if (cuerpo.Length > LimiteDeBytes) return new(413, $"el adjunto pasa de {LimiteDeBytes / (1024 * 1024)} MB", null);
        return Recibir(clave, id, dueno, tipo, cuerpo.LongLength, ReglaDelPaqueteCompleto.Huella(cuerpo), () => cuerpo, destino =>
        {
            File.WriteAllBytes(destino + ".tmp", cuerpo);
            File.Move(destino + ".tmp", destino, overwrite: true);
        });
    }

    /// <summary>
    /// ADR-0004, K2-12 — La última parte de la subida por partes: el archivo ya armado en disco (puede ser un video de
    /// cientos de MB). La misma regla que el PUT entero (dueño, que la respuesta lo nombre, idempotencia por huella, JPEG
    /// cuando corresponde y paquete completo), pero sin juntarlo en memoria: <paramref name="huella"/> es la que se midió
    /// leyendo el archivo como flujo y, si se acepta, el archivo se MUEVE al lugar del adjunto (no se copia). El tope de
    /// bytes es el de la subida por partes (SubidasPorPartes.MaximoDelAdjunto), no <see cref="LimiteDeBytes"/>; sólo una
    /// foto (JPEG) se lee entera para la comprobación de estructura, y por eso una foto sigue con ese tope.
    /// </summary>
    public RecepcionDeAdjunto RecibirAdjunto(string clave, string id, string? dueno, string? tipo, FileInfo archivo, string huella)
    {
        if (string.IsNullOrWhiteSpace(clave)) return new(400, "falta la clave de la respuesta", null);
        if (!IdDeFoto.EsValido(id)) return new(400, "el id de la foto no tiene la forma del cascarón (32 hex en minúscula)", null);
        var largo = archivo.Length;
        return Recibir(clave, id, dueno, tipo, largo, huella,
            () => largo > LimiteDeBytes ? null : File.ReadAllBytes(archivo.FullName),
            destino => File.Move(archivo.FullName, destino, overwrite: true));
    }

    /// <summary>
    /// El paso común a las dos formas. <paramref name="leerFoto"/> da los bytes sólo si hacen falta (la comprobación de
    /// JPEG; null = la foto pasa de <see cref="LimiteDeBytes"/>) y <paramref name="guardar"/> deja el adjunto en su ruta.
    /// </summary>
    private RecepcionDeAdjunto Recibir(string clave, string id, string? dueno, string? tipo, long largo, string huella,
        Func<byte[]?> leerFoto, Action<string> guardar)
    {
        return almacen.Con<RecepcionDeAdjunto>(respuestas =>
        {
            if (!respuestas.TryGetValue(clave, out var respuesta)) return (new(404, "no hay una respuesta con esa clave: primero va la respuesta", null), false);
            if (!string.Equals(respuesta.Dueno, dueno, StringComparison.Ordinal)) return (new(403, "la respuesta con esa clave es de otra identidad", null), false);

            // Respuesta 13 del PO — Todo pedido del dueño cuenta como contacto del teléfono, aunque se rechace.
            var contacto = _regla.Encendida ? respuesta with { UltimoContacto = reloj.Ahora } : respuesta;
            (RecepcionDeAdjunto, bool) Rechazo(int status, string detalle)
            {
                if (_regla.Encendida) respuestas[clave] = contacto;
                return (new(status, detalle, _regla.Contestar(contacto)), _regla.Encendida);
            }

            if (!NombraAdjunto(respuesta.Envio, id)) return Rechazo(422, "la respuesta no nombra esa foto");
            var declarado = _regla.Encendida ? ReglaDelPaqueteCompleto.Declarado(respuesta.Envio, id) : null;
            if (ReglaDelPaqueteCompleto.EsJpeg(declarado))
            {
                if (tipo is null || !tipo.StartsWith("image/jpeg", StringComparison.OrdinalIgnoreCase)) return Rechazo(415, "la foto va como image/jpeg");
                if (leerFoto() is not { } cuerpo) return Rechazo(413, $"la foto pasa de {LimiteDeBytes / (1024 * 1024)} MB");
                if (!Jpeg.EsJpeg(cuerpo) || Jpeg.LeerDimensiones(cuerpo) is null) return Rechazo(422, "el cuerpo no es un JPEG legible");
                // Un solo JPEG entero y nada después: detrás de un byte basura o del fin de imagen puede esconderse otro Exif.
                if (!Jpeg.EstaCompleto(cuerpo)) return Rechazo(422, "el JPEG tiene bytes fuera de lugar o algo después del fin de imagen");
                if (Jpeg.TieneUbicacion(cuerpo)) return Rechazo(422, "la foto trae la ubicación en sus metadatos: el cascarón la tiene que limpiar");
            }
            // K2-8 — Tipo, bytes y huella contra el manifiesto, para todo tipo (un audio cortado ya no pasa).
            if (_regla.Verificar(declarado, tipo, largo, huella) is { } motivo) return Rechazo(422, motivo);

            if (respuesta.FotosRecibidas?.FirstOrDefault(f => f.Id == id) is { } ya)
                return ya.Sha256 == huella ? Rechazo(200, "repetida, no se duplicó") : Rechazo(409, "ya se recibió otra foto con ese id");

            var destino = Ruta(clave, id, declarado?.Tipo);
            Directory.CreateDirectory(Path.GetDirectoryName(destino)!);
            guardar(destino);
            // K2-8 — Si era el último que faltaba, el paquete queda Completo acá, dentro del candado (una sola instancia).
            var nueva = contacto with
            {
                FotosRecibidas = [.. respuesta.FotosRecibidas ?? [], new FotoRecibida(id, largo, huella, reloj.Ahora, declarado?.Tipo)]
            };
            respuestas[clave] = nueva;
            return (new(201, "recibida", _regla.Contestar(nueva)), true);
        });
    }

    /// <summary>
    /// Lo que se puede decidir sin el cuerpo: id, que la respuesta exista y sea del dueño, y que nombre el adjunto. La capa
    /// HTTP lo mira ANTES de leer el cuerpo, para no juntar en memoria un adjunto que igual se rechaza. null = seguir.
    /// </summary>
    public (int Status, string Detalle)? Revisar(string clave, string id, string? dueno)
    {
        if (!IdDeFoto.EsValido(id)) return (400, "el id de la foto no tiene la forma del cascarón (32 hex en minúscula)");
        var respuesta = almacen.Todas().FirstOrDefault(r => r.Clave == clave);
        if (respuesta is null) return (404, "no hay una respuesta con esa clave: primero va la respuesta");
        if (!string.Equals(respuesta.Dueno, dueno, StringComparison.Ordinal)) return (403, "la respuesta con esa clave es de otra identidad");
        // Un adjunto que la respuesta no nombra se rechaza sin leer el cuerpo (y sin contarlo como contacto).
        if (!NombraAdjunto(respuesta.Envio, id)) return (422, "la respuesta no nombra esa foto");
        return null;
    }

    /// <summary>El archivo de un adjunto recibido y su tipo, si es de <paramref name="dueno"/> (o si el receptor corre sin cuentas).</summary>
    public (string Ruta, string Tipo)? Buscar(string clave, string id, string? dueno, bool conAutenticacion)
    {
        if (!IdDeFoto.EsValido(id)) return null;
        var respuesta = almacen.Todas().FirstOrDefault(r => r.Clave == clave);
        if (respuesta?.FotosRecibidas?.FirstOrDefault(f => f.Id == id) is not { } recibido) return null;
        if (conAutenticacion && respuesta.Dueno != dueno) return null;
        var ruta = Ruta(clave, id, recibido.Tipo);
        return File.Exists(ruta) ? (ruta, recibido.Tipo ?? "image/jpeg") : null;
    }

    /// <summary>Apagada la pieza, sólo cuentan los ids de «fotos», como antes; encendida, también los del manifiesto.</summary>
    private bool NombraAdjunto(EnvioDeRespuesta envio, string id) =>
        _regla.Encendida ? ReglaDelPaqueteCompleto.Nombra(envio, id) : envio.Fotos?.Contains(id, StringComparer.Ordinal) == true;

    /// <summary>
    /// La carpeta de la clave con el mismo nombre seguro que usa el cascarón (la clave, o su SHA-256). Una foto es
    /// {id}.jpg, como antes; un adjunto de otro tipo, {id}.adjunto (su tipo queda en FotoRecibida.Tipo).
    /// </summary>
    public string Ruta(string clave, string id, string? tipo = null) =>
        Path.Combine(Carpeta, AlmacenDeFotos.NombreSeguro(clave), id + (tipo is null || tipo.StartsWith("image/jpeg", StringComparison.OrdinalIgnoreCase) ? ".jpg" : ".adjunto"));
}

/// <summary>Lo que contesta un PUT de un adjunto: status, detalle y, con la pieza encendida, el paquete (K2-8).</summary>
internal sealed record RecepcionDeAdjunto(int Status, string Detalle, RespuestaDelPaquete? Paquete);
