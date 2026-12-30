using System.Net;
using System.Text;
using UICascaron.Core.Outbox;
using UICascaron.Core.Red;
using UICascaron.Shell.Data;

namespace UICascaron.Shell.Sync;

/// <summary>
/// Envía una fila del outbox al receptor (en la demo, el receptor didáctico de tools/UICascaron.Receptor).
///
/// Lo que el cascarón manda por cada respuesta:
///   POST {ReceptorUrl}/respuestas
///   Content-Type: application/json          cuerpo = EnvioDeRespuesta (Core/Contracts/Encuestas)
///   Idempotency-Key: {claveIdempotencia}    el receptor deduplica por ella: reenviar no duplica (P13.6)
///   If-Match: "{versionEsperada}"           sólo si la acción modifica algo existente (D-04: versión + 412)
/// Respuestas: 2xx = aceptada (también la repetida); 412 = conflicto de versión; otro 4xx = rechazo (por ejemplo, una
/// versión de definición retirada, P13.5); 408, 429 y 5xx = reintentar.
/// Folio 038 — Con sesión OIDC, el pedido lleva «Authorization: Bearer» (ManejadorDeSesion). Un 401 NO es un rechazo
/// de la fila: la sesión dejó de valer; se trata como «reintentar» (DISENO §3.5).
///
/// camera.capture — Cada foto de una respuesta, después de la respuesta (Core/Outbox/EnvioConFotos.cs):
///   PUT {ReceptorUrl}/respuestas/{claveIdempotencia}/fotos/{id}
///   Content-Type: image/jpeg                 cuerpo = la foto tal como quedó en el teléfono (sin metadatos de ubicación)
/// Mismas reglas de respuesta: 2xx = aceptada (también la repetida, el receptor es idempotente por {clave, id}).
///
/// ADR-0004, K2-12 — Un adjunto de un tipo activado (-p:FcReanudableTipos) que supera una parte va por la subida
/// reanudable (Core/Outbox/SubidaReanudable.cs: HEAD y PUT por partes sobre respuestas/{clave}/adjuntos/{id}/subida);
/// un 404 en el HEAD lo devuelve al PUT entero de arriba.
/// </summary>
public sealed class ClienteDelReceptor(ConfiguracionDelCascaron configuracion, FabricaHttp fabrica)
{
    public const string AccionCrearRespuesta = "respuestas.crear";

    /// <summary>T1-6 — Prefijo de las filas que son acciones de la app: «accion:actas.alta» va a POST acciones/actas.alta.</summary>
    public const string PrefijoDeAccion = "accion:";

    /// <summary>La ruta del receptor para una fila, o null si la acción no se conoce (carta muerta).</summary>
    public static string? RutaDe(string accion) =>
        accion == AccionCrearRespuesta ? "respuestas"
        : accion.StartsWith(PrefijoDeAccion, StringComparison.Ordinal) && accion.Length > PrefijoDeAccion.Length
            ? "acciones/" + Uri.EscapeDataString(accion[PrefijoDeAccion.Length..])
            : null;

    // Folio 038 — Por la cadena de FabricaHttp: Bearer de la sesión (P4) y registro + estado de red (borrador §6).
    // K2-4 — Dos clientes, los dos con el tope corto de conexión (FabricaHttp): el de las filas, con el tope fijo y chico
    // del JSON, y el de los adjuntos sin tope propio, porque cada PUT lleva el suyo (crece con el tamaño) y el vigía.
    // K2-5 (B2) — Renovables: se piden en cada uso (.Actual) y después de un cambio de red salen por un cliente nuevo.
    private readonly ClienteRenovable _http = fabrica.RenovableParaReceptor(configuracion.ReceptorUrl, TopesDelEnvio.DelJson);
    private readonly ClienteRenovable _httpDeAdjuntos = fabrica.RenovableParaReceptor(configuracion.ReceptorUrl, Timeout.InfiniteTimeSpan);

    // K2-12 — Sale por el cliente de los adjuntos (sin tope propio): cada parte lleva el suyo, el HEAD el del JSON, y el
    // corte de la red vigente (K2-5) cancela la parte en vuelo.
    private SubidaReanudable? _subida;
    private SubidaReanudable Subida => _subida ??=
        new SubidaReanudable(configuracion.Reanudable, () => _httpDeAdjuntos.Actual, () => fabrica.CorteDeRed, Bitacora.Log);

