using System.Text.Json;
using System.Text.RegularExpressions;
using UICascaron.Core.Contracts;
using UICascaron.Core.Red;
using UICascaron.Core.Update;

namespace UICascaron.Receptor;

/// <summary>
/// T1-6, §6.6 del plan — Las acciones de la app y los datos de referencia, del lado del servidor de prueba:
///
///   GET  /referencias/{conjunto}   → { version, datos } desde {carpeta de referencias}/{conjunto}.json (404 si no está)
///   POST /acciones/{accion}        ← EnvioDeAccion; idempotente por claveIdempotencia (201 nueva, 200 repetida)
///   GET  /acciones                 → lo recibido, para ver qué llegó y con qué versiones
///
/// Con las versiones de referencia que trae el envío, el servidor decide (faltante 3): este doble de prueba acepta
/// siempre, y si la acción se tomó con un conjunto más viejo que el vigente acá, lo anota como observación. Un
/// servidor real puede aceptar, aceptar con observación o rechazar (422, carta muerta en el teléfono).
/// </summary>
internal static partial class RecepcionDeAcciones
{
    public static void Mapear(WebApplication app, string carpetaDeReferencias, string carpetaDeDatos, IReloj reloj, bool conAutenticacion)
    {
        var almacen = new AlmacenDeAcciones(carpetaDeDatos);

        var referencias = app.MapGet("/referencias/{conjunto}", (string conjunto) =>
        {
            if (!IdValido().IsMatch(conjunto)) return Results.Json(new { status = 400, detalle = "id de conjunto inválido" }, statusCode: 400);
            var archivo = Path.Combine(carpetaDeReferencias, conjunto + ".json");
            return File.Exists(archivo)
                ? Results.Text(File.ReadAllText(archivo), "application/json")
                : Results.Json(new { status = 404, detalle = $"no hay conjunto «{conjunto}»" }, statusCode: 404);
        });

        var recepcion = app.MapPost("/acciones/{accion}", async (string accion, HttpContext http, ILogger<Program> log) =>
        {
            EnvioDeAccion? envio;
            try
            {
                envio = await JsonSerializer.DeserializeAsync<EnvioDeAccion>(http.Request.Body, JsonDelContrato.Opciones);
            }
            catch (JsonException e)
            {
                return Results.Json(new { status = 400, detalle = $"el cuerpo no es un envío de acción: {e.Message}" }, statusCode: 400);
            }
            if (envio is null || string.IsNullOrWhiteSpace(envio.ClaveIdempotencia) || envio.Accion != accion)
                return Results.Json(new { status = 400, detalle = "falta claveIdempotencia o la acción no coincide con la ruta" }, statusCode: 400);

            var dueno = http.User.FindFirst("sub")?.Value;
            var observacion = Observar(envio, carpetaDeReferencias);
            var (nueva, recibida) = almacen.Recibir(envio, dueno, observacion, reloj.Ahora);
            // Corrector E03, como POST /respuestas: una clave de otra identidad es 403 y la misma clave con otro cuerpo,
            // 428. Sólo un reenvío idéntico del mismo dueño es «repetida» (200), y nunca se devuelve lo de otro.
            if (!nueva && recibida.Dueno != dueno)
                return Results.Json(new { status = 403, detalle = "la clave pertenece a otra identidad" }, statusCode: 403);
            if (!nueva && !MismoEnvio(recibida.Envio, envio))
                return Results.Json(new { status = 428, detalle = "la clave ya se usó con otro envío" }, statusCode: 428);
            log.LogInformation("acción {Accion} {Clave} {Estado} (referencias: {Versiones}){Observacion}", accion, envio.ClaveIdempotencia,
                nueva ? "nueva" : "repetida", string.Join(", ", envio.VersionesDeReferencia.Select(kv => $"{kv.Key} v{kv.Value}")),
                observacion is null ? "" : " — " + observacion);
            return Results.Json(recibida, JsonDelContrato.Opciones, statusCode: nueva ? 201 : 200);
        });

        // Con autenticación, cada identidad ve sólo lo suyo (corrector E03).
        var listado = app.MapGet("/acciones", (HttpContext http) =>
        {
            var sub = http.User.FindFirst("sub")?.Value;
            var todas = almacen.Todas();
            return Results.Json(conAutenticacion ? [.. todas.Where(a => a.Dueno == sub)] : todas, JsonDelContrato.Opciones);
        });

        if (conAutenticacion)
        {
            referencias.RequireAuthorization(AutenticacionDelReceptor.Politica);
            recepcion.RequireAuthorization(AutenticacionDelReceptor.Politica);
            listado.RequireAuthorization(AutenticacionDelReceptor.Politica);
        }
    }

