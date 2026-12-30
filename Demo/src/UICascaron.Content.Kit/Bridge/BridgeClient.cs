using System.Text.Json;
using System.Text.Json.Nodes;
using UICascaron.Core.Contracts;
using UICascaron.Core.Contracts.Puente;
using Microsoft.JSInterop;

namespace UICascaron.Content.Bridge;

/// <summary>
/// Cliente del puente, lado contenido. Toda llamada al cascarón pasa por acá.
///
/// P3 — El cascarón expone UN solo método nativo, <c>Call(sobre)</c>. Este cliente arma los parámetros
/// en C#, y <c>wwwroot/js/puente.js</c> los mete en un sobre JSON-RPC 2.0 con «v» y los entrega a
/// <c>window.HybridWebView.InvokeDotNet</c>. La respuesta vuelve como sobre: con <c>result</c> o con <c>error</c>.
///
/// Las páginas no llaman a este cliente con nombres de método sueltos: usan los métodos con tipo de abajo,
/// uno por fila de la tabla de métodos (<see cref="TablaDeMetodos"/>).
///
/// Es «partial» desde el puente 1.1 (folio 038): las filas de red y acciones están en Red/BridgeClient.Red.cs y las de
/// sesión en Auth/BridgeClient.Auth.cs, para que cada parte del incremento tenga su archivo.
/// </summary>
public sealed partial class BridgeClient(IJSRuntime js)
{
    /// <summary>
    /// La versión del puente contra la que se escribió este contenido. Viaja en el campo «v» de cada sobre:
    /// el cascarón rechaza un mayor distinto del suyo (<see cref="CodigosDeError.VersionDelPuenteIncompatible"/>).
    /// </summary>
    public static VersionSemantica VersionEsperada => ContratoDelPuente.Version;

    /// <summary>Llama a un método de la tabla y devuelve el objeto «result» tal cual.</summary>
    /// <exception cref="BridgeException">El cascarón contestó con «error», no hay puente, o falló el transporte.</exception>
    public async Task<JsonElement> CallAsync(string metodo, object? parametros = null)
    {
        var parametrosJson = parametros is null ? null : JsonSerializer.Serialize(parametros, JsonDelContrato.Opciones);

        string respuestaJson;
        try
        {
            respuestaJson = await js.InvokeAsync<string>("puente.llamar", VersionEsperada.ToString(), metodo, parametrosJson);
        }
        catch (JSException excepcion) when (excepcion.Message.Contains(BridgeException.MarcaSinPuente, StringComparison.Ordinal))
        {
            throw BridgeException.SinPuente();
        }
        catch (JSException excepcion)
        {
            // El transporte falló (el cascarón contestó algo que no es un sobre: un 400 de MAUI, una respuesta vacía).
            // Sale como BridgeException, que las páginas ya atienden; una JSException suelta tiraba el contenido entero
            // («Ocurrió un error no controlado», visto en el simulador de iOS 26).
            throw BridgeException.DelTransporte(metodo, excepcion);
        }

        var respuesta = JsonDelContrato.Leer<SobreRespuesta>(respuestaJson);
        if (respuesta.Error is { } error)
            throw new BridgeException(metodo, error.Code, error.Message) { Motivo = BridgeException.MotivoDe(error.Data) };
        return respuesta.Result ?? default;
    }

    /// <summary>Como <see cref="CallAsync(string, object?)"/>, leyendo «result» como <typeparamref name="T"/>.</summary>
    public async Task<T> CallAsync<T>(string metodo, object? parametros = null)
    {
        var resultado = await CallAsync(metodo, parametros);
        return resultado.Deserialize<T>(JsonDelContrato.Opciones)
               ?? throw new BridgeException(metodo, CodigosDeError.ErrorInterno, "La respuesta llegó vacía.");
    }

    // --- Una función por fila de la tabla de métodos ------------------------------------------------------

    public Task<RespuestaDeHandshake> HandshakeAsync() =>
        CallAsync<RespuestaDeHandshake>("bridge.handshake");

    /// <summary>«Listo(version)»: borra la marca «pendiente» del cascarón (P2, rollback local).</summary>
    public async Task<bool> ReadyAsync(VersionSemantica versionContenido) =>
        (await CallAsync("bridge.ready", new { version = versionContenido.ToString() })).GetProperty("aceptado").GetBoolean();

    public async Task<Documento?> GetDocumentAsync(string coleccion, string id)
    {
        var resultado = await CallAsync("documents.get", new { coleccion, id });
        return resultado.TryGetProperty("documento", out var documento) && documento.ValueKind == JsonValueKind.Object
            ? documento.Deserialize<Documento>(JsonDelContrato.Opciones)
            : null;
    }

    public async Task<IReadOnlyList<Documento>> ListDocumentsAsync(string coleccion) =>
        (await CallAsync("documents.list", new { coleccion })).GetProperty("documentos")
            .Deserialize<List<Documento>>(JsonDelContrato.Opciones) ?? [];

    /// <summary>
    /// Crea o reemplaza un documento. Con <paramref name="versionEsperada"/>, el cascarón rechaza el cambio si
    /// otro lo modificó antes (D-04: versión + conflicto). Devuelve la versión nueva del documento.
    /// </summary>
    public async Task<int> PutDocumentAsync(string coleccion, string id, int versionDeForma, object json, int? versionEsperada = null) =>
        (await CallAsync("documents.put", new { coleccion, id, versionDeForma, json, versionEsperada }))
            .GetProperty("version").GetInt32();

    public async Task<bool> DeleteDocumentAsync(string coleccion, string id) =>
        (await CallAsync("documents.delete", new { coleccion, id })).GetProperty("borrado").GetBoolean();