    /// <summary>K2-12 — La subida reanudable de un adjunto; null si va por el PUT entero (<see cref="EnviarFotoAsync(string, string, byte[], string?, CancellationToken)"/>).</summary>
    /// <summary>
    /// El PO, 21/12/2026, K3 1 — La autorización con la credencial propia del teléfono («Authorization: Equipo …»), que
    /// el receptor acepta sólo en los puntos de subida. La usa el envío con la app cerrada en lugar del token de la sesión.
    /// </summary>
    public static System.Net.Http.Headers.AuthenticationHeaderValue ConCredencial(string credencial) =>
        new(UICascaron.Core.Auth.ContratoDeLaApi.EsquemaDeLaCredencial, credencial);

    /// <summary>La subida por partes con la credencial del teléfono en lugar del token de la sesión.</summary>
    public Task<TramoDeEnvio?> SubirReanudableConCredencialAsync(UICascaron.Core.Fotos.AlmacenDeFotos almacen, string clave, string id, string tipo,
        byte[] bytes, string credencial, CancellationToken ct) =>
        Subida.SubirConAutorizacionAsync(almacen, clave, id, tipo, bytes, ConCredencial(credencial), ct);

    /// <summary>La fila (POST /respuestas, cierre) con la credencial del teléfono en lugar del token de la sesión.</summary>
    public Task<TramoDeEnvio> EnviarConCredencialAsync(FilaDeOutbox fila, string credencial, CancellationToken ct) =>
        EnviarAsync(fila, ConCredencial(credencial), ct);

    /// <summary>El PUT de una foto o adjunto con la credencial del teléfono en lugar del token de la sesión.</summary>
    public Task<TramoDeEnvio> EnviarFotoConCredencialAsync(string clave, string id, byte[] jpeg, string credencial, CancellationToken ct) =>
        EnviarFotoAsync(clave, id, jpeg, ConCredencial(credencial), ct);

    /// <summary>El DELETE de lo parcial con la credencial del teléfono (D3: la anulación también es subir).</summary>
    public Task DescartarSubidaConCredencialAsync(string clave, string id, string credencial, CancellationToken ct) =>
        Subida.DescartarConAutorizacionAsync(clave, id, ConCredencial(credencial), ct);

    public Task<TramoDeEnvio?> SubirReanudableAsync(UICascaron.Core.Fotos.AlmacenDeFotos almacen, string clave, string id, string tipo,
        byte[] bytes, string? token, CancellationToken ct) =>
        Subida.SubirAsync(almacen, clave, id, tipo, bytes, token, ct);

    /// <summary>K2-12 — DELETE de lo parcial de un adjunto, cuando la fila pasa a carta muerta o a versión retirada.</summary>
    public Task DescartarSubidaAsync(string clave, string id, string? token, CancellationToken ct) =>
        Subida.DescartarAsync(clave, id, token, ct);