    private static bool MismoEnvio(EnvioDeAccion a, EnvioDeAccion b) =>
        JsonDelContrato.Escribir(a) == JsonDelContrato.Escribir(b);

    /// <summary>
    /// Si alguna versión de referencia del envío es más vieja que la vigente acá, lo dice. Compara con la vigente al
    /// LLEGAR, no al tomarse: una acción tomada sin red con el plan vigente y enviada después de una actualización
    /// también queda observada. Un servidor real compararía con la versión que regía al tomarla.
    /// </summary>
    private static string? Observar(EnvioDeAccion envio, string carpetaDeReferencias)
    {
        var viejas = new List<string>();
        foreach (var (conjunto, version) in envio.VersionesDeReferencia)
        {
            var archivo = Path.Combine(carpetaDeReferencias, conjunto + ".json");
            if (!IdValido().IsMatch(conjunto) || !File.Exists(archivo)) continue;
            var vigente = JsonDelContrato.Leer<ConjuntoDelServidor>(File.ReadAllText(archivo)).Version;
            if (version < vigente) viejas.Add($"{conjunto} v{version} (vigente v{vigente})");
        }
        return viejas.Count == 0 ? null : "tomada con datos viejos: " + string.Join(", ", viejas);
    }

    [GeneratedRegex("^[a-z0-9][a-z0-9._-]{0,63}$")]
    private static partial Regex IdValido();
}

/// <summary>Lo que el receptor guarda de cada acción.</summary>
public sealed record AccionRecibida(string Clave, string Accion, string? Dueno, DateTimeOffset RecibidaEn, string? Observacion, EnvioDeAccion Envio);

internal sealed class AlmacenDeAcciones
{
    private readonly object _candado = new();
    private readonly string _archivo;
    private readonly Dictionary<string, AccionRecibida> _acciones;

    public AlmacenDeAcciones(string carpeta)
    {
        Directory.CreateDirectory(carpeta);
        _archivo = Path.Combine(carpeta, "acciones.json");
        _acciones = File.Exists(_archivo)
            ? JsonDelContrato.Leer<List<AccionRecibida>>(File.ReadAllText(_archivo)).ToDictionary(a => a.Clave)
            : [];
    }

    /// <summary>Idempotente: la misma clave devuelve lo que se guardó la primera vez.</summary>
    public (bool Nueva, AccionRecibida Recibida) Recibir(EnvioDeAccion envio, string? dueno, string? observacion, DateTimeOffset ahora)
    {
        lock (_candado)
        {
            if (_acciones.TryGetValue(envio.ClaveIdempotencia, out var ya)) return (false, ya);
            var nueva = new AccionRecibida(envio.ClaveIdempotencia, envio.Accion, dueno, ahora, observacion, envio);
            _acciones[nueva.Clave] = nueva;
            var temporal = _archivo + ".tmp";
            File.WriteAllText(temporal, JsonDelContrato.Escribir(_acciones.Values.OrderBy(a => a.RecibidaEn).ToList()));
            File.Move(temporal, _archivo, overwrite: true);
            return (true, nueva);
        }
    }

    public IReadOnlyList<AccionRecibida> Todas()
    {
        lock (_candado) return [.. _acciones.Values.OrderBy(a => a.RecibidaEn)];
    }
}
