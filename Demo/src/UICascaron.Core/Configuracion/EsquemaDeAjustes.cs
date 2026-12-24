using System.Reflection;
using System.Text.Json;
using UICascaron.Core.Contracts;

namespace UICascaron.Core.Configuracion;

/// <summary>El tipo de un ajuste del esquema (ADR-0005 en borrador, K2-5).</summary>
public enum TipoDeAjuste { Bool, Opcion, Entero, Texto }

/// <summary>
/// ADR-0005 en borrador, K2-5 — Un ajuste del esquema de la app. La clave es estable: no se renombra; se retira con
/// <paramref name="VersionDeRetiro"/> y se da de alta otra. <paramref name="Fijable"/> = el administrador puede
/// fijarlo; <paramref name="Libre"/> = nunca se niega, ni con la configuración cerrada (respuesta 9 del PO).
/// Las versiones son de la app: la clave rige desde el alta (inclusive) hasta el retiro (exclusive).
/// </summary>
public sealed record DefinicionDeAjuste(
    string Clave,
    TipoDeAjuste Tipo,
    IReadOnlyList<string> Opciones,
    JsonElement Defecto,
    bool Fijable,
    bool Libre,
    VersionSemantica? VersionDeAlta,
    VersionSemantica? VersionDeRetiro)
{
    /// <summary>¿El valor es del tipo del ajuste (y, si es opción, una de las opciones)?</summary>
    public bool Admite(JsonElement valor) => Tipo switch
    {
        TipoDeAjuste.Bool => valor.ValueKind is JsonValueKind.True or JsonValueKind.False,
        TipoDeAjuste.Opcion => valor.ValueKind == JsonValueKind.String && Opciones.Contains(valor.GetString()!, StringComparer.Ordinal),
        TipoDeAjuste.Entero => valor.ValueKind == JsonValueKind.Number && valor.TryGetInt64(out _),
        TipoDeAjuste.Texto => valor.ValueKind == JsonValueKind.String,
        _ => false
    };

    /// <summary>¿La clave rige en esta versión de la app? (alta ≤ app &lt; retiro).</summary>
    public bool RigeEn(VersionSemantica versionDeLaApp) =>
        (VersionDeAlta is null || VersionDeAlta.CompareTo(versionDeLaApp) <= 0) &&
        (VersionDeRetiro is null || versionDeLaApp.CompareTo(VersionDeRetiro) < 0);
}

/// <summary>El esquema no se pudo leer o no es válido. Lleva todos los problemas, uno por línea.</summary>
public sealed class EsquemaDeAjustesInvalidoException(IReadOnlyList<string> problemas)
    : Exception("Esquema de ajustes inválido: " + string.Join("; ", problemas))
{
    public IReadOnlyList<string> Problemas { get; } = problemas;
}

/// <summary>
/// ADR-0005 en borrador, K2-5 — El esquema de ajustes de UNA app, que vive en el contenedor (archivo JSON de la app):
/// las claves que la app conoce, más dos piezas por app. <see cref="VolverASugerido"/> enciende la pieza 2.2 de la
/// segunda parte; <see cref="EleccionesEnElServidor"/>, la subida de las elecciones de la cuenta (respuesta 8 del PO,
/// K2-22). Sólo cuentan las claves que rigen en la versión de la app con que se leyó: una retirada o todavía no dada
/// de alta es, para la resolución, una clave que el esquema no conoce.
/// </summary>
public sealed class EsquemaDeAjustes
{
    /// <summary>Respuesta 9 del PO — El acceso a la configuración: sólo lo pone el administrador.</summary>
    public const string ClaveDeAcceso = "config.acceso";

    public const string AccesoAbierta = "abierta";
    public const string AccesoCerrada = "cerrada";

    private readonly Dictionary<string, DefinicionDeAjuste> _vigentes;

    private EsquemaDeAjustes(IReadOnlyList<DefinicionDeAjuste> todas, bool volverASugerido, bool eleccionesEnElServidor, VersionSemantica versionDeLaApp)
    {
        Todas = todas;
        VolverASugerido = volverASugerido;
        EleccionesEnElServidor = eleccionesEnElServidor;
        _vigentes = todas.Where(d => d.RigeEn(versionDeLaApp)).ToDictionary(d => d.Clave, StringComparer.Ordinal);
    }

    /// <summary>Todas las claves del archivo, también las retiradas.</summary>
    public IReadOnlyList<DefinicionDeAjuste> Todas { get; }

    /// <summary>Las claves que rigen en esta versión de la app, en el orden del archivo.</summary>
    public IEnumerable<DefinicionDeAjuste> Vigentes => Todas.Where(d => _vigentes.ContainsKey(d.Clave));

