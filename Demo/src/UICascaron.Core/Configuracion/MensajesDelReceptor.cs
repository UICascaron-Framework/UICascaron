using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace UICascaron.Core.Configuracion;

/// <summary>
/// ADR-0005 en borrador, K2-4 y K2-12 — La forma en el cable de la bajada de la configuración
/// (<c>GET /referencias/configuracion</c>) y del acuse (<c>POST /referencias/configuracion/acuse</c>). Vive en el núcleo
/// para probarla sin MAUI; el cascarón sólo transporta.
/// </summary>
/// <remarks>
/// Bajada: <c>{version: {epoca, numero}, vacia, ajustes: [{clave, valor, modo: "fijo"|"sugerido", motivo?}],
/// volverASugerido?: [{id, clave}], eleccionesDeLaCuenta?: [{clave, valor, fecha}]}</c>.
/// </remarks>
public static class MensajesDelReceptor
{
    /// <summary>Lee la respuesta del receptor. Un ajuste con un modo que no se conoce se descarta (el servidor no tiene otros).</summary>
    /// <exception cref="FormatException">Si falta la versión o no es un objeto.</exception>
    public static CapaDelAdministrador LeerCapa(JsonElement raiz)
    {
        if (raiz.ValueKind != JsonValueKind.Object || !raiz.TryGetProperty("version", out var v) || v.ValueKind != JsonValueKind.Object)
            throw new FormatException("La configuración no trae la versión.");
        var version = new VersionDeConfiguracion(v.GetProperty("epoca").GetInt64(), v.GetProperty("numero").GetInt64());

        var ajustes = new List<AjusteDelAdministrador>();
        foreach (var a in Lista(raiz, "ajustes"))
        {
            var modo = Texto(a, "modo") switch { "fijo" => ModoDelAdministrador.Fijo, "sugerido" => ModoDelAdministrador.Sugerido, _ => (ModoDelAdministrador?)null };
            if (modo is null || Texto(a, "clave") is not { } clave || !a.TryGetProperty("valor", out var valor)) continue;
            ajustes.Add(new(clave, valor.Clone(), modo.Value, Texto(a, "motivo")));
        }

        var volver = Lista(raiz, "volverASugerido")
            .Where(p => Texto(p, "id") is not null && Texto(p, "clave") is not null)
            .Select(p => new PedidoVolverASugerido(Texto(p, "id")!, Texto(p, "clave")!)).ToList();
        var elecciones = Lista(raiz, "eleccionesDeLaCuenta")
            .Where(e => Texto(e, "clave") is not null && e.TryGetProperty("valor", out _) && Texto(e, "fecha") is not null)
            .Select(e => new EleccionDelUsuario(Texto(e, "clave")!, e.GetProperty("valor").Clone(),
                DateTimeOffset.Parse(Texto(e, "fecha")!, CultureInfo.InvariantCulture))).ToList();

        return new(version, ajustes,
            raiz.TryGetProperty("vacia", out var vacia) && vacia.ValueKind == JsonValueKind.True,
            volver.Count > 0 ? volver : null,
            raiz.TryGetProperty("eleccionesDeLaCuenta", out _) ? elecciones : null);
    }

    /// <summary>Arma el cuerpo del acuse que sube el cascarón (K2-12). La cuenta va sólo si hay sesión.</summary>
    public static JsonObject EscribirAcuse(AcuseDeConfiguracion acuse, string instalacion, string? cuenta)
    {
        var o = new JsonObject
        {
            ["instalacion"] = instalacion,
            ["version"] = new JsonObject { ["epoca"] = acuse.Version.Epoca, ["numero"] = acuse.Version.Numero },
            ["estado"] = acuse.Estado == EstadoDeAcuse.Aplicada ? "aplicada" : "rechazada",
            ["clavesDesconocidas"] = Arreglo(acuse.ClavesDesconocidas),
            ["clavesQueNoRigen"] = Arreglo(acuse.ClavesQueNoRigen),
            ["volverASugeridoAplicados"] = Arreglo(acuse.VolverASugeridoAplicados),
            ["volverASugeridoIgnorados"] = Arreglo(acuse.VolverASugeridoIgnorados),
        };
        if (cuenta is not null) o["cuenta"] = cuenta;
        if (acuse.Motivo is not null) o["motivo"] = acuse.Motivo;
        if (acuse.Elecciones is not null)
            o["elecciones"] = new JsonArray([.. acuse.Elecciones.Select(e => (JsonNode)new JsonObject
            {
                ["clave"] = e.Clave,
                ["valor"] = JsonNode.Parse(e.Valor.GetRawText()),
                ["fecha"] = e.Fecha.ToString("O", CultureInfo.InvariantCulture),
            })]);
        return o;
    }

    private static JsonArray Arreglo(IEnumerable<string> textos) => new([.. textos.Select(t => (JsonNode)JsonValue.Create(t)!)]);

    private static IEnumerable<JsonElement> Lista(JsonElement o, string nombre) =>
        o.TryGetProperty(nombre, out var l) && l.ValueKind == JsonValueKind.Array ? l.EnumerateArray() : [];

    private static string? Texto(JsonElement o, string nombre) =>
        o.TryGetProperty(nombre, out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
}
