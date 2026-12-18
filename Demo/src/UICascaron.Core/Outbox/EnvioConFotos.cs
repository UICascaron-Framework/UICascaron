using System.Text.Json;
using UICascaron.Core.Fotos;

namespace UICascaron.Core.Outbox;

/// <summary>Cómo terminó un envío: el sincronizador decide con esto si la fila sale, se reintenta o va a carta muerta.</summary>
public enum ResultadoDeEnvio
{
    Aceptada,

    /// <summary>Red caída, tiempo agotado, 401, 408, 429 o 5xx: se reintenta con backoff.</summary>
    Reintentar,

    /// <summary>El servidor dijo que no (412 u otro 4xx), o falta algo en el teléfono: carta muerta, visible, nunca borrada.</summary>
    Rechazada
}

/// <summary>Lo que devolvió un pedido al receptor (la respuesta o una foto) y el detalle para la bitácora y la fila.</summary>
public sealed record TramoDeEnvio(ResultadoDeEnvio Resultado, string Detalle);

/// <summary>
/// camera.capture — La regla de una fila del outbox con fotos. Función sin teléfono (los pedidos HTTP entran como
/// delegados), para probarla en Core.Tests:
///
///   1. Si una foto que la respuesta nombra no está en el teléfono (ni pendiente ni ya enviada), la fila se rechaza con
///      su motivo y no se manda nada: una respuesta sin su foto no se completa nunca, y reintentar no la trae.
///   2. Primero la respuesta (POST respuestas): el receptor la necesita para saber de quién es cada foto. Es idempotente,
///      así que en un reintento se vuelve a mandar y el receptor no la duplica.
///   3. Después cada foto pendiente (PUT respuestas/{clave}/fotos/{id}). La que el receptor acepta se borra del teléfono
///      enseguida y deja su marca: un reintento manda sólo las que faltan.
///   4. La fila cuenta como ENVIADA sólo cuando llegaron la respuesta y todas sus fotos. Su carpeta la borra quien guarda
///      la fila, DESPUÉS de guardarla (AlmacenDeFotos.BorrarEnvio); una carpeta que quedó se limpia al arrancar.
/// Una falla en cualquier paso deja la fila como la deja ese pedido: Reintentar con el backoff de siempre, o Rechazada.
/// </summary>
public static class EnvioConFotos
{
    /// <summary>Los ids de «fotos» del cuerpo de la fila (EnvioDeRespuesta); vacío si no tiene o si no es JSON.</summary>
    public static IReadOnlyList<string> FotosDe(string payload)
    {
        try
        {
            using var json = JsonDocument.Parse(payload);
            if (json.RootElement.ValueKind != JsonValueKind.Object
                || !json.RootElement.TryGetProperty("fotos", out var fotos)
                || fotos.ValueKind != JsonValueKind.Array)
                return [];
            return [.. fotos.EnumerateArray().Select(f => f.ValueKind == JsonValueKind.String ? f.GetString() ?? "" : f.GetRawText())];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    public static string MotivoPorFaltantes(IEnumerable<string> ids) =>
        $"Falta en el teléfono la foto {string.Join(", ", ids)}: la respuesta no se puede completar. Hay que cargarla de nuevo.";

    /// <param name="clave">La clave de idempotencia de la fila (la carpeta de sus fotos).</param>
    /// <param name="fotos">Los ids que nombra la respuesta (<see cref="FotosDe"/>).</param>
    /// <param name="enviarRespuesta">POST de la respuesta, tal como lo hace el cliente del receptor.</param>
    /// <param name="enviarFoto">PUT de una foto: id y bytes.</param>
    public static async Task<TramoDeEnvio> EnviarAsync(
        string clave,
        IReadOnlyList<string> fotos,
        AlmacenDeFotos almacen,
        Func<CancellationToken, Task<TramoDeEnvio>> enviarRespuesta,
        Func<string, byte[], CancellationToken, Task<TramoDeEnvio>> enviarFoto,
        CancellationToken ct)
    {
        var invalidos = fotos.Where(id => !IdDeFoto.EsValido(id)).ToList();
        if (invalidos.Count > 0)
            return new(ResultadoDeEnvio.Rechazada, $"La respuesta nombra fotos con un id inválido: {string.Join(", ", invalidos)}.");

        var unicas = fotos.Distinct(StringComparer.Ordinal).ToList();
        var faltan = unicas.Where(id => almacen.Estado(clave, id) == EstadoDeLaFoto.Falta).ToList();
        if (faltan.Count > 0) return new(ResultadoDeEnvio.Rechazada, MotivoPorFaltantes(faltan));

        var respuesta = await enviarRespuesta(ct);
        if (respuesta.Resultado != ResultadoDeEnvio.Aceptada || unicas.Count == 0) return respuesta;

        foreach (var id in unicas.Where(id => almacen.Estado(clave, id) == EstadoDeLaFoto.Pendiente))
        {
            var bytes = await almacen.LeerAsync(clave, id, ct);
            if (bytes is null) return new(ResultadoDeEnvio.Rechazada, MotivoPorFaltantes([id]));
            var foto = await enviarFoto(id, bytes, ct);
            if (foto.Resultado != ResultadoDeEnvio.Aceptada) return foto with { Detalle = $"foto {id}: {foto.Detalle}" };
            almacen.MarcarEnviada(clave, id);
        }

        // La carpeta (con las marcas) NO se borra acá: la borra el sincronizador después de guardar la fila como enviada.
        // Si la app se corta antes, el próximo intento ve todas las fotos como enviadas y la fila sale aceptada.
        return respuesta with { Detalle = $"{respuesta.Detalle} + {unicas.Count} foto(s)" };
    }
}