    public bool VolverASugerido { get; }
    public bool EleccionesEnElServidor { get; }

    /// <summary>La definición vigente de la clave, o null si el esquema no la conoce o ya la retiró.</summary>
    public DefinicionDeAjuste? Buscar(string clave) => _vigentes.GetValueOrDefault(clave);

    /// <summary>Lee y valida el esquema. Falla con todos los problemas juntos.</summary>
    public static EsquemaDeAjustes Leer(string json, VersionSemantica versionDeLaApp)
    {
        var problemas = new List<string>();
        JsonElement raiz;
        try { raiz = JsonDocument.Parse(json).RootElement.Clone(); }
        catch (JsonException e) { throw new EsquemaDeAjustesInvalidoException([$"JSON inválido: {e.Message}"]); }

        bool Pieza(string nombre)
        {
            if (raiz.TryGetProperty(nombre, out var p) && p.ValueKind is JsonValueKind.True or JsonValueKind.False) return p.GetBoolean();
            problemas.Add($"falta la pieza «{nombre}» (bool)");
            return false;
        }

        var volver = Pieza("volverASugerido");
        var elecciones = Pieza("eleccionesEnElServidor");
        var definiciones = new List<DefinicionDeAjuste>();
        if (!raiz.TryGetProperty("ajustes", out var ajustes) || ajustes.ValueKind != JsonValueKind.Array)
            problemas.Add("falta «ajustes» (lista)");
        else
            foreach (var a in ajustes.EnumerateArray())
                if (LeerDefinicion(a, problemas) is { } d)
                {
                    if (definiciones.Any(x => x.Clave == d.Clave)) problemas.Add($"«{d.Clave}»: clave repetida");
                    else definiciones.Add(d);
                }

        if (problemas.Count > 0) throw new EsquemaDeAjustesInvalidoException(problemas);
        return new EsquemaDeAjustes(definiciones, volver, elecciones, versionDeLaApp);
    }

    /// <summary>El esquema de la demo (recurso incrustado ajustes.demo.json).</summary>
    public static EsquemaDeAjustes Demo(VersionSemantica versionDeLaApp)
    {
        using var flujo = typeof(EsquemaDeAjustes).Assembly.GetManifestResourceStream("UICascaron.Core.Configuracion.ajustes.demo.json")
            ?? throw new InvalidOperationException("Falta el recurso ajustes.demo.json.");
        using var lector = new StreamReader(flujo);
        return Leer(lector.ReadToEnd(), versionDeLaApp);
    }

    private static DefinicionDeAjuste? LeerDefinicion(JsonElement a, List<string> problemas)
    {
        string? Texto(string n) => a.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        bool Bandera(string n) => a.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.True;

        var clave = Texto("clave");
        if (string.IsNullOrWhiteSpace(clave)) { problemas.Add("un ajuste sin «clave»"); return null; }
        if (!Enum.TryParse<TipoDeAjuste>(Texto("tipo"), ignoreCase: true, out var tipo) || int.TryParse(Texto("tipo"), out _))
        { problemas.Add($"«{clave}»: «tipo» tiene que ser bool, opcion, entero o texto"); return null; }

        var opciones = a.TryGetProperty("opciones", out var o) && o.ValueKind == JsonValueKind.Array
            ? o.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToList()
            : [];
        if (tipo == TipoDeAjuste.Opcion && opciones.Count == 0) problemas.Add($"«{clave}»: una opción necesita «opciones»");
        if (tipo != TipoDeAjuste.Opcion && opciones.Count > 0) problemas.Add($"«{clave}»: «opciones» sólo va con tipo opcion");

        VersionSemantica? Version(string n)
        {
            var t = Texto(n);
            if (t is null) return null;
            if (VersionSemantica.TryParse(t, out var v)) return v;
            problemas.Add($"«{clave}»: «{n}» no es una versión");
            return null;
        }

        var libre = Bandera("libre");
        var fijable = Bandera("fijable");
        if (libre && fijable) problemas.Add($"«{clave}»: una clave libre no puede ser fijable (respuesta 9 del PO)");

        var d = new DefinicionDeAjuste(clave, tipo, opciones, default, fijable, libre, Version("versionDeAlta"), Version("versionDeRetiro"));
        if (!a.TryGetProperty("defecto", out var defecto)) problemas.Add($"«{clave}»: falta «defecto»");
        else if (!d.Admite(defecto)) problemas.Add($"«{clave}»: el «defecto» no es del tipo o no es una de las opciones");
        else d = d with { Defecto = defecto.Clone() };
        return d;
    }
}
