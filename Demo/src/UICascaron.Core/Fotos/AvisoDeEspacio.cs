namespace UICascaron.Core.Fotos;

/// <summary>K2-1, respuesta 7 del PO — Cuánto espacio libre tiene el teléfono, en bytes; null si no se pudo medir.</summary>
public interface IMedidorDeEspacio
{
    long? LibreBytes();
}

/// <summary>El medidor de verdad: el espacio libre de la unidad donde el cascarón guarda sus datos.</summary>
public sealed class MedidorDelDisco(string ruta) : IMedidorDeEspacio
{
    public long? LibreBytes()
    {
        try { return new DriveInfo(Path.GetFullPath(ruta)).AvailableFreeSpace; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }
}

/// <summary>
/// K2-1, respuesta 7 del PO — Con poco espacio, la persona ve un aviso fijo. Sólo avisa: nunca se borra lo pendiente.
/// Frenar las capturas periódicas con el teléfono lleno queda para otra fase.
/// </summary>
public static class AvisoDeEspacio
{
    public const string Texto = "Queda poco espacio en el teléfono: enviá lo pendiente";

    /// <summary>El texto del aviso si quedan menos de <paramref name="umbralMb"/> MB libres; null si no, o si no se pudo medir.</summary>
    public static string? Evaluar(IMedidorDeEspacio medidor, int umbralMb) =>
        medidor.LibreBytes() is { } libre && libre < umbralMb * 1024L * 1024L ? Texto : null;

    /// <summary>Para Diagnóstico: bytes en MB con un decimal.</summary>
    public static string EnMb(long bytes) =>
        (bytes / (1024d * 1024d)).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " MB";
}