    public async Task<Core.Contracts.Encuestas.DefinicionEncuesta> GetDefinicionAsync(string encuestaId) =>
        (await CallAsync("encuestas.getDefinicion", new { encuestaId })).GetProperty("definicion")
            .Deserialize<Core.Contracts.Encuestas.DefinicionEncuesta>(JsonDelContrato.Opciones)
        ?? throw new BridgeException("encuestas.getDefinicion", CodigosDeError.ErrorInterno, "Sin definición.");

    /// <summary>P5, P13 — Guarda la respuesta y su fila del outbox en una sola transacción del cascarón.</summary>
    /// <param name="fotos">Puente 2.2: ids de <c>camera.capture</c> que van con la respuesta, DENTRO del envío
    /// («envio.fotos», campo opcional): un parámetro nuevo al lado de «envio» sería un cambio mayor del puente, y el
    /// cascarón lo rechaza con ParametrosInvalidos. El cascarón da la fila por enviada recién cuando salieron la
    /// respuesta y sus fotos. Null o vacío: el envío no lleva «fotos», como antes.</param>
    public Task<RespuestaDeEncolado> EnqueueRespuestaAsync(Core.Contracts.Encuestas.EnvioDeRespuesta envio, IReadOnlyList<string>? fotos = null)
    {
        if (fotos is not { Count: > 0 }) return CallAsync<RespuestaDeEncolado>("encuestas.enqueueRespuesta", new { envio });
        // El envío se arma como JSON para sumarle «fotos» con el mismo nombre y formato que el resto del contrato.
        var conFotos = JsonSerializer.SerializeToNode(envio, JsonDelContrato.Opciones)!.AsObject();
        conFotos["fotos"] = new JsonArray(fotos.Select(id => (JsonNode?)JsonValue.Create(id)).ToArray());
        return CallAsync<RespuestaDeEncolado>("encuestas.enqueueRespuesta", new { envio = conFotos });
    }

    public Task<EstadoDelOutbox> OutboxStatusAsync() => CallAsync<EstadoDelOutbox>("outbox.status");

    /// <summary>
    /// Puente 2.5.0, 02 §2.8 — El estado de cada envío del dueño visible. Sin <paramref name="claves"/>, lo que no
    /// terminó y el recibo de lo enviado de las últimas 24 h. Texto y color de cada estado: Knowledge-Blazor §6.5.
    /// </summary>
    public async Task<IReadOnlyList<Core.Outbox.EstadoDeEnvio>> OutboxItemsAsync(IReadOnlyList<string>? claves = null) =>
        (await CallAsync<EstadosDeEnvios>("outbox.items", claves is null ? null : new { claves })).Envios;

    /// <summary>
    /// Puente 2.7.0, 02 §2.9 — Anula un envío ya guardado: suma al outbox una fila que sale después de la original,
    /// que no se toca. Otra vez sobre una ya anulada, con el mismo motivo, sólo completa <paramref name="reemplazadaPor"/>.
    /// </summary>
    public Task OutboxAnularAsync(string claveDeEnvio, Core.Outbox.MotivoDeAnulacion motivo, string? reemplazadaPor = null) =>
        CallAsync<JsonElement>("outbox.anular", new { claveDeEnvio, motivo, reemplazadaPor });

    /// <summary>
    /// Puente 2.5.0, 02 §2.9 — La carga de la fila para armar la nueva, o <c>null</c> si el teléfono ya no la guarda.
    /// </summary>
    public async Task<JsonElement?> OutboxDatosAsync(string claveDeEnvio)
    {
        var datos = await CallAsync<JsonElement>("outbox.datos", new { claveDeEnvio });
        return datos.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined ? null : datos;
    }

    public Task<InformacionDelDispositivo> DeviceInfoAsync() => CallAsync<InformacionDelDispositivo>("device.info");

    /// <summary>
    /// «conectado» como en el puente 1.0. El estado combinado (1.1) lo lee <c>NetworkStatusCombinadoAsync</c>
    /// (Red/BridgeClient.Red.cs).
    /// </summary>
    public async Task<bool> NetworkStatusAsync() =>
        (await CallAsync("network.status")).GetProperty("conectado").GetBoolean();

    // --- Eventos del cascarón -----------------------------------------------------------------------------

    /// <summary>
    /// Registra a <paramref name="receptor"/> para los eventos que el cascarón envía con
    /// <c>window.puenteRecibirEvento(texto)</c>, evaluado en la página (network.changed, outbox.changed).
    /// </summary>
    public ValueTask SubscribeAsync<T>(DotNetObjectReference<T> receptor) where T : class =>
        js.InvokeVoidAsync("puente.suscribir", receptor);

    /// <summary>Marca de rendimiento «primer-render» (P1: la métrica TPR se toma desde esta marca).</summary>
    public ValueTask MarkFirstRenderAsync(VersionSemantica versionContenido) =>
        js.InvokeVoidAsync("puente.marcarPrimerRender", versionContenido.ToString());
}

/// <summary>Respuesta de <c>encuestas.enqueueRespuesta</c>.</summary>
public sealed record RespuestaDeEncolado(string ClaveIdempotencia, bool Encolada);

/// <summary>Respuesta de <c>outbox.status</c> y parámetros del evento <c>outbox.changed</c>.</summary>
public sealed record EstadoDelOutbox(int Pendientes, int Rechazadas, int Enviando = 0, int OtrosDuenos = 0, string? SegundoPlano = null);

/// <summary>Puente 2.5.0 — La respuesta de outbox.items.</summary>
public sealed record EstadosDeEnvios(IReadOnlyList<Core.Outbox.EstadoDeEnvio> Envios);

/// <summary>Respuesta de <c>device.info</c>.</summary>
public sealed record InformacionDelDispositivo(string Fabricante, string Modelo, string Plataforma, string VersionSistema);
