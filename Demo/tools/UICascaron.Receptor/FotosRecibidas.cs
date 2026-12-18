using System.Security.Cryptography;
using UICascaron.Core.Fotos;
using UICascaron.Core.Update;

namespace UICascaron.Receptor;

/// <summary>Una foto que llegó para una respuesta: su id, tamaño, huella y cuándo.</summary>
public sealed record FotoRecibida(string Id, long Bytes, string Sha256, DateTimeOffset RecibidaEn);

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
/// </summary>
internal sealed class FotosRecibidas(AlmacenDeRespuestas almacen, string carpetaDeDatos, IReloj reloj)
{
    public const long LimiteDeBytes = 10 * 1024 * 1024;

    public string Carpeta { get; } = Path.Combine(carpetaDeDatos, "fotos");

    public (int Status, string Detalle) Recibir(string clave, string id, string? dueno, string? tipo, byte[] cuerpo)
    {
        if (string.IsNullOrWhiteSpace(clave)) return (400, "falta la clave de la respuesta");
        if (!IdDeFoto.EsValido(id)) return (400, "el id de la foto no tiene la forma del cascarón (32 hex en minúscula)");
        if (tipo is null || !tipo.StartsWith("image/jpeg", StringComparison.OrdinalIgnoreCase)) return (415, "la foto va como image/jpeg");
        if (cuerpo.Length > LimiteDeBytes) return (413, $"la foto pasa de {LimiteDeBytes / (1024 * 1024)} MB");
        if (!Jpeg.EsJpeg(cuerpo) || Jpeg.LeerDimensiones(cuerpo) is null) return (422, "el cuerpo no es un JPEG legible");
        // Un solo JPEG entero y nada después: detrás de un byte basura o del fin de imagen puede esconderse otro Exif.
        if (!Jpeg.EstaCompleto(cuerpo)) return (422, "el JPEG tiene bytes fuera de lugar o algo después del fin de imagen");
        if (Jpeg.TieneUbicacion(cuerpo)) return (422, "la foto trae la ubicación en sus metadatos: el cascarón la tiene que limpiar");

        var huella = Convert.ToHexString(SHA256.HashData(cuerpo)).ToLowerInvariant();
        return almacen.Con<(int, string)>(respuestas =>
        {
            if (!respuestas.TryGetValue(clave, out var respuesta)) return ((404, "no hay una respuesta con esa clave: primero va la respuesta"), false);
            if (!string.Equals(respuesta.Dueno, dueno, StringComparison.Ordinal)) return ((403, "la respuesta con esa clave es de otra identidad"), false);
            if (respuesta.Envio.Fotos?.Contains(id, StringComparer.Ordinal) != true) return ((422, "la respuesta no nombra esa foto"), false);

            if (respuesta.FotosRecibidas?.FirstOrDefault(f => f.Id == id) is { } ya)
                return ya.Sha256 == huella ? ((200, "repetida, no se duplicó"), false) : ((409, "ya se recibió otra foto con ese id"), false);

            var destino = Ruta(clave, id);
            Directory.CreateDirectory(Path.GetDirectoryName(destino)!);
            File.WriteAllBytes(destino + ".tmp", cuerpo);
            File.Move(destino + ".tmp", destino, overwrite: true);
            respuestas[clave] = respuesta with
            {
                FotosRecibidas = [.. respuesta.FotosRecibidas ?? [], new FotoRecibida(id, cuerpo.Length, huella, reloj.Ahora)]
            };
            return ((201, "recibida"), true);
        });
    }

    /// <summary>
    /// Lo que se puede decidir sin el cuerpo: id, que la respuesta exista y sea del dueño, y que nombre la foto. La capa
    /// HTTP lo mira ANTES de leer el cuerpo, para no juntar en memoria una foto que igual se rechaza. null = seguir.
    /// </summary>
    public (int Status, string Detalle)? Revisar(string clave, string id, string? dueno)
    {
        if (!IdDeFoto.EsValido(id)) return (400, "el id de la foto no tiene la forma del cascarón (32 hex en minúscula)");
        var respuesta = almacen.Todas().FirstOrDefault(r => r.Clave == clave);
        if (respuesta is null) return (404, "no hay una respuesta con esa clave: primero va la respuesta");
        if (!string.Equals(respuesta.Dueno, dueno, StringComparison.Ordinal)) return (403, "la respuesta con esa clave es de otra identidad");
        if (respuesta.Envio.Fotos?.Contains(id, StringComparer.Ordinal) != true) return (422, "la respuesta no nombra esa foto");
        return null;
    }

    /// <summary>El archivo de una foto recibida, si es de <paramref name="dueno"/> (o si el receptor corre sin cuentas).</summary>
    public string? Buscar(string clave, string id, string? dueno, bool conAutenticacion)
    {
        if (!IdDeFoto.EsValido(id)) return null;
        var respuesta = almacen.Todas().FirstOrDefault(r => r.Clave == clave);
        if (respuesta?.FotosRecibidas?.Any(f => f.Id == id) != true) return null;
        if (conAutenticacion && respuesta.Dueno != dueno) return null;
        var ruta = Ruta(clave, id);
        return File.Exists(ruta) ? ruta : null;
    }

    /// <summary>La carpeta de la clave con el mismo nombre seguro que usa el cascarón (la clave, o su SHA-256).</summary>
    public string Ruta(string clave, string id) => Path.Combine(Carpeta, AlmacenDeFotos.NombreSeguro(clave), id + ".jpg");
}
