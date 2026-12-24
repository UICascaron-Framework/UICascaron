using System.Text.Json;
using System.Text.Json.Nodes;
using UICascaron.Core.Update;

namespace UICascaron.Receptor;

/// <summary>
/// ADR-0005 en borrador — La configuración en dos capas, del lado del receptor de la demo:
///   GET  /referencias/configuracion?instalacion=…[&amp;cuenta=…] → {version, vacia, ajustes, volverASugerido?, eleccionesDeLaCuenta?}
///   POST /referencias/configuracion/acuse                       → guarda el acuse del equipo (K2-12)
///   GET  /referencias/configuracion/equipos                     → la vista por equipo y por clave (Panel-Y-Eventos §2.4)
/// La ruta literal le gana a GET /referencias/{conjunto} por la precedencia de rutas de ASP.NET Core.
/// La carpeta (--configuracion) tiene todos.json y un {instalacion}.json por equipo: la excepción de un equipo va primera
/// en el orden, y un fijo de cualquier nivel le gana a un sugerido (K2-1 y K2-16).
/// La versión se lleva por equipo (K2-4: el teléfono rechaza toda versión menor que la aplicada): el receptor guarda la
/// huella de la configuración efectiva de cada equipo y su número, y sube el número cuando la huella cambia, también
/// cuando se borra la excepción del equipo. La época es la del receptor: nace con sus datos (los segundos del reloj en
/// ese momento) y queda guardada, así que si se borran los datos la época nueva es mayor y el equipo no queda trabado.
/// Las elecciones de una cuenta se guardan cuando el acuse las trae (la app las sube sólo con eleccionesEnElServidor,
/// K2-22) y se devuelven en la configuración de otro equipo de esa cuenta.
/// </summary>
public static class RecepcionDeConfiguracion
{
    public static void Mapear(WebApplication app, string carpetaDeConfiguracion, string carpetaDeDatos, IReloj reloj, bool conAutenticacion)
    {
        var estado = Path.Combine(carpetaDeDatos, "configuracion");
        string Archivo(string sub, string id) => Path.Combine(estado, sub, Seguro(id) + ".json");
        long Epoca()
        {
            var ruta = Path.Combine(estado, "epoca.json");
            if (Leer(ruta)?["epoca"]?.GetValue<long>() is long guardada) return guardada;
            var nueva = reloj.Ahora.ToUnixTimeSeconds();
            Escribir(ruta, new JsonObject { ["epoca"] = nueva });
            return nueva;
        }

        var bajada = app.MapGet("/referencias/configuracion", (string instalacion, string? cuenta) =>
        {
            var capa = Resolver(carpetaDeConfiguracion, instalacion);
            lock (Cerrojo)
            {
                // La huella se toma antes de sumar las elecciones de la cuenta: sólo cuenta lo que define el administrador.
                var equipo = Leer(Archivo("equipos", instalacion)) as JsonObject ?? [];
                var huella = Huella(capa);
                var numero = equipo["numero"]?.GetValue<long>() ?? 0;
                if (equipo["huella"]?.GetValue<string>() != huella) numero++;
                capa["version"] = new JsonObject { ["epoca"] = Epoca(), ["numero"] = numero };
                equipo["instalacion"] = instalacion;
                equipo["ultimoContacto"] = reloj.Ahora.ToString("O");
                equipo["huella"] = huella;
                equipo["numero"] = numero;
                equipo["entregada"] = capa["version"]!.DeepClone();
                equipo["ajustes"] = capa["ajustes"]!.DeepClone();
                Escribir(Archivo("equipos", instalacion), equipo);
            }
            if (cuenta is not null && Leer(Archivo("cuentas", cuenta)) is JsonObject elecciones && elecciones["elecciones"] is JsonArray lista)
                capa["eleccionesDeLaCuenta"] = lista.DeepClone();
            return Results.Text(capa.ToJsonString(), "application/json");
        });

        var acuses = app.MapPost("/referencias/configuracion/acuse", async (HttpRequest pedido) =>
        {
            var acuse = await JsonNode.ParseAsync(pedido.Body) as JsonObject;
            if (acuse?["instalacion"]?.GetValue<string>() is not { Length: > 0 } instalacion || acuse["version"] is not JsonObject)
                return Results.BadRequest(new { error = "El acuse necesita instalacion y version." });
            lock (Cerrojo)
            {
                var equipo = Leer(Archivo("equipos", instalacion)) as JsonObject ?? new JsonObject { ["instalacion"] = instalacion };
                equipo["acuse"] = acuse.DeepClone();
                equipo["ultimoContacto"] = reloj.Ahora.ToString("O");
                Escribir(Archivo("equipos", instalacion), equipo);
            }
            if (acuse["cuenta"]?.GetValue<string>() is { } cuenta && acuse["elecciones"] is JsonArray elecciones)
                Escribir(Archivo("cuentas", cuenta), new JsonObject { ["elecciones"] = elecciones.DeepClone() });
            return Results.NoContent();
        });

        var vista = app.MapGet("/referencias/configuracion/equipos", () =>
        {
            var carpeta = Path.Combine(estado, "equipos");
            var filas = new JsonArray();
            foreach (var f in (Directory.Exists(carpeta) ? Directory.GetFiles(carpeta, "*.json") : []).Order())
                if (Leer(f) is JsonObject e) filas.Add(Vista(e));
            return Results.Text(filas.ToJsonString(), "application/json");
        });
        if (conAutenticacion)
            foreach (var ruta in new[] { bajada, acuses, vista }) ruta.RequireAuthorization(AutenticacionDelReceptor.Politica);
    }

