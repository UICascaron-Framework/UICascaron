using System.Text.Json;
using System.Text.Json.Serialization;
using UICascaron.Core.Contracts.Puente;

namespace UICascaron.Core.Fotos;

/// <summary>
/// camera.capture 1.0.0 — Lo que cruza el puente por cada foto. La foto completa NO cruza: queda en el almacenamiento
/// propio del cascarón (<see cref="AlmacenDeFotos"/>) y el contenido la nombra por <see cref="Id"/>.
/// </summary>
/// <param name="Id">32 caracteres hexadecimales en minúscula (<see cref="IdDeFoto"/>). El contenido lo manda en «fotos».</param>
/// <param name="Tipo">Siempre «image/jpeg».</param>
/// <param name="Ancho">Píxeles de la foto guardada, ya reescalada a «maxLado».</param>
/// <param name="Alto">Píxeles de la foto guardada.</param>
/// <param name="Bytes">Tamaño del archivo guardado.</param>
/// <param name="Miniatura">Data URL JPEG para mostrar en la pantalla (<see cref="ReglaDeMiniatura"/>).</param>
public sealed record FotoCapturada(string Id, string Tipo, int Ancho, int Alto, long Bytes, string Miniatura)
{
    public const string TipoJpeg = "image/jpeg";
}

/// <summary>
/// La respuesta de camera.capture. Si la persona cancela, «foto» va en null (y se escribe: el contrato dice
/// <c>{foto: null}</c>, y las opciones del contrato omiten los null).
/// </summary>
public sealed record RespuestaDeCaptura(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] FotoCapturada? Foto);

/// <summary>Parámetros de camera.capture: <c>{maxLado?: int = 1600, calidad?: int = 80}</c>.</summary>
public sealed record ParametrosDeCaptura(int MaxLado, int Calidad)
{
    public const int MaxLadoPorDefecto = 1600;
    public const int CalidadPorDefecto = 80;
    public const int MaxLadoMinimo = 256;
    public const int MaxLadoMaximo = 4096;
    public const int CalidadMinima = 30;
    public const int CalidadMaxima = 95;

    public static ParametrosDeCaptura PorDefecto { get; } = new(MaxLadoPorDefecto, CalidadPorDefecto);

    /// <summary>
    /// Lee los parámetros del sobre. Falta o null → el valor por defecto. Un valor que no es entero, o fuera de rango,
    /// es un error del contenido: ArgumentException, que el despachador devuelve como ParametrosInvalidos (-32602).
    /// </summary>
    public static ParametrosDeCaptura Leer(JsonElement parametros) => new(
        Entero(parametros, "maxLado", MaxLadoPorDefecto, MaxLadoMinimo, MaxLadoMaximo),
        Entero(parametros, "calidad", CalidadPorDefecto, CalidadMinima, CalidadMaxima));

    private static int Entero(JsonElement p, string nombre, int porDefecto, int minimo, int maximo)
    {
        if (p.ValueKind != JsonValueKind.Object || !p.TryGetProperty(nombre, out var valor) || valor.ValueKind == JsonValueKind.Null)
            return porDefecto;
        if (valor.ValueKind != JsonValueKind.Number || !valor.TryGetInt32(out var n))
            throw new ArgumentException($"«{nombre}» tiene que ser un entero.");
        if (n < minimo || n > maximo)
            throw new ArgumentException($"«{nombre}» va de {minimo} a {maximo}; llegó {n}.");
        return n;
    }
}

/// <summary>El id de una foto: lo genera el cascarón y es también el nombre del archivo, así que se valida siempre.</summary>
public static class IdDeFoto
{
    public static string Nuevo() => Guid.NewGuid().ToString("N");

    /// <summary>32 caracteres de 0-9 y a-f. Nada de barras ni puntos: el id nunca sale de su carpeta.</summary>
    public static bool EsValido(string? id) =>
        id is { Length: 32 } && id.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    public static string Validar(string? id) =>
        EsValido(id) ? id! : throw new ArgumentException($"«{id}» no es un id de foto (32 caracteres hexadecimales en minúscula).");
}

/// <summary>
/// La miniatura que cruza el puente: un data URL JPEG de <see cref="LadoMaximo"/> px de lado como mucho y
/// <see cref="LargoMaximo"/> caracteres como mucho (el data URL entero, no sólo el JPEG: es lo que viaja).
/// </summary>
public static class ReglaDeMiniatura
{
    public const int LadoMaximo = 256;
    public const int LargoMaximo = 32 * 1024;
    public const string Prefijo = "data:image/jpeg;base64,";

    /// <summary>Calidades que se prueban en orden hasta que el data URL entra en <see cref="LargoMaximo"/>.</summary>
    public static IReadOnlyList<int> Calidades { get; } = [70, 55, 40, 25];

    public static string DataUrl(byte[] jpeg) => Prefijo + Convert.ToBase64String(jpeg);

