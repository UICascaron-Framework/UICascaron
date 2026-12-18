using System.Security.Cryptography;
using System.Text;

namespace UICascaron.Core.Fotos;

/// <summary>Dónde está una foto que una respuesta nombra.</summary>
public enum EstadoDeLaFoto
{
    /// <summary>En el teléfono, esperando que el receptor la acepte.</summary>
    Pendiente,

    /// <summary>El receptor ya la aceptó y se borró del teléfono (queda sólo la marca).</summary>
    Enviada,

    /// <summary>No está: ni el archivo ni la marca. La fila no puede completarse (va a carta muerta con su motivo).</summary>
    Falta
}

/// <summary>
/// camera.capture — Las fotos en el almacenamiento propio del cascarón (en el teléfono, FileSystem.AppDataDirectory/fotos;
/// con -p:FcDesbloqueo=Sistema esa carpeta queda fuera de la copia de seguridad). Archivos sueltos, sin tabla: el esquema
/// de la base es fijo (C-1) y la asociación con la fila del outbox es la carpeta de su clave.
///
///   sueltas/{id}.jpg           sacada y todavía no adjuntada a una respuesta (camera.discard la borra)
///   envios/{carpeta}/{id}.jpg  adjuntada a la fila del outbox de esa clave, esperando el envío
///   envios/{carpeta}/{id}.ok   marca: el receptor la aceptó; el .jpg ya se borró
///
/// {carpeta} es la clave de idempotencia si es segura como nombre de archivo, o su SHA-256 si no lo es.
/// Escribir es «temporal + mover», para que un corte no deje una foto a medias con su nombre final.
/// </summary>
public sealed class AlmacenDeFotos
{
    private const string Sueltas = "sueltas";
    private const string Envios = "envios";
    private const string Extension = ".jpg";
    private const string MarcaDeEnviada = ".ok";

    public AlmacenDeFotos(string raiz)
    {
        Raiz = Path.GetFullPath(raiz);
    }

    public string Raiz { get; }

    public async Task GuardarSueltaAsync(string id, byte[] jpeg, CancellationToken ct = default)
    {
        var destino = RutaSuelta(IdDeFoto.Validar(id));
        Directory.CreateDirectory(Path.GetDirectoryName(destino)!);
        var temporal = destino + ".tmp";
        await File.WriteAllBytesAsync(temporal, jpeg, ct);
        File.Move(temporal, destino, overwrite: true);
    }

    /// <summary>camera.discard — Borra una foto que no se usó. Devuelve si estaba.</summary>
    public bool Descartar(string id)
    {
        var ruta = RutaSuelta(IdDeFoto.Validar(id));
        if (!File.Exists(ruta)) return false;
        File.Delete(ruta);
        return true;
    }

    public bool ExisteSuelta(string id) => File.Exists(RutaSuelta(IdDeFoto.Validar(id)));

    /// <summary>
    /// Adjunta las fotos a la fila de <paramref name="clave"/>: las mueve de «sueltas» a la carpeta de la clave. Se llama
    /// ANTES de guardar la fila, para que el sincronizador nunca vea una fila sin sus fotos. Es idempotente: una foto que
    /// ya está en la carpeta (o ya se envió) se deja como está. Devuelve los ids que no encontró en ningún lado.
    /// </summary>
    public IReadOnlyList<string> Asociar(string clave, IEnumerable<string> ids)
    {
        var faltan = new List<string>();
        var carpeta = CarpetaDe(clave);
        foreach (var id in ids.Select(IdDeFoto.Validar).Distinct(StringComparer.Ordinal))
        {
            if (Estado(clave, id) != EstadoDeLaFoto.Falta) continue;
            var suelta = RutaSuelta(id);
            if (!File.Exists(suelta)) { faltan.Add(id); continue; }
            Directory.CreateDirectory(carpeta);
            File.Move(suelta, Path.Combine(carpeta, id + Extension), overwrite: true);
        }
        return faltan;
    }

