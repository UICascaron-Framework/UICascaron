using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace UICascaron.Receptor.IngresoApi;

/// <summary>Una cuenta de demo: el usuario con que se ingresa, el identificador estable y el hash de la clave.</summary>
internal sealed record CuentaDeDemo(string Usuario, string Id, string? Nombre, string Clave);

/// <summary>
/// ADR-0002, pieza B — Las cuentas del ingreso Api del receptor didáctico (--ingreso-api &lt;archivo&gt;). NO es una
/// referencia para producción: un archivo JSON como base de usuarios.
///
///   { "cuentas": [ { "usuario": "encuestadora", "id": "u-…", "nombre": "…", "clave": "pbkdf2-sha256$600000$&lt;sal&gt;$&lt;hash&gt;" } ] }
///
/// La clave nunca está en claro: PBKDF2-HMAC-SHA256 de la BCL, 600 000 iteraciones y sal aleatoria de 16 bytes por
/// cuenta (OWASP Password Storage Cheat Sheet: «PBKDF2-HMAC-SHA256: 600,000 iterations»). Las cuentas se crean con
/// «uicascaron-receptor cuenta-nueva», que genera la clave y la muestra una sola vez.
/// </summary>
internal sealed class CuentasDelReceptor
{
    public const string Esquema = "pbkdf2-sha256";
    public const int IteracionesPorDefecto = 600_000;
    private const int BytesDeSal = 16;
    private const int BytesDelHash = 32;

    // Sin 0/O ni 1/l/I: la clave se dicta o se copia a mano en la demo.
    private const string Alfabeto = "abcdefghijkmnpqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    private readonly Dictionary<string, CuentaDeDemo> _porUsuario;
    private readonly Lazy<string> _senuelo;
    private readonly int _minimo;

    /// <summary>Piso de iteraciones de un hash guardado: uno editado a mano con menos no coincide nunca.</summary>
    public const int IteracionesMinimas = 100_000;

    public CuentasDelReceptor(IEnumerable<CuentaDeDemo> cuentas, int iteracionesDelSenuelo = IteracionesPorDefecto)
    {
        _porUsuario = cuentas.ToDictionary(c => Normalizar(c.Usuario), StringComparer.Ordinal);
        // Un usuario que no existe cuesta lo mismo que una clave mal: no se puede saber por el tiempo si la cuenta existe.
        _senuelo = new(() => Hashear(Convert.ToHexString(RandomNumberGenerator.GetBytes(16)), iteracionesDelSenuelo));
        // Las pruebas usan pocas iteraciones: el piso no exige más de las que usa el propio receptor.
        _minimo = Math.Min(IteracionesMinimas, iteracionesDelSenuelo);
    }

    public int Cantidad => _porUsuario.Count;

    /// <summary>La cuenta si el usuario existe y la clave coincide; si no, null (sin decir cuál de las dos falló).</summary>
    public CuentaDeDemo? Verificar(string usuario, string clave)
    {
        if (_porUsuario.TryGetValue(Normalizar(usuario), out var cuenta))
            return CoincideLaClave(clave, cuenta.Clave, _minimo) ? cuenta : null;
        CoincideLaClave(clave, _senuelo.Value, _minimo);
        return null;
    }

    public static string Normalizar(string usuario) => usuario.Trim().ToLowerInvariant();