    /// <param name="token">Corrector E03 — El access token del dueño de la fila (null en modo Dispositivo).</param>
    public Task<TramoDeEnvio> EnviarAsync(FilaDeOutbox fila, string? token, CancellationToken ct) =>
        EnviarAsync(fila, token is null ? null : new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token), ct);

    private async Task<TramoDeEnvio> EnviarAsync(FilaDeOutbox fila, System.Net.Http.Headers.AuthenticationHeaderValue? autorizacion, CancellationToken ct)
    {
        // 02 §2.9 — La anulación va a la ruta de su original: POST respuestas/{clave}/anulacion.
        var anulacion = fila.Accion == UICascaron.Core.Outbox.AnulacionDeEnvio.Accion;
        if ((anulacion ? UICascaron.Core.Outbox.AnulacionDeEnvio.RutaDe(
                UICascaron.Core.Outbox.AnulacionDeEnvio.OriginalDe(fila.ClaveIdempotencia)) : RutaDe(fila.Accion)) is not { } ruta)
            return new(ResultadoDeEnvio.Rechazada, $"acción desconocida «{fila.Accion}»");

        using var pedido = new HttpRequestMessage(HttpMethod.Post, ruta)
        {
            Content = new StringContent(fila.Payload, Encoding.UTF8, "application/json")
        };
        pedido.Headers.TryAddWithoutValidation("Idempotency-Key", fila.ClaveIdempotencia);
        if (autorizacion is not null)
            pedido.Headers.Authorization = autorizacion;
        if (fila.VersionEsperada is int esperada)
            pedido.Headers.TryAddWithoutValidation("If-Match", $"\"{esperada}\"");

        return await MandarAsync(_http.Actual, pedido, ct, ct, noEncontradaSeReintenta: anulacion);
    }

    /// <summary>
    /// camera.capture — PUT de una foto de la respuesta <paramref name="clave"/>.
    /// K2-4 — Con su tope (TopesDelEnvio.TopeDelAdjunto, según los bytes) y el vigía de «sin avance» sobre el cuerpo. Un
    /// corte de cualquiera de los dos es falla de red: Reintentar (K2-7), y EnvioConFotos le suma un intento a la foto.
    /// </summary>
    public Task<TramoDeEnvio> EnviarFotoAsync(string clave, string id, byte[] jpeg, string? token, CancellationToken ct) =>
        EnviarFotoAsync(clave, id, jpeg, token is null ? null : new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token), ct);

    private async Task<TramoDeEnvio> EnviarFotoAsync(string clave, string id, byte[] jpeg, System.Net.Http.Headers.AuthenticationHeaderValue? autorizacion, CancellationToken ct)
    {
        using var vigia = new VigiaDeAvance(TopesDelEnvio.SinAvance, TimeProvider.System);
        using var pedido = new HttpRequestMessage(HttpMethod.Put, RutaDeFoto(clave, id))
        {
            Content = new ContenidoConVigia(jpeg, vigia)
        };
        pedido.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/jpeg");
        if (autorizacion is not null)
            pedido.Headers.Authorization = autorizacion;

        var tope = TopesDelEnvio.TopeDelAdjunto(jpeg.Length);
        // K2-5 (B2) — El corte de la red vigente entra en el mismo token: un cambio de red cancela el PUT en vuelo.
        var corteDeRed = fabrica.CorteDeRed;
        using var vence = CancellationTokenSource.CreateLinkedTokenSource(ct, vigia.Token, corteDeRed);
        vence.CancelAfter(tope);
        var tramo = await MandarAsync(_httpDeAdjuntos.Actual, pedido, vence.Token, ct);
        if (ct.IsCancellationRequested || !vence.IsCancellationRequested) return tramo;

        if (corteDeRed.IsCancellationRequested)
        {
            // Falla de red que no suma al contador de la foto (K2-4); la idempotencia por {clave, id} absorbe el doble envío.
            var cancelada = RenovadorDeClientes.FotoCancelada(id, vigia.Bytes, jpeg.Length, out var linea);
            Bitacora.Log(linea);
            return cancelada;
        }

        var motivo = vigia.Corto
            ? $"vigía: sin avance en {TopesDelEnvio.SinAvance.TotalSeconds:0} s ({vigia.Bytes} de {jpeg.Length} bytes)"
            : $"tope del adjunto: {tope.TotalSeconds:0} s ({vigia.Bytes} de {jpeg.Length} bytes)";
        Bitacora.Log($"red: foto {id} cortada, {motivo}");
        return new(ResultadoDeEnvio.Reintentar, motivo);
    }

    public static string RutaDeFoto(string clave, string id) =>
        $"respuestas/{Uri.EscapeDataString(clave)}/fotos/{Uri.EscapeDataString(id)}";

    /// <param name="envio">El token del pedido: el de quien llama, o ese más el tope del adjunto y el vigía (K2-4).</param>
    /// <param name="ct">El de quien llama: si ése se cancela, no es una falla de la fila.</param>
    private static async Task<TramoDeEnvio> MandarAsync(HttpClient http, HttpRequestMessage pedido, CancellationToken envio, CancellationToken ct,
        bool noEncontradaSeReintenta = false)
    {
        try
        {
            using var respuesta = await http.SendAsync(pedido, envio);
            var cuerpo = await respuesta.Content.ReadAsStringAsync(envio);
            // 2xx = aceptada; 401 (folio 038, P4), 408, 429 y 5xx = reintentar; otro 4xx = rechazo; con el paquete de
            // K2-8 si lo trae. La regla vive en Core para que la última parte de la subida reanudable conteste igual.
            var tramo = EnvioConFotos.TramoDeRespuesta((int)respuesta.StatusCode, cuerpo);
            // Decisión 5 (anulación) — 404: la respuesta todavía no llegó al receptor; se reintenta como cualquier fila.
            if (noEncontradaSeReintenta && UICascaron.Core.Outbox.AnulacionDeEnvio.SeReintenta((int)respuesta.StatusCode))
                return tramo with { Resultado = ResultadoDeEnvio.Reintentar };
            return tramo;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            // Corrector E03 (H-4) — Toda falla de transporte se reintenta (en Android, también WebException).
            return new(ResultadoDeEnvio.Reintentar, ex.Message);
        }
    }

    /// <summary>
    /// T1-6 — Baja un conjunto de datos de referencia: <c>GET referencias/{conjunto}</c> → <c>{ version, datos }</c>.
    /// Devuelve null y el detalle si el servidor no lo tiene o no respondió.
    /// </summary>
    public async Task<(UICascaron.Core.Red.ConjuntoDelServidor? Conjunto, string Detalle)> BajarReferenciaAsync(string conjunto, string? token, CancellationToken ct)
    {
        using var pedido = new HttpRequestMessage(HttpMethod.Get, "referencias/" + Uri.EscapeDataString(conjunto));
        if (token is not null)
            pedido.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        try
        {
            using var respuesta = await _http.Actual.SendAsync(pedido, ct);
            var cuerpo = await respuesta.Content.ReadAsStringAsync(ct);
            if (!respuesta.IsSuccessStatusCode) return (null, $"HTTP {(int)respuesta.StatusCode} {Recortar(cuerpo)}");
            var leido = UICascaron.Core.Contracts.JsonDelContrato.Leer<UICascaron.Core.Red.ConjuntoDelServidor>(cuerpo);
            return (leido, $"HTTP {(int)respuesta.StatusCode}");
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            return (null, ex.Message);
        }
    }

    /// <summary>
    /// ADR-0005, K2-2 y K2-4 — Baja la capa del administrador de este equipo (y de la cuenta, si hay sesión).
    /// Viaja en cualquier contacto con el receptor, aun con la sincronización automática apagada; no abre contactos
    /// de fondo propios. null con el detalle si no hubo respuesta válida.
    /// </summary>
    public async Task<(UICascaron.Core.Configuracion.CapaDelAdministrador? Capa, string Detalle)> BajarConfiguracionAsync(
        string instalacion, string? cuenta, string? token, CancellationToken ct)
    {
        var ruta = "referencias/configuracion?instalacion=" + Uri.EscapeDataString(instalacion)
            + (cuenta is null ? "" : "&cuenta=" + Uri.EscapeDataString(cuenta));
        using var pedido = new HttpRequestMessage(HttpMethod.Get, ruta);
        if (token is not null)
            pedido.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        try
        {
            using var respuesta = await _http.Actual.SendAsync(pedido, ct);
            var cuerpo = await respuesta.Content.ReadAsStringAsync(ct);
            if (!respuesta.IsSuccessStatusCode) return (null, $"HTTP {(int)respuesta.StatusCode} {Recortar(cuerpo)}");
            using var doc = System.Text.Json.JsonDocument.Parse(cuerpo);
            return (UICascaron.Core.Configuracion.MensajesDelReceptor.LeerCapa(doc.RootElement), $"HTTP {(int)respuesta.StatusCode}");
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            return (null, ex.Message);
        }
    }

    /// <summary>K2-12 — Sube el acuse de la última configuración recibida (aplicada o rechazada). true si el receptor lo tomó.</summary>
    public async Task<(bool Enviado, string Detalle)> EnviarAcuseDeConfiguracionAsync(System.Text.Json.Nodes.JsonObject acuse, string? token, CancellationToken ct)
    {
        using var pedido = new HttpRequestMessage(HttpMethod.Post, "referencias/configuracion/acuse")
        {
            Content = new StringContent(acuse.ToJsonString(), System.Text.Encoding.UTF8, "application/json")
        };
        if (token is not null)
            pedido.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        try
        {
            using var respuesta = await _http.Actual.SendAsync(pedido, ct);
            return (respuesta.IsSuccessStatusCode, $"HTTP {(int)respuesta.StatusCode}");
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            return (false, ex.Message);
        }
    }

    private static string Recortar(string texto) => texto.Length <= 200 ? texto : texto[..200] + "…";
}
