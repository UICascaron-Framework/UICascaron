using System.Net;
using System.Text;
using UICascaron.Core.Outbox;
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
    private readonly HttpClient _http = fabrica.CrearParaReceptor(configuracion.ReceptorUrl, TimeSpan.FromSeconds(20));

    /// <param name="token">Corrector E03 — El access token del dueño de la fila (null en modo Dispositivo).</param>
    public async Task<(ResultadoDeEnvio Resultado, string Detalle)> EnviarAsync(FilaDeOutbox fila, string? token, CancellationToken ct)
    {
        if (RutaDe(fila.Accion) is not { } ruta)
            return (ResultadoDeEnvio.Rechazada, $"acción desconocida «{fila.Accion}»");

        using var pedido = new HttpRequestMessage(HttpMethod.Post, ruta)
        {
            Content = new StringContent(fila.Payload, Encoding.UTF8, "application/json")
        };
        pedido.Headers.TryAddWithoutValidation("Idempotency-Key", fila.ClaveIdempotencia);
        if (token is not null)
            pedido.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        if (fila.VersionEsperada is int esperada)
            pedido.Headers.TryAddWithoutValidation("If-Match", $"\"{esperada}\"");

        return await MandarAsync(pedido, ct);
    }

    /// <summary>camera.capture — PUT de una foto de la respuesta <paramref name="clave"/>.</summary>
    public async Task<(ResultadoDeEnvio Resultado, string Detalle)> EnviarFotoAsync(string clave, string id, byte[] jpeg, string? token, CancellationToken ct)
    {
        using var pedido = new HttpRequestMessage(HttpMethod.Put, RutaDeFoto(clave, id))
        {
            Content = new ByteArrayContent(jpeg)
        };
        pedido.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/jpeg");
        if (token is not null)
            pedido.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        return await MandarAsync(pedido, ct);
    }

    public static string RutaDeFoto(string clave, string id) =>
        $"respuestas/{Uri.EscapeDataString(clave)}/fotos/{Uri.EscapeDataString(id)}";

    private async Task<(ResultadoDeEnvio Resultado, string Detalle)> MandarAsync(HttpRequestMessage pedido, CancellationToken ct)
    {
        try
        {
            using var respuesta = await _http.SendAsync(pedido, ct);
            var codigo = (int)respuesta.StatusCode;
            var cuerpo = await respuesta.Content.ReadAsStringAsync(ct);
            var detalle = $"HTTP {codigo} {Recortar(cuerpo)}";

            if (respuesta.IsSuccessStatusCode) return (ResultadoDeEnvio.Aceptada, detalle);
            // Folio 038, P4 — 401: la sesión dejó de valer, la fila no tiene la culpa. Se reintenta (ManejadorDeSesion
            // ya le avisó a la sesión, que renueva una vez o pasa a Revocada y deja de enviar).
            if (respuesta.StatusCode == HttpStatusCode.Unauthorized) return (ResultadoDeEnvio.Reintentar, detalle);
            if (respuesta.StatusCode is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests || codigo >= 500)
                return (ResultadoDeEnvio.Reintentar, detalle);
            return (ResultadoDeEnvio.Rechazada, detalle);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            // Corrector E03 (H-4) — Toda falla de transporte se reintenta (en Android, también WebException).
            return (ResultadoDeEnvio.Reintentar, ex.Message);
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
            using var respuesta = await _http.SendAsync(pedido, ct);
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
    /// ADR-0005 en borrador, K2-2 y K2-4 — Baja la capa del administrador de este equipo (y de la cuenta, si hay sesión).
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
            using var respuesta = await _http.SendAsync(pedido, ct);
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
            using var respuesta = await _http.SendAsync(pedido, ct);
            return (respuesta.IsSuccessStatusCode, $"HTTP {(int)respuesta.StatusCode}");
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            return (false, ex.Message);
        }
    }

    private static string Recortar(string texto) => texto.Length <= 200 ? texto : texto[..200] + "…";
}
