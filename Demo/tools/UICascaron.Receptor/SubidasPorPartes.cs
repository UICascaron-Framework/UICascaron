using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using UICascaron.Core.Contracts;
using UICascaron.Core.Contracts.Encuestas;
using UICascaron.Core.Fotos;
using UICascaron.Core.Update;

namespace UICascaron.Receptor;

/// <summary>
/// Lo que contesta la subida por partes: status y detalle, y para los encabezados el desplazamiento confirmado
/// (Upload-Offset), el largo del manifiesto (Upload-Length), si el adjunto ya está entero (Upload-Complete), lo que le
/// queda a lo parcial antes de vencer (max-age de Upload-Limit) y, al terminar, el paquete del PUT entero (K2-8).
/// </summary>
internal sealed record RespuestaDeSubida(int Status, string Detalle, long? Desplazamiento = null, long? Largo = null,
    bool Completo = false, RespuestaDelPaquete? Paquete = null, TimeSpan? Vence = null);

/// <summary>
/// ADR-0004, K2-12 — La subida reanudable del lado del receptor, sin HTTP (se prueba en Gate.Tests; la capa HTTP está en
/// RecepcionDeSubidas.cs). Va DEBAJO del PUT de cada adjunto: la identidad sigue siendo {clave, id}, con su dueño y la
/// huella del manifiesto (K2-8), y la última parte pasa por la misma regla que el PUT entero
/// (<see cref="FotosRecibidas.RecibirAdjunto"/>: estructura, idempotencia, dueño y paquete completo).
///
/// Recurso: <c>/respuestas/{clave}/adjuntos/{id}/subida</c>.
///   — HEAD: cuánto se tiene (Upload-Offset), sobre Upload-Length = los bytes del manifiesto;
///   — PUT con <c>Content-Range: bytes a-b/L</c>: agrega la parte si a = lo confirmado (204); la última da lo mismo que el
///     PUT entero (201 con el paquete), o 422 si la huella no coincide; 409 si a no coincide, si la parte se repite o si
///     hay otro PUT del mismo adjunto en curso (un candado por {clave, id}); 400 rango o largo mal; 413 parte grande;
///   — DELETE: descarta lo parcial.
/// Sin manifiesto, con la pieza del paquete completo apagada, con un adjunto ajeno o fuera del manifiesto, todo da 404 y
/// el teléfono usa el PUT entero de siempre. <c>/fotos/{id}</c> no tiene subida por partes: las fotos van enteras.
///
/// Cada parte es atómica: se escribe en un temporal y se agrega a lo parcial sólo si llegó entera; un cuerpo cortado o
/// abortado (K2-5) se descarta entero, así el desplazamiento siempre cae en un borde de parte.
///
/// Lo parcial vive en {datos}/parciales/{clave}/{id}.part y {id}.json (la carpeta de la clave con el mismo nombre seguro
/// que las fotos). Se borra al completar, ante una huella que no coincide, con DELETE, cuando la respuesta pasa a
/// VersionRetirada o CartaMuerta (<see cref="DescartarClave"/>) y a los 7 días sin avance (<see cref="Vencimiento"/>), que
/// se barre al arrancar y en cada HEAD o PUT de la clave. Lo parcial no cuenta en «faltan» ni en las aceptadas (K2-8,
/// K2-9). Pensado para UNA instancia del receptor, como el paquete completo: lo parcial en disco local no se comparte.
/// </summary>
internal sealed class SubidasPorPartes(AlmacenDeRespuestas almacen, FotosRecibidas fotos, string carpetaDeDatos, IReloj reloj,
    ReglaDelPaqueteCompleto? regla = null, long? maximoDeLaParte = null, long? maximoDelAdjunto = null)
{
    /// <summary>K2-12 — La parte de la app es de 4 MiB (provisional); el receptor admite 1 MiB más de margen.</summary>
    public const long MaximoDeLaPartePorDefecto = 5 * 1024 * 1024;

    /// <summary>
    /// K3 8 de la ADR-0004 (el video) — El tope de un adjunto entero por partes, propio de la subida reanudable: el PUT
    /// entero sigue con FotosRecibidas.LimiteDeBytes (10 MB) y un adjunto más grande sólo entra por partes. 2048 MiB es
    /// un valor inicial SIN MEDIR (no salió de videos reales); se cambia con --reanudable-max-mib.
    /// </summary>
    public const long MaximoDelAdjuntoPorDefecto = 2048L * 1024 * 1024;

    /// <summary>K2-12 — Lo parcial vence a los 7 días sin avance.</summary>
    public static readonly TimeSpan Vencimiento = TimeSpan.FromDays(7);

    private readonly ReglaDelPaqueteCompleto _regla = regla ?? ReglaDelPaqueteCompleto.PorDefecto;
    private readonly ConcurrentDictionary<string, byte> _enCurso = new(StringComparer.Ordinal);

    /// <summary>El tamaño máximo de una parte (max-append-size de Upload-Limit, como en el borrador del IETF); más grande da 413.</summary>
    public long MaximoDeLaParte { get; } = maximoDeLaParte ?? MaximoDeLaPartePorDefecto;

    /// <summary>El tope del adjunto entero (Upload-Length, el largo del manifiesto); más grande da 413 en el HEAD y en cada parte.</summary>
    public long MaximoDelAdjunto { get; } = maximoDelAdjunto ?? MaximoDelAdjuntoPorDefecto;

    private RespuestaDeSubida Grande(long largo) =>
        new(413, $"el adjunto pasa de {MaximoDelAdjunto / (1024 * 1024)} MiB (el tope de la subida por partes)", 0, largo);

    public string Carpeta { get; } = Path.Combine(carpetaDeDatos, "parciales");

    private static readonly RespuestaDeSubida NoEsta = new(404, "no hay subida por partes para ese adjunto: va el PUT entero");

    /// <summary>Lo que se guarda junto a {id}.part. «Desplazamiento» = los bytes de .part ya confirmados.</summary>
    private sealed record Parcial(long L, string Sha256, string? Dueno, DateTimeOffset Creado, DateTimeOffset UltimoAvance, long Desplazamiento);

    private sealed record Objetivo(RespuestaRecibida Respuesta, AdjuntoDelManifiesto Declarado, FotoRecibida? Recibido);

    /// <summary>HEAD: cuánto se tiene de ese adjunto.</summary>
    public RespuestaDeSubida Consultar(string clave, string id, string? dueno)
    {
        if (Buscar(clave, id, dueno) is not { } o) return NoEsta;
        BarrerClave(clave);
        var largo = o.Declarado.Bytes;
        if (o.Recibido is null && largo > MaximoDelAdjunto) return Grande(largo);
        if (o.Recibido is not null)
        {
            ConCandado(clave, id, () => Borrar(clave, id));
            return new(200, "completo", largo, largo, true, Vence: Vencimiento);
        }
        var parcial = LeerParcial(clave, id);
        return new(200, "parcial", parcial?.Desplazamiento ?? 0, largo, false, Vence: LeQueda(parcial));
    }

    /// <summary>PUT de una parte. <paramref name="rango"/> es el Content-Range y <paramref name="largoDelCuerpo"/>, el Content-Length.</summary>
    public async Task<RespuestaDeSubida> PonerParteAsync(string clave, string id, string? dueno, string? rango, long? largoDelCuerpo,
        Stream cuerpo, CancellationToken cancelar = default)
    {
        if (Buscar(clave, id, dueno) is not { } o) return NoEsta;
        BarrerClave(clave);
        var largo = o.Declarado.Bytes;

        // Idempotencia de hoy: el adjunto ya está entero (por el PUT entero o por partes).
        if (o.Recibido is { } ya)
        {
            ConCandado(clave, id, () => Borrar(clave, id));
            return ya.Sha256 == o.Declarado.Sha256
                ? new(200, "repetida, no se duplicó", largo, largo, true, _regla.Contestar(o.Respuesta))
                : new(409, "ya se recibió otro adjunto con ese id", largo, largo, true, _regla.Contestar(o.Respuesta));
        }

        if (LeerRango(rango) is not { } leido) return new(400, "Content-Range va como «bytes a-b/L», con a ≤ b < L");
        var (a, b, total) = leido;
        if (total != largo) return new(400, $"el largo de Content-Range ({total}) no es el del manifiesto ({largo})");
        if (largoDelCuerpo != b - a + 1) return new(400, $"Content-Length tiene que ser b-a+1 = {b - a + 1}");
        if (largoDelCuerpo > MaximoDeLaParte) return new(413, $"la parte pasa de {MaximoDeLaParte} bytes (Upload-Limit max-append-size)");
        // K3 8 (el video) — El adjunto entero tiene el tope propio de la subida por partes, no los 10 MB del PUT entero.
        if (largo > MaximoDelAdjunto) return Grande(largo);

        var llave = Llave(clave, id);
        if (!_enCurso.TryAdd(llave, 0))
            return new(409, "hay otro PUT de este adjunto en curso", LeerParcial(clave, id)?.Desplazamiento ?? 0, largo);
        var temporal = Base(clave, id) + ".parte.tmp";
        try
        {
            var previo = Reparar(clave, id);
            var n = previo?.Desplazamiento ?? 0;
            if (a != n) return new(409, a < n ? "esa parte ya se recibió" : "el desplazamiento no coincide con lo recibido", n, largo);

            Directory.CreateDirectory(Path.GetDirectoryName(temporal)!);
            if (!await CopiarEnteraAsync(cuerpo, temporal, b - a + 1, cancelar))
                return new(400, "la parte llegó cortada o con bytes de más: se descartó entera", n, largo);

            // Llegó entera: se agrega aunque después se corte la conexión, y recién ahí se confirma en el .json.
            using (var destino = new FileStream(Base(clave, id) + ".part", FileMode.Append, FileAccess.Write))
            using (var origen = File.OpenRead(temporal))
            {
                origen.CopyTo(destino);
                destino.Flush(flushToDisk: true);
            }
            var ahora = reloj.Ahora;
            Escribir(clave, id, new Parcial(largo, o.Declarado.Sha256, dueno, previo?.Creado ?? ahora, ahora, b + 1));
            return b + 1 < largo ? new(204, "parte recibida", b + 1, largo) : Terminar(clave, id, dueno, o);
        }
        finally
        {
            Quitar(temporal);
            _enCurso.TryRemove(llave, out _);
        }
    }

    /// <summary>DELETE: descarta lo parcial de ese adjunto (204 también si no había nada).</summary>
    public RespuestaDeSubida Descartar(string clave, string id, string? dueno)
    {
        if (Buscar(clave, id, dueno) is null) return NoEsta;
        return ConCandado(clave, id, () => Borrar(clave, id))
            ? new(204, "descartada")
            : new(409, "hay otro PUT de este adjunto en curso", LeerParcial(clave, id)?.Desplazamiento ?? 0);
    }

    /// <summary>
    /// Lo parcial de toda la clave, cuando la respuesta pasa a VersionRetirada o CartaMuerta (el teléfono manda además un
    /// DELETE por adjunto; si se pierde, alcanza con esto o con el vencimiento).
    /// </summary>
    public void DescartarClave(string clave)
    {
        var carpeta = CarpetaDe(clave);
        if (!Directory.Exists(carpeta)) return;
        foreach (var json in Directory.EnumerateFiles(carpeta, "*.json"))
        {
            var id = Path.GetFileNameWithoutExtension(json);
            ConCandado(clave, id, () => Borrar(clave, id));
        }
        BorrarSiVacia(carpeta);
    }

    /// <summary>Barre lo vencido de todas las claves (al arrancar). Devuelve cuántos adjuntos parciales se borraron.</summary>
    public int BarrerVencidas() =>
        Directory.Exists(Carpeta) ? Directory.EnumerateDirectories(Carpeta).ToList().Sum(BarrerCarpeta) : 0;

    private int BarrerClave(string clave) => BarrerCarpeta(CarpetaDe(clave));

    private int BarrerCarpeta(string carpeta)
    {
        if (!Directory.Exists(carpeta)) return 0;
        var nombre = Path.GetFileName(carpeta);
        var borrados = 0;
        // Lo vencido (o ilegible) y un .part sin su .json; el barrido no toca lo que tiene un PUT en curso.
        foreach (var id in Directory.EnumerateFiles(carpeta).Select(f => Path.GetFileName(f))
                     .Where(f => f.EndsWith(".json", StringComparison.Ordinal) || f.EndsWith(".part", StringComparison.Ordinal))
                     .Select(f => f[..f.LastIndexOf('.')]).Distinct().ToList())
        {
            var b = Path.Combine(carpeta, id);
            var parcial = Leer(b + ".json");
            if (parcial is not null && reloj.Ahora - parcial.UltimoAvance < Vencimiento) continue;
            if (ConCandado(nombre + "\n" + id, () => { Quitar(b + ".part"); Quitar(b + ".json"); })) borrados++;
        }
        BorrarSiVacia(carpeta);
        return borrados;
    }

    /// <summary>La última parte: SHA-256 de todo contra el manifiesto y la misma regla que el PUT entero.</summary>
    private RespuestaDeSubida Terminar(string clave, string id, string? dueno, Objetivo o)
    {
        var largo = o.Declarado.Bytes;
        // K2-12 — La huella se mide leyendo el archivo como flujo: un video no se junta en memoria.
        var archivo = new FileInfo(Base(clave, id) + ".part");
        string huella;
        using (var parte = archivo.OpenRead())
            huella = ReglaDelPaqueteCompleto.Huella(parte);
        if (huella != o.Declarado.Sha256)
        {
            Borrar(clave, id);
            return new(422, "huella no coincide", 0, largo);
        }
        // El tipo es el del manifiesto: las partes viajan como application/octet-stream.
        // Si se acepta, el .part se mueve al lugar del adjunto (no se copia); si no, Borrar lo quita.
        var recibido = fotos.RecibirAdjunto(clave, id, dueno, o.Declarado.Tipo, archivo, huella);
        Borrar(clave, id);
        return recibido.Status is 200 or 201
            ? new(recibido.Status, recibido.Detalle, largo, largo, true, recibido.Paquete)
            : new(recibido.Status, recibido.Detalle, 0, largo, false, recibido.Paquete);
    }

    /// <summary>
    /// El adjunto, si la respuesta existe, es de <paramref name="dueno"/> y su manifiesto lo declara (con la pieza
    /// encendida). Respuesta 13 del PO: cada pedido del dueño cuenta como contacto del teléfono, también el HEAD y cada parte.
    /// </summary>
    private Objetivo? Buscar(string clave, string id, string? dueno) =>
        !_regla.Encendida || !IdDeFoto.EsValido(id) ? null : almacen.Con<Objetivo?>(respuestas =>
        {
            if (!respuestas.TryGetValue(clave, out var r) || !string.Equals(r.Dueno, dueno, StringComparison.Ordinal)) return (null, false);
            if (ReglaDelPaqueteCompleto.Declarado(r.Envio, id) is not { } declarado) return (null, false);
            var contacto = r with { UltimoContacto = reloj.Ahora };
            respuestas[clave] = contacto;
            return (new(contacto, declarado, r.FotosRecibidas?.FirstOrDefault(f => f.Id == id)), true);
        });

    /// <summary>
    /// Bajo el candado: deja .part con el largo confirmado en el .json. Un .part más largo es una parte a medio agregar
    /// (una caída en el medio) y se recorta; uno más corto, o sin .json, no se puede confiar y se empieza de nuevo.
    /// </summary>
    private Parcial? Reparar(string clave, string id)
    {
        var b = Base(clave, id);
        var parcial = LeerParcial(clave, id);
        var largo = File.Exists(b + ".part") ? new FileInfo(b + ".part").Length : 0;
        if (parcial is null || largo < parcial.Desplazamiento)
        {
            Borrar(clave, id);
            return null;
        }
        if (largo > parcial.Desplazamiento)
            using (var parte = new FileStream(b + ".part", FileMode.Open, FileAccess.Write)) parte.SetLength(parcial.Desplazamiento);
        return parcial;
    }

    private static async Task<bool> CopiarEnteraAsync(Stream cuerpo, string temporal, long largo, CancellationToken cancelar)
    {
        try
        {
            using var salida = new FileStream(temporal, FileMode.Create, FileAccess.Write);
            var buffer = new byte[81920];
            long copiados = 0;
            while (copiados < largo)
            {
                var leidos = await cuerpo.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, largo - copiados)), cancelar);
                if (leidos == 0) return false;
                salida.Write(buffer, 0, leidos);
                copiados += leidos;
            }
            // Nada después de b: Kestrel corta en Content-Length, pero la clase no depende de eso.
            return await cuerpo.ReadAsync(buffer.AsMemory(0, 1), cancelar) == 0;
        }
        catch (Exception e) when (e is IOException or OperationCanceledException)
        {
            // K2-5 — Cuerpo cortado o conexión abortada (BadHttpRequestException de Kestrel es un IOException).
            return false;
        }
    }

    /// <summary><c>bytes a-b/L</c> con 0 ≤ a ≤ b &lt; L; null si no tiene esa forma.</summary>
    internal static (long A, long B, long L)? LeerRango(string? rango)
    {
        if (rango is null || !rango.StartsWith("bytes ", StringComparison.Ordinal)) return null;
        var partes = rango[6..].Split('/');
        if (partes.Length != 2) return null;
        var extremos = partes[0].Split('-');
        if (extremos.Length != 2) return null;
        static bool Entero(string s, out long v) =>
            long.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out v);
        if (!Entero(extremos[0], out var a) || !Entero(extremos[1], out var b) || !Entero(partes[1], out var l)) return null;
        return a <= b && b < l ? (a, b, l) : null;
    }

    private TimeSpan LeQueda(Parcial? parcial)
    {
        if (parcial is null) return Vencimiento;
        var queda = Vencimiento - (reloj.Ahora - parcial.UltimoAvance);
        return queda > TimeSpan.Zero ? queda : TimeSpan.Zero;
    }

    /// <summary>Corre <paramref name="accion"/> con el candado de {clave, id}; false si hay un PUT en curso.</summary>
    private bool ConCandado(string clave, string id, Action accion) => ConCandado(Llave(clave, id), accion);

    private bool ConCandado(string llave, Action accion)
    {
        if (!_enCurso.TryAdd(llave, 0)) return false;
        try { accion(); }
        finally { _enCurso.TryRemove(llave, out _); }
        return true;
    }

    private Parcial? LeerParcial(string clave, string id) => Leer(Base(clave, id) + ".json");

    private static Parcial? Leer(string json)
    {
        try { return File.Exists(json) ? JsonDelContrato.Leer<Parcial>(File.ReadAllText(json)) : null; }
        catch (Exception e) when (e is IOException or System.Text.Json.JsonException) { return null; }
    }

    private void Escribir(string clave, string id, Parcial parcial)
    {
        var json = Base(clave, id) + ".json";
        File.WriteAllText(json + ".tmp", JsonDelContrato.Escribir(parcial));
        File.Move(json + ".tmp", json, overwrite: true);
    }

    private void Borrar(string clave, string id)
    {
        var b = Base(clave, id);
        Quitar(b + ".part");
        Quitar(b + ".json");
    }

    private static void Quitar(string ruta)
    {
        if (File.Exists(ruta)) File.Delete(ruta);
    }

    /// <summary>La carpeta vacía de una clave se borra sólo al barrer y al descartar la clave (no compite con un PUT que la crea).</summary>
    private static void BorrarSiVacia(string carpeta)
    {
        try
        {
            if (Directory.Exists(carpeta) && !Directory.EnumerateFileSystemEntries(carpeta).Any()) Directory.Delete(carpeta);
        }
        catch (IOException)
        {
            // Otro PUT acaba de escribir en ella: queda para el próximo barrido.
        }
    }

    private string CarpetaDe(string clave) => Path.Combine(Carpeta, AlmacenDeFotos.NombreSeguro(clave));

    private string Base(string clave, string id) => Path.Combine(CarpetaDe(clave), id);

    private string Llave(string clave, string id) => AlmacenDeFotos.NombreSeguro(clave) + "\n" + id;
}
