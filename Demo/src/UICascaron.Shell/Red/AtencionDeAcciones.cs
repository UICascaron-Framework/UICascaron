using System.Text.Json;
using UICascaron.Core.Auth;
using UICascaron.Core.Contracts;
using UICascaron.Core.Outbox;
using UICascaron.Core.Red;
using UICascaron.Shell.Data;
using UICascaron.Shell.Hosting;
using UICascaron.Shell.Sync;

namespace UICascaron.Shell.Red;

/// <summary>
/// T1-6, §6.6 del plan — Los métodos del puente de las acciones de la app y de los datos de referencia:
/// acciones.ejecutar, referencias.actualizar y referencias.get. El despachador ya evaluó la acción con la guardia
/// antes de llegar acá: lo que llega está permitido.
/// </summary>
public sealed class AtencionDeAcciones(
    IDb db,
    IGuardiaDeAcciones guardia,
    AlmacenDeReferencias referencias,
    ClienteDelReceptor receptor,
    SincronizadorDelOutbox sincronizador,
    ContenidoActivo contenido,
    ISesionDelUsuario sesion)
{
    public static readonly IReadOnlySet<string> Metodos = new HashSet<string>(StringComparer.Ordinal)
    {
        AccionesDelFramework.MetodoEjecutar, "referencias.actualizar", "referencias.get"
    };

    public static bool Atiende(string metodo) => Metodos.Contains(metodo);

    public Task<object> ResolverAsync(string metodo, JsonElement p, CancellationToken ct) => metodo switch
    {
        AccionesDelFramework.MetodoEjecutar => EjecutarAsync(p, ct),
        "referencias.actualizar" => ActualizarReferenciaAsync(Texto(p, "conjunto"), ct),
        "referencias.get" => ObtenerReferenciaAsync(Texto(p, "conjunto"), ct),
        _ => throw new InvalidOperationException($"AtencionDeAcciones no atiende «{metodo}».")
    };

    /// <summary>
    /// Encolable y EncolableConDatosVigentes: documento y fila del outbox en UNA transacción (P5), y el sincronizador
    /// la manda cuando haya red y sesión. SoloEnLinea y SoloWiFi: se manda ya; el documento se guarda sólo si el
    /// servidor la acepta. SoloLocal: sólo se guarda. En todos los casos lo enviado lleva las versiones de los datos de
    /// referencia que la acción declara (faltante 3).
    ///
    /// La clave de idempotencia es de cada EJECUCIÓN, no del documento: dos acciones sobre la misma acta (alta y
    /// anulación) son dos filas. Si el contenido no la manda, la genera el cascarón y la devuelve. Para reintentar una
    /// SoloEnLinea que no se pudo confirmar (el servidor pudo haberla recibido), el contenido manda la misma clave y el
    /// servidor responde «repetida» sin duplicar.
    /// </summary>
    private async Task<object> EjecutarAsync(JsonElement p, CancellationToken ct)
    {
        var id = Texto(p, "accion");
        var coleccion = Texto(p, "coleccion");
        var idDelDocumento = Texto(p, "id");
        var clave = p.TryGetProperty("claveIdempotencia", out var c) && c.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(c.GetString())
            ? c.GetString()!
            : Guid.NewGuid().ToString();
        var datos = p.GetProperty("datos");
        if (AlmacenDeReferencias.EsReservada(coleccion))
            throw new ArgumentException($"La colección «{coleccion}» es del cascarón.");

        var accion = guardia.Politica.Buscar(id) ?? throw new KeyNotFoundException($"La acción «{id}» no está declarada.");
        var versiones = await VersionesAsync(accion, ct);
        var envio = new EnvioDeAccion(id, coleccion, idDelDocumento, clave, contenido.Version?.ToString() ?? "", versiones, datos);
        var payload = JsonDelContrato.Escribir(envio);
        var documento = new FilaDeDocumento { Coleccion = coleccion, Id = idDelDocumento, VersionDeForma = 1, Json = datos.GetRawText() };

        switch (accion.Clase)
        {
            case ClaseDeAccion.SoloLocal:
                await db.GuardarDocumentoAsync(coleccion, idDelDocumento, 1, documento.Json, null, ct);
                return new { resultado = new ResultadoDeAccion(id, clave, false, true, versiones) };

            case ClaseDeAccion.Encolable:
            case ClaseDeAccion.EncolableConDatosVigentes:
            {
                var fila = new FilaDeOutbox
                {
                    ClaveIdempotencia = clave,
                    Dueno = await sesion.ObtenerDuenoAsync(),   // P4
                    Accion = ClienteDelReceptor.PrefijoDeAccion + id,
                    Entidad = $"{coleccion}/{idDelDocumento}",   // P5: el orden es por documento
                    VersionPayload = 1,
                    VersionContenido = envio.VersionContenido,
                    Payload = payload,
                    Estado = EstadoDeFila.Pendiente
                };
                var encolada = await db.GuardarYEncolarAsync(documento, fila, ct);
                Bitacora.Log($"acciones: {id} {(encolada ? "encolada" : "ya estaba")} {clave} ({Versiones(versiones)})");
                if (!encolada)
                    return new { resultado = new ResultadoDeAccion(id, clave, false, false, versiones, "Ya había un envío con esa clave: no se encoló otra vez") };
                sincronizador.Despertar();
                await guardia.RefrescarAsync();   // un «terminé» no puede pasar con esta fila recién encolada
                return new { resultado = new ResultadoDeAccion(id, clave, true, false, versiones) };
            }

            default:   // SoloEnLinea y SoloWiFi: ahora, o nada
            {
                var token = await sesion.ObtenerAccessTokenAsync(ct);
                var transitoria = new FilaDeOutbox { ClaveIdempotencia = clave, Accion = ClienteDelReceptor.PrefijoDeAccion + id, Payload = payload };
                var (resultado, detalle) = await receptor.EnviarAsync(transitoria, token, ct);
                Bitacora.Log($"acciones: {id} {clave} → {resultado} ({detalle}; {Versiones(versiones)})");
                if (resultado != ResultadoDeEnvio.Aceptada)
                    return new { resultado = new ResultadoDeAccion(id, clave, false, false, versiones,
                        resultado == ResultadoDeEnvio.Rechazada ? "El servidor la rechazó: " + detalle : "No se pudo enviar: " + detalle) };
                await db.GuardarDocumentoAsync(coleccion, idDelDocumento, 1, documento.Json, null, ct);
                return new { resultado = new ResultadoDeAccion(id, clave, false, true, versiones) };
            }
        }
    }

    private async Task<object> ActualizarReferenciaAsync(string conjunto, CancellationToken ct)
    {
        var token = await sesion.ObtenerAccessTokenAsync(ct);
        var (delServidor, detalle) = await receptor.BajarReferenciaAsync(conjunto, token, ct);
        if (delServidor is null)
        {
            Bitacora.Log($"referencias: «{conjunto}» no se bajó ({detalle})");
            return new { conjunto = (ConjuntoDeReferencia?)null, motivo = $"No se pudo bajar «{conjunto}»: {detalle}" };
        }
        return new { conjunto = await referencias.GuardarAsync(conjunto, delServidor, ct) };
    }

    private async Task<object> ObtenerReferenciaAsync(string conjunto, CancellationToken ct) =>
        new { conjunto = await referencias.ObtenerAsync(conjunto, ct) };

    /// <summary>Las versiones de los conjuntos que la acción declara, tal como están ahora en el teléfono.</summary>
    private async Task<IReadOnlyDictionary<string, int>> VersionesAsync(AccionDeclarada accion, CancellationToken ct)
    {
        if (accion.Requisitos.Vigencias.Count == 0) return new Dictionary<string, int>();
        var estados = await referencias.EstadosAsync(ct);
        return accion.Requisitos.Vigencias
            .Where(v => estados.ContainsKey(v.Conjunto))
            .ToDictionary(v => v.Conjunto, v => estados[v.Conjunto].Version, StringComparer.Ordinal);
    }

    private static string Versiones(IReadOnlyDictionary<string, int> v) =>
        v.Count == 0 ? "sin datos de referencia" : string.Join(", ", v.Select(kv => $"{kv.Key} v{kv.Value}"));

    private static string Texto(JsonElement p, string nombre) =>
        p.GetProperty(nombre).GetString() ?? throw new ArgumentException($"«{nombre}» vacío");
}