    public static bool Cabe(string dataUrl) => dataUrl.Length <= LargoMaximo;
}

/// <summary>Cuentas de tamaño que comparten la foto y su miniatura.</summary>
public static class Escala
{
    /// <summary>El tamaño que entra en un cuadrado de <paramref name="lado"/>, sin deformar y sin agrandar.</summary>
    public static (int Ancho, int Alto) Encajar(int ancho, int alto, int lado)
    {
        if (ancho <= 0 || alto <= 0) throw new ArgumentOutOfRangeException(nameof(ancho), "La imagen no tiene tamaño.");
        var mayor = Math.Max(ancho, alto);
        if (mayor <= lado) return (ancho, alto);
        var factor = (double)lado / mayor;
        return (Math.Max(1, (int)Math.Round(ancho * factor)), Math.Max(1, (int)Math.Round(alto * factor)));
    }
}

/// <summary>
/// Una capacidad que no pudo terminar por algo del teléfono o de la persona: permiso negado (-32003) o un teléfono sin
/// cámara (-32002). El despachador la devuelve como error del sobre con <see cref="Codigo"/>; el mensaje es para la persona.
/// </summary>
public sealed class ExcepcionDeCapacidad(int codigo, string mensaje, Exception? causa = null) : Exception(mensaje, causa)
{
    public int Codigo { get; } = codigo;
}

public enum ResultadoDelPermiso
{
    Concedido,

    /// <summary>Negado esta vez: se puede volver a pedir.</summary>
    Negado,

    /// <summary>Negado para siempre («no volver a preguntar», o iOS después del primer «no»): sólo se activa en Ajustes.</summary>
    NegadoParaSiempre
}

/// <summary>
/// P12 — El permiso de la cámara se pide en el uso, nunca al instalar, con su motivo. Esto es la decisión, como función
/// pura; el diálogo del sistema lo abre Shell/Catalogo/CamaraDelCascaron.cs.
/// </summary>
public static class PermisoDeCamara
{
    public const string TituloDelMotivo = "Permiso para la cámara";

    public const string Motivo =
        "La app usa la cámara sólo para sacar la foto que adjuntás a la respuesta. La foto queda en la app hasta que se envía y después se borra del teléfono.";

    public const string MensajeNegado = "Sin permiso para usar la cámara, no se puede sacar la foto. Podés volver a intentarlo.";

    public const string MensajeNegadoParaSiempre =
        "La app no tiene permiso para usar la cámara. Para sacar la foto, activalo en Ajustes > Apps > esta app > Permisos > Cámara.";

    public const string MensajeAlmacenamientoNegado =
        "Sin permiso para guardar archivos, este teléfono no deja sacar la foto. Podés volver a intentarlo.";

    public const string MensajeAlmacenamientoNegadoParaSiempre =
        "La app no tiene permiso para guardar archivos, y este teléfono lo pide para sacar fotos. Activalo en Ajustes > Apps > esta app > Permisos > Archivos.";

    public const string MensajeSinCamara = "Este teléfono no tiene una cámara que la app pueda usar.";

    /// <summary>
    /// Después de pedirlo: concedido, o negado. En Android, si después del «no» el sistema ya no deja mostrar el motivo
    /// (shouldShowRequestPermissionRationale en false), el diálogo no va a volver a aparecer: es para siempre. En iOS
    /// el motivo nunca se puede volver a mostrar, y un «no» también es para siempre.
    /// </summary>
    public static ResultadoDelPermiso TrasPedirlo(bool concedido, bool sePuedeVolverAPedir) =>
        concedido ? ResultadoDelPermiso.Concedido
        : sePuedeVolverAPedir ? ResultadoDelPermiso.Negado
        : ResultadoDelPermiso.NegadoParaSiempre;

    /// <summary>
    /// El error del sobre para un permiso que no se concedió (-32003 PermisoDenegado). <paramref name="almacenamiento"/>:
    /// el negado fue el de almacenamiento que MediaPicker exige hasta Android 12, no el de la cámara.
    /// </summary>
    public static ExcepcionDeCapacidad Error(ResultadoDelPermiso resultado, bool almacenamiento = false) => resultado switch
    {
        ResultadoDelPermiso.Negado => new(CodigosDeError.PermisoDenegado, almacenamiento ? MensajeAlmacenamientoNegado : MensajeNegado),
        ResultadoDelPermiso.NegadoParaSiempre => new(CodigosDeError.PermisoDenegado,
            almacenamiento ? MensajeAlmacenamientoNegadoParaSiempre : MensajeNegadoParaSiempre),
        _ => throw new ArgumentOutOfRangeException(nameof(resultado), "Un permiso concedido no es un error.")
    };

    public static ExcepcionDeCapacidad SinCamara() => new(CodigosDeError.CapacidadNoDisponible, MensajeSinCamara);
}
