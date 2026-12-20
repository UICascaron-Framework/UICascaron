using System.Text.Json;
using System.Text.Json.Serialization;

namespace UICascaron.Core.Fotos;

/// <summary>Por dónde va una captura que salió hacia la app de cámara del sistema.</summary>
public enum EstadoDeCaptura
{
    /// <summary>La cámara se abrió con la ruta de destino ya guardada. Todavía no volvió.</summary>
    Pedida,

    /// <summary>El proceso murió con la cámara abierta y, al volver, el archivo estaba completo.</summary>
    Recuperada,

    /// <summary>El proceso murió con la cámara abierta y el archivo no llegó (no está, está vacío o cortado).</summary>
    Perdida,

    /// <summary>camera.pending ya la contestó: no se vuelve a entregar.</summary>
    Entregada
}

/// <summary>
/// camera.pending (puente 2.4) — La captura que puede quedar interrumpida. Antes de abrir la cámara, el cascarón guarda
/// esta marca en la configuración (clave <see cref="ClaveDeConfiguracion"/>) con el archivo de destino: si el sistema
/// cierra la app mientras la cámara está al frente, la cámara escribe igual en ese archivo, y el arranque siguiente
/// sabe dónde buscarlo. La ruta es del cascarón, no de la cámara: sólo el id viaja en la marca, y la carpeta la pone
/// el cascarón, así que una marca alterada no puede apuntar fuera de ella.
///
/// Estados: <see cref="EstadoDeCaptura.Pedida"/> → <see cref="EstadoDeCaptura.Recuperada"/> o
/// <see cref="EstadoDeCaptura.Perdida"/> → <see cref="EstadoDeCaptura.Entregada"/>.
/// </summary>
/// <param name="Id">Nombre del archivo de destino, sin extensión (<see cref="IdDeFoto"/>).</param>
/// <param name="Pedida">Cuándo se abrió la cámara.</param>
/// <param name="MaxLado">El maxLado de aquel camera.capture: la recuperada se prepara igual.</param>
/// <param name="Calidad">La calidad de aquel camera.capture.</param>
public sealed record CapturaPendiente(string Id, DateTimeOffset Pedida, int MaxLado, int Calidad)
{
    public const string ClaveDeConfiguracion = "camara.pendiente";

    private static readonly JsonSerializerOptions Opciones = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static CapturaPendiente Nueva(ParametrosDeCaptura parametros, DateTimeOffset ahora) =>
        new(IdDeFoto.Nuevo(), ahora, parametros.MaxLado, parametros.Calidad);

    [JsonIgnore] public ParametrosDeCaptura Parametros => new(MaxLado, Calidad);

    public string ComoJson() => JsonSerializer.Serialize(this, Opciones);

    /// <summary>La marca guardada, o null si no hay (vacía) o no se entiende (se trata como ausente: no hay qué buscar).</summary>
    public static CapturaPendiente? DesdeJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            var marca = JsonSerializer.Deserialize<CapturaPendiente>(json, Opciones);
            return marca is not null && IdDeFoto.EsValido(marca.Id) ? marca : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Qué pasó con la captura interrumpida, mirando el archivo de destino: recuperada si existe, no está vacío, es un JPEG
    /// con sus medidas legibles y tiene un fin de imagen (una cámara que ignora EXTRA_OUTPUT no lo escribe; una que se
    /// cortó lo deja sin el final). No se exige <see cref="Jpeg.EstaCompleto"/>: hay cámaras que agregan datos propios
    /// detrás del fin de imagen, y el cascarón la recodifica igual antes de guardarla (si no se puede decodificar, la
    /// da por perdida).
    /// </summary>
    /// <param name="bytes">El contenido del archivo de destino (vacío si no existe).</param>
    /// <param name="existe">Si el archivo de destino existe.</param>
    public static EstadoDeCaptura Desenlace(ReadOnlySpan<byte> bytes, bool existe) =>
        existe && bytes.Length > 0 && Jpeg.EsJpeg(bytes) && Jpeg.LeerDimensiones(bytes) is not null
            && bytes.IndexOf(FinDeImagen) >= 0
            ? EstadoDeCaptura.Recuperada
            : EstadoDeCaptura.Perdida;

    private static ReadOnlySpan<byte> FinDeImagen => [0xFF, 0xD9];

    /// <summary>La máquina de estados: sólo los pasos de arriba; cualquier otro es un error del cascarón.</summary>
    public static EstadoDeCaptura Siguiente(EstadoDeCaptura actual, EstadoDeCaptura destino) => (actual, destino) switch
    {
        (EstadoDeCaptura.Pedida, EstadoDeCaptura.Recuperada or EstadoDeCaptura.Perdida) => destino,
        (EstadoDeCaptura.Recuperada or EstadoDeCaptura.Perdida, EstadoDeCaptura.Entregada) => destino,
        _ => throw new InvalidOperationException($"La captura no pasa de {actual} a {destino}.")
    };
}