    /// <summary>Panel-Y-Eventos §2.4 — Una fila por clave con Aplicado, Pendiente, Rechazado o No rige, y «sin contacto desde».</summary>
    private static JsonObject Vista(JsonObject e)
    {
        var entregada = e["entregada"]?.ToJsonString();
        var acuse = e["acuse"] as JsonObject;
        var mismaVersion = acuse is not null && acuse["version"]?.ToJsonString() == entregada;
        var noRigen = new HashSet<string>(
            ((acuse?["clavesQueNoRigen"] as JsonArray) ?? []).Concat((acuse?["clavesDesconocidas"] as JsonArray) ?? [])
            .Select(n => n!.GetValue<string>()));
        var estadoGeneral = !mismaVersion ? "Pendiente" : acuse!["estado"]?.GetValue<string>() == "rechazada" ? "Rechazado" : "Aplicado";
        var filas = new JsonArray();
        foreach (var a in (e["ajustes"] as JsonArray ?? []).OfType<JsonObject>())
        {
            var clave = a["clave"]!.GetValue<string>();
            filas.Add(new JsonObject
            {
                ["clave"] = clave, ["valor"] = a["valor"]?.DeepClone(), ["modo"] = a["modo"]?.DeepClone(), ["motivo"] = a["motivo"]?.DeepClone(),
                ["estado"] = estadoGeneral == "Aplicado" && noRigen.Contains(clave) ? "No rige" : estadoGeneral,
            });
        }
        return new JsonObject
        {
            ["instalacion"] = e["instalacion"]?.DeepClone(), ["estado"] = estadoGeneral, ["motivo"] = acuse?["motivo"]?.DeepClone(),
            ["entregada"] = e["entregada"]?.DeepClone(), ["acusada"] = acuse?["version"]?.DeepClone(),
            ["sinContactoDesde"] = e["ultimoContacto"]?.DeepClone(), ["ajustes"] = filas,
        };
    }

    /// <summary>K2-1 y K2-16 — Resuelve entre la excepción del equipo y todos.json.</summary>
    public static JsonObject Resolver(string carpeta, string instalacion)
    {
        var capas = new[] { Path.Combine(carpeta, Seguro(instalacion) + ".json"), Path.Combine(carpeta, "todos.json") }
            .Select(Leer).OfType<JsonObject>().ToList();
        var ajustes = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        foreach (var a in capas.SelectMany(c => (c["ajustes"] as JsonArray ?? []).OfType<JsonObject>()))
        {
            var clave = a["clave"]?.GetValue<string>() ?? "";
            var esFijo = a["modo"]?.GetValue<string>() == "fijo";
            if (!ajustes.TryGetValue(clave, out var previo) || (esFijo && previo["modo"]?.GetValue<string>() != "fijo"))
                ajustes[clave] = (JsonObject)a.DeepClone();
        }
        var volver = new JsonArray([.. capas.SelectMany(c => (c["volverASugerido"] as JsonArray ?? []).Select(v => v!.DeepClone()))]);
        // La versión no sale de los archivos: la pone Mapear con la época del receptor y el número del equipo.
        var capa = new JsonObject
        {
            ["vacia"] = ajustes.Count == 0,
            ["ajustes"] = new JsonArray([.. ajustes.Values.Cast<JsonNode>()]),
        };
        if (volver.Count > 0) capa["volverASugerido"] = volver;
        return capa;
    }

    private static readonly object Cerrojo = new();

    /// <summary>La huella de la configuración efectiva: sha256 de los ajustes resueltos y de los «volver a lo sugerido».</summary>
    private static string Huella(JsonObject capa) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(
            (capa["ajustes"]?.ToJsonString() ?? "") + "|" + (capa["volverASugerido"]?.ToJsonString() ?? ""))));

    private static string Seguro(string id) => string.Concat(id.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.' ? c : '_'));

    private static JsonNode? Leer(string ruta) => File.Exists(ruta) ? JsonNode.Parse(File.ReadAllText(ruta)) : null;

    private static void Escribir(string ruta, JsonNode nodo)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(ruta)!);
        File.WriteAllText(ruta, nodo.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }
}