    /// <summary>«pbkdf2-sha256$iteraciones$sal$hash», sal y hash en base64.</summary>
    public static string Hashear(string clave, int iteraciones = IteracionesPorDefecto)
    {
        var sal = RandomNumberGenerator.GetBytes(BytesDeSal);
        var hash = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(clave), sal, iteraciones, HashAlgorithmName.SHA256, BytesDelHash);
        return string.Join('$', Esquema, iteraciones.ToString(CultureInfo.InvariantCulture), Convert.ToBase64String(sal), Convert.ToBase64String(hash));
    }

    /// <summary>
    /// Compara en tiempo constante. Un hash con otro formato, con menos de <paramref name="minimo"/> iteraciones o con
    /// un largo distinto de 32 bytes no coincide nunca (un hash vacío aceptaría cualquier clave).
    /// </summary>
    public static bool CoincideLaClave(string clave, string guardado, int minimo = IteracionesMinimas)
    {
        var partes = guardado.Split('$');
        if (partes.Length != 4 || partes[0] != Esquema
            || !int.TryParse(partes[1], NumberStyles.None, CultureInfo.InvariantCulture, out var iteraciones) || iteraciones < Math.Max(1, minimo))
            return false;
        byte[] sal, esperado;
        try
        {
            sal = Convert.FromBase64String(partes[2]);
            esperado = Convert.FromBase64String(partes[3]);
        }
        catch (FormatException)
        {
            return false;
        }
        if (esperado.Length != BytesDelHash || sal.Length == 0) return false;
        var calculado = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(clave), sal, iteraciones, HashAlgorithmName.SHA256, esperado.Length);
        return CryptographicOperations.FixedTimeEquals(calculado, esperado);
    }

    /// <summary>Una clave aleatoria de <paramref name="largo"/> caracteres (≈ 5,8 bits cada uno).</summary>
    public static string ClaveNueva(int largo = 16) => RandomNumberGenerator.GetString(Alfabeto, largo);

    /// <summary>Un identificador estable y opaco: el dueño de lo pendiente en el teléfono es «api:{id}».</summary>
    public static string IdNuevo() => "u-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();

    public static CuentasDelReceptor Leer(string archivo) => new(LeerCuentas(archivo));

    public static IReadOnlyList<CuentaDeDemo> LeerCuentas(string archivo)
    {
        if (!File.Exists(archivo)) return [];
        var raiz = JsonNode.Parse(File.ReadAllText(archivo)) as JsonObject
            ?? throw new FormatException($"{archivo}: no es un objeto JSON.");
        return (raiz["cuentas"] as JsonArray ?? new JsonArray())
            .Select(n => n as JsonObject ?? throw new FormatException($"{archivo}: una cuenta no es un objeto."))
            .Select(n => new CuentaDeDemo(
                (string?)n["usuario"] ?? throw new FormatException($"{archivo}: una cuenta no tiene «usuario»."),
                (string?)n["id"] ?? throw new FormatException($"{archivo}: una cuenta no tiene «id»."),
                (string?)n["nombre"],
                (string?)n["clave"] ?? throw new FormatException($"{archivo}: una cuenta no tiene «clave».")))
            .ToList();
    }

    /// <summary>
    /// Agrega (o reemplaza, por usuario) una cuenta con una clave nueva y devuelve la clave en claro: quien llama la
    /// muestra una sola vez. El archivo guarda sólo el hash. Con <paramref name="claveElegida"/> (sólo para cuentas de
    /// prueba en desarrollo, por ejemplo «1234») usa esa clave en vez de generar una.
    /// </summary>
    public static (CuentaDeDemo Cuenta, string Clave) CrearCuenta(string archivo, string usuario, string? nombre, int iteraciones = IteracionesPorDefecto, string? claveElegida = null)
    {
        if (string.IsNullOrWhiteSpace(usuario)) throw new ArgumentException("Falta el usuario.", nameof(usuario));
        if (claveElegida is not null && claveElegida.Length == 0) throw new ArgumentException("La clave elegida está vacía.", nameof(claveElegida));
        var clave = claveElegida ?? ClaveNueva();
        var existentes = LeerCuentas(archivo);
        var anterior = existentes.FirstOrDefault(c => Normalizar(c.Usuario) == Normalizar(usuario));
        // El id no cambia si la cuenta ya existía: lo pendiente en los teléfonos sigue siendo de esa persona.
        var cuenta = new CuentaDeDemo(usuario.Trim(), anterior?.Id ?? IdNuevo(), nombre ?? anterior?.Nombre, Hashear(clave, iteraciones));
        var todas = existentes.Where(c => c != anterior).Append(cuenta)
            .Select(c => new JsonObject { ["usuario"] = c.Usuario, ["id"] = c.Id, ["nombre"] = c.Nombre, ["clave"] = c.Clave });
        var carpeta = Path.GetDirectoryName(Path.GetFullPath(archivo));
        if (carpeta is not null) Directory.CreateDirectory(carpeta);
        File.WriteAllText(archivo, new JsonObject { ["cuentas"] = new JsonArray(todas.ToArray<JsonNode?>()) }.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");
        // Los hashes no se muestran a otros usuarios del equipo: 600 donde el sistema lo permite.
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(archivo, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        return (cuenta, clave);
    }
}