/// <summary>
/// La respuesta de camera.pending: <c>{foto}</c> si se recuperó, <c>{perdida: true}</c> si no llegó, y <c>{}</c> sin
/// captura interrumpida (las opciones del contrato omiten los null).
/// </summary>
public sealed record RespuestaDePendiente(FotoCapturada? Foto, bool? Perdida);

/// <summary>
/// El tope de fotos de un campo. Lo declara el contenido (CampoDeFotos.MaximoDeFotos) y no cambia el puente: el
/// cascarón no limita cuántas veces se llama a camera.capture.
/// </summary>
public static class TopeDeFotos
{
    /// <summary>Más de esto ya no es «un campo con fotos»: es una galería, y la miniatura de cada una viaja en el borrador.</summary>
    public const int MaximoPermitido = 20;

    public static int Validar(int maximo) =>
        maximo is >= 1 and <= MaximoPermitido
            ? maximo
            : throw new ArgumentOutOfRangeException(nameof(maximo), maximo, $"El tope de fotos va de 1 a {MaximoPermitido}.");

    public static bool PuedeAgregar(int cantidad, int maximo) => cantidad < Validar(maximo);

    /// <summary>Lo que se dice junto a «Agregar foto» deshabilitado.</summary>
    public static string Motivo(int maximo) =>
        maximo == 1 ? "Este campo lleva una sola foto: para cambiarla, quitala primero."
                    : $"Llegaste a {maximo} fotos, el máximo de este campo. Para sumar otra, quitá una.";

    /// <summary>
    /// Un borrador de una versión con un tope mayor: se conservan las primeras <paramref name="maximo"/> y se devuelven
    /// las que sobran, para descartarlas.
    /// </summary>
    public static IReadOnlyList<T> Recortar<T>(IList<T> fotos, int maximo)
    {
        Validar(maximo);
        var sobran = new List<T>();
        while (fotos.Count > maximo)
        {
            sobran.Insert(0, fotos[^1]);
            fotos.RemoveAt(fotos.Count - 1);
        }
        return sobran;
    }
}

/// <summary>
/// Las fotos que nombra un documento del contenido (el borrador de un formulario guarda la lista de sus fotos). El
/// cascarón las anota en la configuración (clave <see cref="ClaveDeConfiguracion"/>, documento → ids) en cada
/// documents.put y documents.delete, y la limpieza del arranque no borra una suelta nombrada: sin esto, el borrador
/// que sobrevive a la muerte del proceso volvería sin sus fotos.
/// </summary>
public static class FotosNombradas
{
    public const string ClaveDeConfiguracion = "fotos.nombradas";

    /// <summary>Los valores string del JSON que tienen forma de id de foto, sin repetir y en orden de aparición.</summary>
    public static IReadOnlyList<string> En(string json)
    {
        var ids = new List<string>();
        try
        {
            using var documento = JsonDocument.Parse(json);
            Recorrer(documento.RootElement, ids);
        }
        catch (JsonException)
        {
            return [];
        }
        return ids;
    }

    private static void Recorrer(JsonElement e, List<string> ids)
    {
        switch (e.ValueKind)
        {
            case JsonValueKind.String:
                if (e.GetString() is { } s && IdDeFoto.EsValido(s) && !ids.Contains(s)) ids.Add(s);
                break;
            case JsonValueKind.Array:
                foreach (var x in e.EnumerateArray()) Recorrer(x, ids);
                break;
            case JsonValueKind.Object:
                foreach (var x in e.EnumerateObject()) Recorrer(x.Value, ids);
                break;
        }
    }

    public static string Documento(string coleccion, string id) => coleccion + "/" + id;

    /// <summary>El mapa con las fotos de <paramref name="documento"/> reemplazadas; sin fotos, el documento sale del mapa.</summary>
    public static string Actualizar(string? mapa, string documento, IEnumerable<string> ids)
    {
        var actual = Leer(mapa);
        var lista = ids.Where(IdDeFoto.EsValido).Distinct().ToList();
        if (lista.Count == 0) actual.Remove(documento);
        else actual[documento] = lista;
        return JsonSerializer.Serialize(actual);
    }

    /// <summary>Todas las fotos nombradas por algún documento.</summary>
    public static IReadOnlySet<string> Todas(string? mapa) =>
        Leer(mapa).Values.SelectMany(x => x).Where(IdDeFoto.EsValido).ToHashSet(StringComparer.Ordinal);

    private static SortedDictionary<string, List<string>> Leer(string? mapa)
    {
        if (string.IsNullOrWhiteSpace(mapa)) return new(StringComparer.Ordinal);
        try
        {
            return JsonSerializer.Deserialize<SortedDictionary<string, List<string>>>(mapa) is { } d
                ? new(d, StringComparer.Ordinal)
                : new(StringComparer.Ordinal);
        }
        catch (JsonException)
        {
            return new(StringComparer.Ordinal);
        }
    }
}
