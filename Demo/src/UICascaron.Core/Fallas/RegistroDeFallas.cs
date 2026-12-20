using System.Text.Json;

namespace UICascaron.Core.Fallas;

/// <summary>
/// El registro de fallas: un archivo JSONL (una falla por línea) en los datos privados de la app, NO en la base,
/// porque una falla puede venir justamente de la base. Tiene un tope de tamaño: cuando la próxima línea lo pasaría,
/// el archivo actual pasa a ser el anterior (<see cref="ArchivoAnterior"/>, que se pisa) y se empieza uno nuevo.
/// Así ocupa como mucho dos veces el tope.
/// </summary>
public sealed class RegistroDeFallas
{
    public const string ArchivoActual = "fallas.jsonl";
    public const string ArchivoAnterior = "fallas.1.jsonl";

    /// <summary>256 KiB por archivo: unas 60 fallas con su pila completa, o miles sin pila.</summary>
    public const long TopePorDefecto = 256 * 1024;

    private readonly object _cerrojo = new();
    private readonly string _actual;
    private readonly string _anterior;

    public RegistroDeFallas(string carpeta, long topeDeBytes = TopePorDefecto)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(topeDeBytes, 1024);
        Carpeta = carpeta;
        TopeDeBytes = topeDeBytes;
        _actual = Path.Combine(carpeta, ArchivoActual);
        _anterior = Path.Combine(carpeta, ArchivoAnterior);
    }

    public string Carpeta { get; }

    public long TopeDeBytes { get; }

    /// <summary>Agrega la falla al final; si con ella el archivo pasaría el tope, primero rota.</summary>
    public void Anotar(Falla falla)
    {
        var linea = JsonSerializer.Serialize(falla, JsonDeFallas.EnUnaLinea) + "\n";
        var bytes = JsonDeFallas.Utf8SinBom.GetByteCount(linea);
        lock (_cerrojo)
        {
            Directory.CreateDirectory(Carpeta);
            var largo = File.Exists(_actual) ? new FileInfo(_actual).Length : 0;
            if (largo > 0 && largo + bytes > TopeDeBytes)
                File.Move(_actual, _anterior, overwrite: true);
            File.AppendAllText(_actual, linea, JsonDeFallas.Utf8SinBom);
        }
    }

    /// <summary>Las últimas <paramref name="maximo"/> fallas, de la más vieja a la más nueva. Una línea rota se saltea.</summary>
    public IReadOnlyList<Falla> Leer(int maximo = 50)
    {
        var fallas = new List<Falla>();
        lock (_cerrojo)
        {
            foreach (var ruta in new[] { _anterior, _actual })
            {
                if (!File.Exists(ruta)) continue;
                foreach (var linea in File.ReadLines(ruta, JsonDeFallas.Utf8SinBom))
                {
                    if (string.IsNullOrWhiteSpace(linea)) continue;
                    try
                    {
                        if (JsonSerializer.Deserialize<Falla>(linea, JsonDeFallas.EnUnaLinea) is { } falla) fallas.Add(falla);
                    }
                    catch (JsonException)
                    {
                        // Una línea cortada (el proceso murió mientras escribía): se saltea.
                    }
                }
            }
        }
        return fallas.Count <= maximo ? fallas : fallas.GetRange(fallas.Count - maximo, maximo);
    }

    /// <summary>Lo que ocupan los dos archivos juntos.</summary>
    public long Bytes
    {
        get
        {
            lock (_cerrojo)
                return (File.Exists(_actual) ? new FileInfo(_actual).Length : 0) + (File.Exists(_anterior) ? new FileInfo(_anterior).Length : 0);
        }
    }
}
