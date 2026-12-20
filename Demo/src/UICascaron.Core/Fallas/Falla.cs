using System.Text;
using System.Text.Json;
using UICascaron.Core.Contracts;

namespace UICascaron.Core.Fallas;

/// <summary>De dónde viene una falla.</summary>
public enum OrigenDeFalla
{
    /// <summary>El código nativo del cascarón (C# de MAUI).</summary>
    Cascaron,

    /// <summary>El contenido, por <c>diagnostics.reportFault</c>.</summary>
    Contenido,

    /// <summary>El sistema operativo: un cierre anterior que informó al arrancar.</summary>
    Sistema
}

/// <summary>
/// Una falla anotada: una línea del registro (JSONL) y, si se reporta, una entrada de la cola de reportes.
/// </summary>
/// <param name="Id">Único; lo usa la cola para seguir su estado.</param>
/// <param name="Fecha">Cuándo se anotó (o, para un cierre anterior, cuándo murió el proceso).</param>
/// <param name="Origen">Cascarón, contenido o sistema.</param>
/// <param name="Tipo">Qué clase de falla: «sinManejo», «tareaNoObservada», «error», «contenido», «cierreAnterior»…</param>
/// <param name="Mensaje">Una línea, recortada a <see cref="Falla.TopeDeMensaje"/> caracteres.</param>
/// <param name="Detalle">La pila o el detalle, recortado a <see cref="Falla.TopeDeDetalle"/> caracteres.</param>
/// <param name="Pantalla">La ruta o pantalla del contenido donde ocurrió, si se sabe.</param>
public sealed record Falla(string Id, DateTimeOffset Fecha, OrigenDeFalla Origen, string Tipo, string Mensaje,
    string? Detalle = null, string? Pantalla = null)
{
    public const int TopeDeMensaje = 500;
    public const int TopeDeDetalle = 4000;
    public const int TopeDePantalla = 200;

    /// <summary>Una falla nueva con id propio y los textos ya recortados.</summary>
    public static Falla Nueva(DateTimeOffset fecha, OrigenDeFalla origen, string tipo, string mensaje,
        string? detalle = null, string? pantalla = null) =>
        new(Guid.NewGuid().ToString("N"), fecha, origen, Recortar(tipo, 60)!, Recortar(mensaje, TopeDeMensaje)!,
            Recortar(detalle, TopeDeDetalle), Recortar(pantalla, TopeDePantalla));

    /// <summary>Recorta un texto a <paramref name="tope"/> caracteres, marcando el corte con «…».</summary>
    public static string? Recortar(string? texto, int tope) =>
        texto is null || texto.Length <= tope ? texto : texto[..(tope - 1)] + "…";
}

/// <summary>Las opciones JSON del registro y de la cola: las del contrato, pero en una sola línea.</summary>
internal static class JsonDeFallas
{
    public static JsonSerializerOptions EnUnaLinea { get; } = Crear();

    private static JsonSerializerOptions Crear()
    {
        var opciones = new JsonSerializerOptions(JsonDelContrato.Opciones) { WriteIndented = false };
        opciones.MakeReadOnly();
        return opciones;
    }

    public static readonly UTF8Encoding Utf8SinBom = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>Escribe el archivo entero de una vez: primero uno temporal y después lo reemplaza.</summary>
    public static void EscribirEntero(string ruta, string texto)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(ruta)!);
        var temporal = ruta + ".tmp";
        File.WriteAllText(temporal, texto, Utf8SinBom);
        File.Move(temporal, ruta, overwrite: true);
    }
}
