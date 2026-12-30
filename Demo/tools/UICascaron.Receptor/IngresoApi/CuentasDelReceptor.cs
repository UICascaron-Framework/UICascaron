using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using UICascaron.Core.Auth;

namespace UICascaron.Receptor.IngresoApi;

/// <summary>
/// Una cuenta de demo: el usuario con que se ingresa, el identificador estable y el hash de la clave (null hasta que la
/// persona canjea su código de alta). Con la primera entrada (el PO, 20/12/2026), también: la generación (sube con el
/// reseteo; las sesiones de una generación vieja dejan de servir), el código de alta pendiente (sólo su hash), las
/// revocaciones por equipo y la traza de ingresos.
/// </summary>
internal sealed record CuentaDeDemo(string Usuario, string Id, string? Nombre, string? Clave)
{
    public int Generacion { get; init; }
    public AltaPendiente? Alta { get; init; }
    /// <summary>Cuántas veces se revocó cada equipo: un token emitido con otra cuenta de revocaciones no sirve.</summary>
    public IReadOnlyDictionary<string, int> Revocaciones { get; init; } = new Dictionary<string, int>(StringComparer.Ordinal);
    public IReadOnlyList<IngresoRegistrado> Ingresos { get; init; } = [];
    public int RevocacionesDe(string? equipo) => equipo is not null && Revocaciones.TryGetValue(equipo, out var n) ? n : 0;
}

/// <summary>El código de alta vigente de una cuenta: el hash (CodigoDeAlta.Hash), el vencimiento y si ya se usó.</summary>
internal sealed record AltaPendiente(string Hash, DateTimeOffset Vence, bool Usado);