    public EstadoDeLaFoto Estado(string clave, string id)
    {
        var carpeta = CarpetaDe(clave);
        IdDeFoto.Validar(id);
        if (File.Exists(Path.Combine(carpeta, id + Extension))) return EstadoDeLaFoto.Pendiente;
        if (File.Exists(Path.Combine(carpeta, id + MarcaDeEnviada))) return EstadoDeLaFoto.Enviada;
        return EstadoDeLaFoto.Falta;
    }

    /// <summary>Los bytes de una foto adjuntada y pendiente; null si no está.</summary>
    public async Task<byte[]?> LeerAsync(string clave, string id, CancellationToken ct = default)
    {
        var ruta = Path.Combine(CarpetaDe(clave), IdDeFoto.Validar(id) + Extension);
        try
        {
            return await File.ReadAllBytesAsync(ruta, ct);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    /// <summary>El receptor la aceptó: se borra del teléfono y queda la marca, para no volver a mandarla.</summary>
    public void MarcarEnviada(string clave, string id)
    {
        var carpeta = CarpetaDe(clave);
        Directory.CreateDirectory(carpeta);
        File.WriteAllBytes(Path.Combine(carpeta, IdDeFoto.Validar(id) + MarcaDeEnviada), []);
        File.Delete(Path.Combine(carpeta, id + Extension));
    }

    /// <summary>La fila quedó enviada (respuesta y todas sus fotos): se borra su carpeta.</summary>
    public void BorrarEnvio(string clave)
    {
        var carpeta = CarpetaDe(clave);
        if (Directory.Exists(carpeta)) Directory.Delete(carpeta, recursive: true);
    }

    /// <summary>
    /// Fotos huérfanas: el contenido guarda los ids de las sueltas sólo en la memoria de la página, así que si la app se
    /// cerró antes de registrar la respuesta nadie va a llamar camera.discard. El cascarón las borra al arrancar: toda
    /// suelta escrita antes de <paramref name="anterioresA"/> (el arranque de este proceso) ya no tiene quién la nombre.
    /// Las adjuntadas a una fila (envios/) no se tocan. Devuelve cuántas borró.
    /// </summary>
    public int LimpiarSueltas(DateTimeOffset anterioresA)
    {
        var carpeta = Path.Combine(Raiz, Sueltas);
        if (!Directory.Exists(carpeta)) return 0;
        var borradas = 0;
        foreach (var archivo in Directory.EnumerateFiles(carpeta))
        {
            if (File.GetLastWriteTimeUtc(archivo) >= anterioresA.UtcDateTime) continue;
            File.Delete(archivo);
            borradas++;
        }
        return borradas;
    }

    /// <summary>Para el diagnóstico: cuántas fotos hay sueltas y cuántas esperan envío.</summary>
    public (int Sueltas, int Pendientes) Contar()
    {
        int Cuantas(string carpeta, SearchOption opcion) =>
            Directory.Exists(carpeta) ? Directory.EnumerateFiles(carpeta, "*" + Extension, opcion).Count() : 0;
        return (Cuantas(Path.Combine(Raiz, Sueltas), SearchOption.TopDirectoryOnly),
                Cuantas(Path.Combine(Raiz, Envios), SearchOption.AllDirectories));
    }

    private string RutaSuelta(string id) => Path.Combine(Raiz, Sueltas, id + Extension);

    private string CarpetaDe(string clave)
    {
        if (string.IsNullOrWhiteSpace(clave)) throw new ArgumentException("La fila no tiene clave de idempotencia.", nameof(clave));
        return Path.Combine(Raiz, Envios, NombreSeguro(clave));
    }

    /// <summary>La clave tal cual si sólo tiene letras ASCII, dígitos, «-» y «_» (hasta 64); si no, su SHA-256 en hex.</summary>
    public static string NombreSeguro(string clave) =>
        clave.Length is > 0 and <= 64 && clave.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')
            ? clave
            : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(clave))).ToLowerInvariant();
}
