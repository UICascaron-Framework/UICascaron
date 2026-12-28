using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using UICascaron.Core.Contracts.Encuestas;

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
///   envios/{carpeta}/{id}.ok   marca: el receptor la aceptó. Sin paquete en la respuesta, el .jpg ya se borró; con
///                              paquete (K2-1), el .jpg se guarda hasta el Completo y la marca evita la resubida
///   envios/{carpeta}/{id}.intentos  K2-4: intentos fallidos de esa foto, el último motivo y sus bytes (JSON); se borra
///                              cuando el receptor la acepta
///   envios/{carpeta}/{id}.subida  ADR-0004, K2-12: la subida reanudable de ese adjunto (modo, confirmados, intentos, L
///                              y sha256, JSON); se actualiza después de cada parte confirmada y se borra con la marca .ok
///   envios/{carpeta}/.completo marca: el receptor dio el paquete por completo (o cerrado sin adjunto) en esa fecha; la
///                              carpeta se guarda los días de lo enviado (respuesta 9 del PO) y después se borra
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
    private const string MarcaDeCompleto = ".completo";
    private const string MarcaDeIntentos = ".intentos";
    private const string MarcaDeSubida = ".subida";
    /// <summary>K2-8 — El tipo (MIME) de lo que guarda este almacén: fotos de camera.capture, siempre JPEG.</summary>
    public const string TipoDeFoto = "image/jpeg";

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
    /// ANTES de guardar la fila, para que el sincronizador nunca vea una fila sin sus fotos. Todo o nada: si falta una (no
    /// se sacó, se descartó, o camera.discard la borró en el medio), las que ya se movieron vuelven a «sueltas» y no queda
    /// nada a medias. Idempotente: una foto que ya está en la carpeta (o ya se envió) se deja como está. Devuelve los ids
    /// que no encontró; vacío si las adjuntó todas.
    /// </summary>
    public IReadOnlyList<string> Asociar(string clave, IEnumerable<string> ids)
    {
        var carpeta = CarpetaDe(clave);
        var porMover = ids.Select(IdDeFoto.Validar).Distinct(StringComparer.Ordinal)
            .Where(id => Estado(clave, id) == EstadoDeLaFoto.Falta).ToList();
        var faltan = porMover.Where(id => !File.Exists(RutaSuelta(id))).ToList();
        if (faltan.Count > 0) return faltan;

        var movidas = new List<string>();
        foreach (var id in porMover)
        {
            try
            {
                Directory.CreateDirectory(carpeta);
                File.Move(RutaSuelta(id), Path.Combine(carpeta, id + Extension), overwrite: true);
                movidas.Add(id);
            }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
            {
                // Carrera con camera.discard: se borró entre la mirada y el movimiento. Se deshace lo movido.
                foreach (var movida in movidas)
                    File.Move(Path.Combine(carpeta, movida + Extension), RutaSuelta(movida), overwrite: true);
                return [id];
            }
        }
        return [];
    }

    public EstadoDeLaFoto Estado(string clave, string id)
    {
        var carpeta = CarpetaDe(clave);
        IdDeFoto.Validar(id);
        // K2-1 — La marca manda: con paquete, el .jpg se guarda junto a su marca y la foto ya no está pendiente.
        if (File.Exists(Path.Combine(carpeta, id + MarcaDeEnviada))) return EstadoDeLaFoto.Enviada;
        if (File.Exists(Path.Combine(carpeta, id + Extension))) return EstadoDeLaFoto.Pendiente;
        return EstadoDeLaFoto.Falta;
    }

    /// <summary>Los bytes de una foto adjuntada (pendiente, o enviada y guardada hasta el Completo); null si no está.</summary>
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

    /// <summary>
    /// El receptor la aceptó: queda la marca, para no volver a mandarla. Sin <paramref name="conservar"/> (respuesta sin
    /// paquete, como antes) se borra del teléfono; con él, el archivo se guarda hasta el Completo del servidor (K2-1),
    /// porque el servidor puede volver a pedirla en «faltan».
    /// </summary>
    public void MarcarEnviada(string clave, string id, bool conservar = false)
    {
        var carpeta = CarpetaDe(clave);
        Directory.CreateDirectory(carpeta);
        File.WriteAllBytes(Path.Combine(carpeta, IdDeFoto.Validar(id) + MarcaDeEnviada), []);
        if (!conservar) File.Delete(Path.Combine(carpeta, id + Extension));
        File.Delete(Path.Combine(carpeta, id + MarcaDeIntentos));
        File.Delete(Path.Combine(carpeta, id + MarcaDeSubida));
    }

    /// <summary>
    /// ADR-0004, K2-12 — Lo que el teléfono sabe de la subida reanudable de un adjunto, o null si no tiene. Los intentos
    /// son los del contador de K2-4 (<see cref="IntentosDe"/>): uno solo para el aviso «probá con wifi».
    /// </summary>
    public EstadoDeSubida? SubidaDe(string clave, string id)
    {
        var ruta = Path.Combine(CarpetaDe(clave), IdDeFoto.Validar(id) + MarcaDeSubida);
        try
        {
            if (!File.Exists(ruta) || JsonSerializer.Deserialize<EstadoDeSubida>(File.ReadAllText(ruta)) is not { } leido) return null;
            return leido with { Intentos = IntentosDe(clave, id)?.Intentos ?? 0 };
        }
        catch (JsonException)
        {
            return null;   // una marca rota cuenta como sin subida: el HEAD dice desde dónde seguir (la verdad es el HEAD)
        }
    }

    /// <summary>ADR-0004, K2-12 — Guarda el estado de la subida reanudable (temporal + mover), con los intentos de K2-4.</summary>
    public void GuardarSubida(string clave, string id, EstadoDeSubida estado)
    {
        var carpeta = CarpetaDe(clave);
        Directory.CreateDirectory(carpeta);
        var ruta = Path.Combine(carpeta, IdDeFoto.Validar(id) + MarcaDeSubida);
        var temporal = ruta + ".tmp";
        File.WriteAllText(temporal, JsonSerializer.Serialize(estado with { Intentos = IntentosDe(clave, id)?.Intentos ?? 0 }));
        File.Move(temporal, ruta, overwrite: true);
    }

    /// <summary>
    /// K2-4 — Suma un intento fallido a la foto <paramref name="id"/> de la fila <paramref name="clave"/> (no a la fila) y
    /// guarda el último motivo y los bytes, junto a la foto, como las marcas .ok y .completo. Devuelve el total.
    /// </summary>
    public int SumarIntento(string clave, string id, string motivo, long bytes)
    {
        var carpeta = CarpetaDe(clave);
        Directory.CreateDirectory(carpeta);
        var ruta = Path.Combine(carpeta, IdDeFoto.Validar(id) + MarcaDeIntentos);
        var intentos = (LeerIntentos(ruta)?.Intentos ?? 0) + 1;
        var temporal = ruta + ".tmp";
        File.WriteAllText(temporal, JsonSerializer.Serialize(new IntentosGuardados(intentos, motivo, bytes)));
        File.Move(temporal, ruta, overwrite: true);
        return intentos;
    }

    /// <summary>K2-4 — Los intentos fallidos de una foto, o null si no tiene ninguno.</summary>
    public IntentosDelAdjunto? IntentosDe(string clave, string id)
    {
        var carpeta = CarpetaDe(clave);
        return LeerIntentos(Path.Combine(carpeta, IdDeFoto.Validar(id) + MarcaDeIntentos)) is { } g
            ? new IntentosDelAdjunto(Path.GetFileName(carpeta), id, g.Intentos, g.Motivo, g.Bytes)
            : null;
    }

    /// <summary>K2-4 — Para Diagnóstico: las fotos pendientes (sin marca .ok) que ya tuvieron algún intento fallido.</summary>
    public IReadOnlyList<IntentosDelAdjunto> IntentosPendientes()
    {
        var raiz = Path.Combine(Raiz, Envios);
        if (!Directory.Exists(raiz)) return [];
        var lista = new List<IntentosDelAdjunto>();
        foreach (var ruta in Directory.EnumerateFiles(raiz, "*" + MarcaDeIntentos, SearchOption.AllDirectories))
        {
            if (File.Exists(Path.ChangeExtension(ruta, MarcaDeEnviada))) continue;
            if (LeerIntentos(ruta) is { } g)
                lista.Add(new IntentosDelAdjunto(Path.GetFileName(Path.GetDirectoryName(ruta)!), Path.GetFileNameWithoutExtension(ruta),
                    g.Intentos, g.Motivo, g.Bytes));
        }
        return [.. lista.OrderByDescending(i => i.Intentos)];
    }

    private static IntentosGuardados? LeerIntentos(string ruta)
    {
        try
        {
            return File.Exists(ruta) ? JsonSerializer.Deserialize<IntentosGuardados>(File.ReadAllText(ruta)) : null;
        }
        catch (JsonException)
        {
            return null;   // una marca rota cuenta como sin intentos: el contador vuelve a empezar, la foto no se pierde
        }
    }

    private sealed record IntentosGuardados(int Intentos, string? Motivo, long Bytes);

    /// <summary>
    /// K2-8 — El manifiesto de la fila: por foto, id, tipo, bytes y SHA-256 en hex minúsculas, calculados de los archivos
    /// de su carpeta al guardar la fila (lo arma el contenedor, no el contenido). Null si alguna no está en la carpeta
    /// (una respuesta que ya estaba encolada y cuyas fotos ya se enviaron: su fila guardada no cambia).
    /// </summary>
    public async Task<IReadOnlyList<AdjuntoDelManifiesto>?> ManifiestoAsync(string clave, IEnumerable<string> ids, CancellationToken ct = default)
    {
        var manifiesto = new List<AdjuntoDelManifiesto>();
        foreach (var id in ids.Select(IdDeFoto.Validar).Distinct(StringComparer.Ordinal))
        {
            var bytes = await LeerAsync(clave, id, ct);
            if (bytes is null) return null;
            manifiesto.Add(new(id, TipoDeFoto, bytes.LongLength, Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant()));
        }
        return manifiesto;
    }

    /// <summary>
    /// K2-1, respuesta 9 del PO — El receptor dio el paquete por completo (o cerrado sin adjunto): la carpeta queda con su
    /// marca de fecha y se borra pasados los días de lo enviado (<see cref="LimpiarCompletos"/>).
    /// </summary>
    public void MarcarCompleto(string clave, DateTimeOffset cuando)
    {
        var carpeta = CarpetaDe(clave);
        if (!Directory.Exists(carpeta)) return;   // una fila sin adjuntos no tiene carpeta que guardar
        var marca = Path.Combine(carpeta, MarcaDeCompleto);
        File.WriteAllBytes(marca, []);
        File.SetLastWriteTimeUtc(marca, cuando.UtcDateTime);
    }

    /// <summary>
    /// Respuesta 9 del PO — Borra las carpetas cuyo paquete quedó completo hace más de <paramref name="dias"/> días. Las
    /// que no tienen la marca de completo no se tocan acá.
    /// </summary>
    public int LimpiarCompletos(DateTimeOffset ahora, int dias)
    {
        var raiz = Path.Combine(Raiz, Envios);
        if (!Directory.Exists(raiz)) return 0;
        var limite = ahora.UtcDateTime.AddDays(-Math.Max(0, dias));
        var borradas = 0;
        foreach (var carpeta in Directory.EnumerateDirectories(raiz))
        {
            var marca = Path.Combine(carpeta, MarcaDeCompleto);
            if (!File.Exists(marca) || File.GetLastWriteTimeUtc(marca) > limite) continue;
            Directory.Delete(carpeta, recursive: true);
            borradas++;
        }
        return borradas;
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
    /// Las adjuntadas a una fila (envios/) no se tocan, ni las de <paramref name="conservar"/>: las que nombra un
    /// documento del contenido (el borrador de un formulario guarda su lista de fotos; <see cref="FotosNombradas"/>).
    /// Devuelve cuántas borró.
    /// </summary>
    public int LimpiarSueltas(DateTimeOffset anterioresA, IReadOnlySet<string>? conservar = null)
    {
        var carpeta = Path.Combine(Raiz, Sueltas);
        if (!Directory.Exists(carpeta)) return 0;
        var borradas = 0;
        foreach (var archivo in Directory.EnumerateFiles(carpeta))
        {
            if (File.GetLastWriteTimeUtc(archivo) >= anterioresA.UtcDateTime) continue;
            if (conservar is not null && conservar.Contains(Path.GetFileNameWithoutExtension(archivo))) continue;
            File.Delete(archivo);
            borradas++;
        }
        return borradas;
    }

    /// <summary>
    /// Carpetas de envío huérfanas: las de una fila que no llegó a guardarse (falló la base después de adjuntar) o que
    /// quedó enviada sin que se borrara su carpeta (la app se cerró en el medio). Se borra toda carpeta de antes de
    /// <paramref name="anterioresA"/> que no sea de una fila sin enviar (pendiente o en carta muerta: ésas se conservan,
    /// nunca se borran). Las de después no se tocan: pueden ser de una respuesta que se está encolando ahora.
    /// </summary>
    public int LimpiarEnvios(IEnumerable<string> clavesSinEnviar, DateTimeOffset anterioresA)
    {
        var raiz = Path.Combine(Raiz, Envios);
        if (!Directory.Exists(raiz)) return 0;
        var vivas = clavesSinEnviar.Where(c => !string.IsNullOrWhiteSpace(c)).Select(NombreSeguro).ToHashSet(StringComparer.Ordinal);
        var borradas = 0;
        foreach (var carpeta in Directory.EnumerateDirectories(raiz))
        {
            if (vivas.Contains(Path.GetFileName(carpeta))) continue;
            // Respuesta 9 del PO — Lo enviado con paquete completo se guarda sus días: lo borra LimpiarCompletos.
            if (File.Exists(Path.Combine(carpeta, MarcaDeCompleto))) continue;
            if (Directory.GetLastWriteTimeUtc(carpeta) >= anterioresA.UtcDateTime) continue;
            Directory.Delete(carpeta, recursive: true);
            borradas++;
        }
        return borradas;
    }

    /// <summary>Para el diagnóstico: cuántas fotos hay sueltas y cuántas esperan envío (las de marca .ok no, aunque se guarden).</summary>
    public (int Sueltas, int Pendientes) Contar()
    {
        int Cuantas(string carpeta, SearchOption opcion) =>
            Directory.Exists(carpeta) ? Directory.EnumerateFiles(carpeta, "*" + Extension, opcion).Count() : 0;
        return (Cuantas(Path.Combine(Raiz, Sueltas), SearchOption.TopDirectoryOnly),
                Directory.Exists(Path.Combine(Raiz, Envios))
                    ? Directory.EnumerateFiles(Path.Combine(Raiz, Envios), "*" + Extension, SearchOption.AllDirectories)
                        .Count(f => !File.Exists(Path.ChangeExtension(f, MarcaDeEnviada)))
                    : 0);
    }

    /// <summary>
    /// K2-1, respuesta 7 del PO — Para Diagnóstico: los bytes de las fotos que esperan envío (las sueltas y las de un
    /// envío sin marca) y los de las enviadas que todavía se guardan (con marca, hasta el Completo y sus días).
    /// </summary>
    public (long Pendientes, long Enviadas) Ocupado()
    {
        long pendientes = 0, enviadas = 0;
        var sueltas = Path.Combine(Raiz, Sueltas);
        if (Directory.Exists(sueltas))
            pendientes += Directory.EnumerateFiles(sueltas, "*" + Extension).Sum(f => new FileInfo(f).Length);
        var envios = Path.Combine(Raiz, Envios);
        if (Directory.Exists(envios))
            foreach (var f in Directory.EnumerateFiles(envios, "*" + Extension, SearchOption.AllDirectories))
                if (File.Exists(Path.ChangeExtension(f, MarcaDeEnviada))) enviadas += new FileInfo(f).Length;
                else pendientes += new FileInfo(f).Length;
        return (pendientes, enviadas);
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

/// <summary>K2-4 — Los intentos fallidos de un adjunto pendiente: su carpeta (la clave segura), su id, el último motivo y sus bytes.</summary>
public sealed record IntentosDelAdjunto(string Carpeta, string Id, int Intentos, string? Motivo, long Bytes);

/// <summary>
/// ADR-0004, K2-12 — La subida reanudable de un adjunto, guardada en el teléfono: <c>modo</c> (<see cref="Reanudable"/> o
/// <see cref="Entero"/>, después de un 404 en el HEAD), los bytes <c>confirmados</c> por el último Upload-Offset, los
/// <c>intentos</c> (los de K2-4), <c>L</c> (los bytes del adjunto) y su <c>sha256</c> en hex minúsculas.
/// </summary>
public sealed record EstadoDeSubida(string Modo, long Confirmados, int Intentos, long L, string Sha256)
{
    public const string Reanudable = "reanudable";
    public const string Entero = "entero";
}