/// <summary>Un ingreso aceptado: la forma («clave» o «codigo»), cuándo y desde qué equipo (el id de la instalación).</summary>
internal sealed record IngresoRegistrado(string Forma, DateTimeOffset Cuando, string Equipo);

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

    private Dictionary<string, CuentaDeDemo> _porUsuario;
    private readonly string? _archivo;
    private (DateTime Fecha, long Largo) _marca;
    private readonly object _cerrojo = new();
    private readonly Lazy<string> _senuelo;
    private readonly int _minimo;

    /// <summary>Piso de iteraciones de un hash guardado: uno editado a mano con menos no coincide nunca.</summary>
    public const int IteracionesMinimas = 100_000;

    public CuentasDelReceptor(IEnumerable<CuentaDeDemo> cuentas, int iteracionesDelSenuelo = IteracionesPorDefecto)
    {
        _porUsuario = Indexar(cuentas);
        // Un usuario que no existe cuesta lo mismo que una clave mal: no se puede saber por el tiempo si la cuenta existe.
        _senuelo = new(() => Hashear(Convert.ToHexString(RandomNumberGenerator.GetBytes(16)), iteracionesDelSenuelo));
        // Las pruebas usan pocas iteraciones: el piso no exige más de las que usa el propio receptor.
        _minimo = Math.Min(IteracionesMinimas, iteracionesDelSenuelo);
    }

    /// <summary>
    /// Con archivo: los comandos del receptor (alta-nueva, cuenta-reseteo, cuenta-revocar) corren en otro proceso y
    /// escriben el archivo; el receptor en marcha lo vuelve a leer cuando cambia (fecha de modificación y largo).
    /// </summary>
    private CuentasDelReceptor(string archivo, int iteraciones) : this(LeerCuentas(archivo), iteraciones)
    {
        _archivo = archivo;
        _marca = Marca(archivo);
    }

    private static Dictionary<string, CuentaDeDemo> Indexar(IEnumerable<CuentaDeDemo> cuentas) =>
        cuentas.ToDictionary(c => Normalizar(c.Usuario), StringComparer.Ordinal);

    private static (DateTime, long) Marca(string archivo)
    {
        var info = new FileInfo(archivo);
        return info.Exists ? (info.LastWriteTimeUtc, info.Length) : (DateTime.MinValue, -1);
    }

    /// <summary>Vuelve a leer el archivo si cambió. Devuelve si lo releyó. Un archivo a medio escribir se ignora hasta el próximo pedido.</summary>
    public bool Refrescar()
    {
        if (_archivo is null) return false;
        lock (_cerrojo)
        {
            var marca = Marca(_archivo);
            if (marca == _marca) return false;
            try
            {
                _porUsuario = Indexar(LeerCuentas(_archivo));
                _marca = marca;
                return true;
            }
            catch (Exception ex) when (ex is IOException or FormatException or System.Text.Json.JsonException)
            {
                return false;
            }
        }
    }

    public int Cantidad => _porUsuario.Count;

    /// <summary>La cuenta con ese id (el «sub» de los tokens), con lo último del archivo.</summary>
    public CuentaDeDemo? PorId(string id)
    {
        lock (_cerrojo) return _porUsuario.Values.FirstOrDefault(c => c.Id == id);
    }

    /// <summary>
    /// POST /sesion/alta — La cuenta cuyo código de alta vigente es éste, si no venció ni se usó. Al canjear: guarda el
    /// hash de la clave elegida (el mismo PBKDF2), marca el código como usado y anota el ingreso. null = 400 (no dice si
    /// venció, se usó, fue reemplazado o no existe).
    /// </summary>
    public CuentaDeDemo? Canjear(string codigo, string clave, string? equipo, DateTimeOffset ahora, int iteraciones = IteracionesPorDefecto)
    {
        var hash = CodigoDeAlta.Hash(codigo);
        CuentaDeDemo? cuenta;
        lock (_cerrojo)
            cuenta = _porUsuario.Values.FirstOrDefault(c => c.Alta is { Usado: false } a && a.Vence > ahora
                && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(a.Hash), Encoding.ASCII.GetBytes(hash)));
        if (cuenta is null) return null;
        // PBKDF2 fuera del cerrojo: tarda a propósito.
        var claveHasheada = Hashear(clave, iteraciones);
        lock (_cerrojo)
        {
            if (!_porUsuario.TryGetValue(Normalizar(cuenta.Usuario), out var actual) || actual.Alta != cuenta.Alta) return null;
            var canjeada = Anotar(actual with { Clave = claveHasheada, Alta = actual.Alta! with { Usado = true } }, "codigo", equipo, ahora);
            Reemplazar(canjeada);
            return canjeada;
        }
    }

    /// <summary>Anota un ingreso con clave en la traza (forma «clave»).</summary>
    public void AnotarIngreso(CuentaDeDemo cuenta, string? equipo, DateTimeOffset ahora)
    {
        lock (_cerrojo)
            if (_porUsuario.TryGetValue(Normalizar(cuenta.Usuario), out var actual))
                Reemplazar(Anotar(actual, "clave", equipo, ahora));
    }

    /// <summary>La traza guarda los últimos <see cref="IngresosGuardados"/> ingresos de cada cuenta.</summary>
    public const int IngresosGuardados = 50;

    private static CuentaDeDemo Anotar(CuentaDeDemo c, string forma, string? equipo, DateTimeOffset ahora) =>
        c with { Ingresos = c.Ingresos.Append(new IngresoRegistrado(forma, ahora, equipo ?? "")).TakeLast(IngresosGuardados).ToList() };

    private void Reemplazar(CuentaDeDemo cuenta)
    {
        _porUsuario[Normalizar(cuenta.Usuario)] = cuenta;
        if (_archivo is null) return;
        Escribir(_archivo, _porUsuario.Values);
        _marca = Marca(_archivo);
    }

    /// <summary>La cuenta si el usuario existe y la clave coincide; si no, null (sin decir cuál de las dos falló).</summary>
    public CuentaDeDemo? Verificar(string usuario, string clave)
    {
        CuentaDeDemo? cuenta;
        lock (_cerrojo) _porUsuario.TryGetValue(Normalizar(usuario), out cuenta);
        // Una cuenta sin clave (alta pendiente o reseteada) se compara contra el señuelo: cuesta lo mismo y no entra.
        if (cuenta is { Clave: { } guardada })
            return CoincideLaClave(clave, guardada, _minimo) ? cuenta : null;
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

    public static CuentasDelReceptor Leer(string archivo, int iteraciones = IteracionesPorDefecto) => new(archivo, iteraciones);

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
                (string?)n["clave"])
            {
                Generacion = (int?)n["generacion"] ?? 0,
                Alta = n["alta"] is JsonObject a
                    ? new AltaPendiente((string?)a["hash"] ?? "", DateTimeOffset.Parse((string?)a["vence"] ?? "", CultureInfo.InvariantCulture), (bool?)a["usado"] ?? false)
                    : null,
                Revocaciones = (n["revocaciones"] as JsonObject ?? new JsonObject()).ToDictionary(p => p.Key, p => (int?)p.Value ?? 0, StringComparer.Ordinal),
                Ingresos = (n["ingresos"] as JsonArray ?? new JsonArray()).OfType<JsonObject>()
                    .Select(i => new IngresoRegistrado((string?)i["forma"] ?? "", DateTimeOffset.Parse((string?)i["cuando"] ?? "", CultureInfo.InvariantCulture), (string?)i["equipo"] ?? ""))
                    .ToList()
            })
            .ToList();
    }

    /// <summary>
    /// Escribe el archivo entero (a uno temporal y después lo reemplaza, así el receptor en marcha nunca lee uno a
    /// medias). Guarda sólo hashes: ni la clave ni el código en claro.
    /// </summary>
    public static void Escribir(string archivo, IEnumerable<CuentaDeDemo> cuentas)
    {
        var todas = cuentas.Select(c => new JsonObject
        {
            ["usuario"] = c.Usuario, ["id"] = c.Id, ["nombre"] = c.Nombre, ["clave"] = c.Clave, ["generacion"] = c.Generacion,
            ["alta"] = c.Alta is { } a ? new JsonObject { ["hash"] = a.Hash, ["vence"] = a.Vence.ToString("O", CultureInfo.InvariantCulture), ["usado"] = a.Usado } : null,
            ["revocaciones"] = new JsonObject(c.Revocaciones.Select(p => KeyValuePair.Create(p.Key, (JsonNode?)p.Value))),
            ["ingresos"] = new JsonArray(c.Ingresos.Select(i => (JsonNode?)new JsonObject
            {
                ["forma"] = i.Forma, ["cuando"] = i.Cuando.ToString("O", CultureInfo.InvariantCulture), ["equipo"] = i.Equipo
            }).ToArray())
        });
        var carpeta = Path.GetDirectoryName(Path.GetFullPath(archivo));
        if (carpeta is not null) Directory.CreateDirectory(carpeta);
        var temporal = archivo + ".tmp";
        File.WriteAllText(temporal, new JsonObject { ["cuentas"] = new JsonArray(todas.ToArray<JsonNode?>()) }.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");
        // Los hashes no se muestran a otros usuarios del equipo: 600 donde el sistema lo permite.
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(temporal, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        File.Move(temporal, archivo, overwrite: true);
    }

    /// <summary>
    /// «alta-nueva» y «cuenta-reseteo»: un código de alta nuevo para la cuenta (la crea sin clave si no existe). El
    /// anterior deja de servir. Con <paramref name="resetear"/>, además borra la clave y sube la generación: las sesiones
    /// abiertas dejan de servir. Devuelve el código en claro: quien llama lo muestra una sola vez.
    /// </summary>
    public static (CuentaDeDemo Cuenta, string Codigo) NuevoCodigo(string archivo, string usuario, string? nombre, TimeSpan vence, DateTimeOffset ahora, bool resetear)
    {
        if (string.IsNullOrWhiteSpace(usuario)) throw new ArgumentException("Falta el usuario.", nameof(usuario));
        var existentes = LeerCuentas(archivo);
        var anterior = existentes.FirstOrDefault(c => Normalizar(c.Usuario) == Normalizar(usuario));
        if (resetear && anterior is null) throw new ArgumentException($"No hay una cuenta «{usuario}».", nameof(usuario));
        var codigo = CodigoDeAlta.Generar();
        var cuenta = (anterior ?? new CuentaDeDemo(usuario.Trim(), IdNuevo(), nombre, null)) with
        {
            Nombre = nombre ?? anterior?.Nombre,
            Alta = new AltaPendiente(CodigoDeAlta.Hash(codigo), ahora + vence, false)
        };
        if (resetear) cuenta = cuenta with { Clave = null, Generacion = cuenta.Generacion + 1 };
        Escribir(archivo, existentes.Select(c => c == anterior ? cuenta : c).Concat(anterior is null ? [cuenta] : []));
        return (cuenta, codigo);
    }

    /// <summary>«cuenta-revocar»: los tokens que la cuenta tiene en ese equipo dejan de servir. Devuelve la cuenta, o null si no existe.</summary>
    public static CuentaDeDemo? Revocar(string archivo, string usuario, string equipo)
    {
        var existentes = LeerCuentas(archivo);
        var anterior = existentes.FirstOrDefault(c => Normalizar(c.Usuario) == Normalizar(usuario));
        if (anterior is null) return null;
        var revocaciones = new Dictionary<string, int>(anterior.Revocaciones, StringComparer.Ordinal) { [equipo] = anterior.RevocacionesDe(equipo) + 1 };
        var cuenta = anterior with { Revocaciones = revocaciones };
        Escribir(archivo, existentes.Select(c => c == anterior ? cuenta : c));
        return cuenta;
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
        var cuenta = (anterior ?? new CuentaDeDemo(usuario.Trim(), IdNuevo(), nombre, null)) with
        {
            Nombre = nombre ?? anterior?.Nombre,
            Clave = Hashear(clave, iteraciones)
        };
        Escribir(archivo, existentes.Where(c => c != anterior).Append(cuenta));
        return (cuenta, clave);
    }
}
