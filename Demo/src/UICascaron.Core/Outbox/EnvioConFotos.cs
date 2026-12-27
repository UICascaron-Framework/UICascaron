using System.Text.Json;
using UICascaron.Core.Contracts.Encuestas;
using UICascaron.Core.Fotos;

namespace UICascaron.Core.Outbox;

/// <summary>Cómo terminó un envío: el sincronizador decide con esto si la fila sale, se reintenta o va a carta muerta.</summary>
public enum ResultadoDeEnvio
{
    Aceptada,

    /// <summary>Red caída, tiempo agotado, 401, 408, 429 o 5xx: se reintenta con backoff.</summary>
    Reintentar,

    /// <summary>El servidor dijo que no (412 u otro 4xx), o falta algo en el teléfono: carta muerta, visible, nunca borrada.</summary>
    Rechazada,
    /// <summary>
    /// K2-8, K2-7 — El receptor tiene la respuesta y le faltan adjuntos que ya se subieron o que espera (paquete
    /// «incompleto»). No es una falla: la fila sigue pendiente, no cuenta un intento y nunca va a carta muerta.
    /// </summary>
    Incompleto,
    /// <summary>
    /// K3 3, «recibida, en revisión» — El receptor la tiene, tomada con una versión retirada de la definición, y decide
    /// el administrador (HTTP 202 con el paquete en «versionRetirada» y nada en «faltan», o un 202 sin paquete). Es un
    /// estado final: no se reintenta, no es carta muerta y no suma a pendientes.
    /// </summary>
    EnRevision
}

/// <summary>Lo que devolvió un pedido al receptor (la respuesta o una foto) y el detalle para la bitácora y la fila.</summary>
public sealed record TramoDeEnvio(ResultadoDeEnvio Resultado, string Detalle)
{
    /// <summary>
    /// K2-8 — El «paquete» de la respuesta del receptor (estado y faltan), si lo trajo. Null cuando el receptor tiene la
    /// pieza apagada o es anterior a ella: entonces el teléfono hace lo de siempre.
    /// </summary>
    public RespuestaDelPaquete? Paquete { get; init; }

    /// <summary>El código HTTP del pedido, si hubo respuesta. El trabajo de fondo lo mira para saber si el receptor
    /// rechazó la credencial del teléfono (401 o 403) y no la fila.</summary>
    public int? Codigo { get; init; }

    /// <summary>
    /// K2-5 (B2) — El pedido lo cortó un cambio de red (<see cref="Red.RenovadorDeClientes"/>): es falla de red
    /// (Reintentar, nunca carta muerta) y no suma al contador de la foto (K2-4), porque el corte no es culpa del adjunto.
    /// </summary>
    public bool CortePorCambioDeRed { get; init; }
}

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

    /// <summary>
    /// K2-8 — Lee el «paquete» del cuerpo de una respuesta del receptor: {"paquete":{"estado":"…","faltan":[…]}}. Null si
    /// no lo trae (pieza apagada en el receptor) o si el cuerpo no es JSON. Un estado que este teléfono no conoce se lee
    /// como Incompleto: lo prudente es guardar los archivos y esperar, nunca borrarlos.
    /// </summary>
    public static RespuestaDelPaquete? PaqueteDe(string cuerpo)
    {
        if (string.IsNullOrWhiteSpace(cuerpo)) return null;
        try
        {
            using var json = JsonDocument.Parse(cuerpo);
            if (json.RootElement.ValueKind != JsonValueKind.Object
                || !json.RootElement.TryGetProperty("paquete", out var paquete)
                || paquete.ValueKind != JsonValueKind.Object)
                return null;
            var texto = paquete.TryGetProperty("estado", out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null;
            var estado = Enum.TryParse<EstadoDelPaquete>(texto, ignoreCase: true, out var leido) && Enum.IsDefined(leido)
                ? leido : EstadoDelPaquete.Incompleto;
            IReadOnlyList<string> faltan = paquete.TryGetProperty("faltan", out var f) && f.ValueKind == JsonValueKind.Array
                ? [.. f.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!)]
                : [];
            return new RespuestaDelPaquete(estado, faltan);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Cómo se lee la contestación del receptor a un pedido (la respuesta, un adjunto entero o la última parte de uno):
    /// 2xx = aceptada (también la repetida); 401, 408, 429 y 5xx = reintentar; otro 4xx = rechazo. Con el «paquete» de K2-8
    /// si lo trae, también en un 422 de un adjunto que no coincide con el manifiesto. Folio 038, P4 — El 401 no es culpa
    /// de la fila: la sesión dejó de valer y ManejadorDeSesion ya le avisó (renueva una vez o pasa a Revocada).
    /// </summary>
    public static TramoDeEnvio TramoDeRespuesta(int codigo, string cuerpo)
    {
        var detalle = $"HTTP {codigo} {(cuerpo.Length <= 200 ? cuerpo : cuerpo[..200] + "…")}";
        var paquete = PaqueteDe(cuerpo);
        // K3 3 — Un 202 sin paquete, o la versión retirada sin nada que falte: «recibida, en revisión».
        if (codigo is >= 200 and < 300) return new(ResultadoDeAceptada(codigo, paquete), detalle) { Paquete = paquete, Codigo = codigo };
        if (codigo is 401 or 408 or 429 || codigo >= 500) return new(ResultadoDeEnvio.Reintentar, detalle) { Paquete = paquete, Codigo = codigo };
        return new(ResultadoDeEnvio.Rechazada, detalle) { Paquete = paquete, Codigo = codigo };
    }

    /// <summary>K2-1, K2-8 — Los estados con los que la fila pasa a Enviada: Completo, o cerrado a mano sin el adjunto.</summary>
    public static bool Termina(EstadoDelPaquete estado) => estado is EstadoDelPaquete.Completo or EstadoDelPaquete.CerradoSinAdjunto;

    /// <summary>
    /// K3 3 — Cómo termina un pedido que el receptor aceptó (2xx): un 202 sin paquete, o un paquete en «versionRetirada»
    /// sin nada en «faltan», es <see cref="ResultadoDeEnvio.EnRevision"/>; si faltan adjuntos, se aceptó la respuesta y
    /// se suben como siempre (<see cref="CompletarPaqueteAsync"/>); lo demás, Aceptada.
    /// </summary>
    public static ResultadoDeEnvio ResultadoDeAceptada(int codigo, RespuestaDelPaquete? paquete) => paquete switch
    {
        null when codigo == 202 => ResultadoDeEnvio.EnRevision,
        { Estado: EstadoDelPaquete.VersionRetirada, Faltan.Count: 0 } => ResultadoDeEnvio.EnRevision,
        _ => ResultadoDeEnvio.Aceptada
    };

    /// <summary>K2-7 — Si un resultado cuenta como intento de la fila: todos menos el paquete incompleto, que no es una falla.</summary>
    public static bool CuentaIntento(ResultadoDeEnvio resultado) => resultado != ResultadoDeEnvio.Incompleto;

    /// <summary>
    /// K2-4 — Una foto que no llegó: suma un intento a ESA foto (no a la fila ni a las otras fotos), guardado con ella, y
    /// desde <see cref="TopesDelEnvio.IntentosParaAvisar"/> agrega el aviso al encuestador al detalle de la fila. El
    /// paquete incompleto no es una falla y no suma (K2-7).
    /// </summary>
    private static TramoDeEnvio FallaDeFoto(AlmacenDeFotos almacen, string clave, string id, long bytes, TramoDeEnvio foto, ResultadoDeEnvio resultado)
    {
        var detalle = $"foto {id}: {foto.Detalle}";
        // K2-5 (B2) — El corte por cambio de red no suma: el motivo queda en el detalle (y en la bitácora).
        if (CuentaIntento(resultado) && !foto.CortePorCambioDeRed)
        {
            var intentos = almacen.SumarIntento(clave, id, foto.Detalle, bytes);
            detalle += $" (intento {intentos} de la foto)";
            if (TopesDelEnvio.AvisoDe(id, intentos) is { } aviso) detalle += $"; {aviso}";
        }
        return foto with { Resultado = resultado, Detalle = detalle };
    }

    public static string MotivoPorFaltantes(IEnumerable<string> ids) =>
        $"Falta en el teléfono la foto {string.Join(", ", ids)}: la respuesta no se puede completar. Hay que cargarla de nuevo.";

    /// <param name="clave">La clave de idempotencia de la fila (la carpeta de sus fotos).</param>
    /// <param name="fotos">Los ids que nombra la respuesta (<see cref="FotosDe"/>).</param>
    /// <param name="enviarRespuesta">POST de la respuesta, tal como lo hace el cliente del receptor.</param>
    /// <param name="enviarFoto">PUT de una foto: id y bytes.</param>
    /// <param name="subirReanudable">
    /// ADR-0004, K2-12 — La subida reanudable, debajo del PUT de cada adjunto (<see cref="SubidaReanudable"/>): null si el
    /// adjunto no va por partes (tipo no activado, adjunto chico o 404 en el HEAD) y entonces va el PUT entero.
    /// </param>
    /// <param name="descartarParcial">K2-12 — DELETE de lo parcial en el receptor, cuando la fila termina sin completarlo.</param>
    public static async Task<TramoDeEnvio> EnviarAsync(
        string clave,
        IReadOnlyList<string> fotos,
        AlmacenDeFotos almacen,
        Func<CancellationToken, Task<TramoDeEnvio>> enviarRespuesta,
        Func<string, byte[], CancellationToken, Task<TramoDeEnvio>> enviarFoto,
        CancellationToken ct,
        Func<string, byte[], CancellationToken, Task<TramoDeEnvio?>>? subirReanudable = null,
        Func<string, CancellationToken, Task>? descartarParcial = null)
    {
        Func<string, byte[], CancellationToken, Task<TramoDeEnvio>> subir = subirReanudable is null
            ? enviarFoto
            : async (id, bytes, c) => await subirReanudable(id, bytes, c) ?? await enviarFoto(id, bytes, c);
        var tramo = await EnviarConSubidaAsync(clave, fotos, almacen, enviarRespuesta, subir, ct);

        // K2-12 — La fila pasa a carta muerta (Rechazada) o a «recibida, en revisión» (VersionRetirada sin nada que
        // falte, K3 3): lo parcial que quedó en el receptor se descarta con un DELETE, una vez; si falla, no se reintenta
        // (lo limpia el vencimiento del receptor).
        if (descartarParcial is not null && tramo.Resultado is ResultadoDeEnvio.Rechazada or ResultadoDeEnvio.EnRevision)
            foreach (var id in fotos.Where(IdDeFoto.EsValido).Distinct(StringComparer.Ordinal))
                if (almacen.Estado(clave, id) == EstadoDeLaFoto.Pendiente
                    && almacen.SubidaDe(clave, id) is { Modo: EstadoDeSubida.Reanudable } subida && subida.Confirmados < subida.L)
                    await descartarParcial(id, ct);
        return tramo;
    }

    private static async Task<TramoDeEnvio> EnviarConSubidaAsync(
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
        // K2-8 — Con «paquete» en la respuesta, el receptor tiene la pieza encendida y manda él. Sin «paquete», lo de antes.
        if (respuesta.Paquete is { } paquete) return await CompletarPaqueteAsync(clave, unicas, almacen, respuesta, paquete, enviarFoto, ct);

        foreach (var id in unicas.Where(id => almacen.Estado(clave, id) == EstadoDeLaFoto.Pendiente))
        {
            var bytes = await almacen.LeerAsync(clave, id, ct);
            if (bytes is null) return new(ResultadoDeEnvio.Rechazada, MotivoPorFaltantes([id]));
            var foto = await enviarFoto(id, bytes, ct);
            if (foto.Resultado != ResultadoDeEnvio.Aceptada) return FallaDeFoto(almacen, clave, id, bytes.Length, foto, foto.Resultado);
            almacen.MarcarEnviada(clave, id);
        }

        // La carpeta (con las marcas) NO se borra acá: la borra el sincronizador después de guardar la fila como enviada.
        // Si la app se corta antes, el próximo intento ve todas las fotos como enviadas y la fila sale aceptada.
        return respuesta with { Detalle = $"{respuesta.Detalle} + {unicas.Count} foto(s)" };
    }

    /// <summary>
    /// K2-1, K2-8 — La regla del paquete completo, del lado del teléfono:
    ///   1. Se sube sólo lo que el servidor nombra en «faltan», aunque tenga su marca .ok (el servidor manda).
    ///   2. Lo aceptado deja su marca y el archivo se guarda hasta el Completo (K2-1): el servidor puede volver a pedirlo.
    ///   3. La última palabra es el paquete de la última respuesta: Completo o CerradoSinAdjunto, Aceptada (la fila pasa a
    ///      Enviada); Incompleto, <see cref="ResultadoDeEnvio.Incompleto"/> (sigue pendiente sin contar intento, K2-7);
    ///      CartaMuerta, Rechazada. K3 3: VersionRetirada sube lo que nombra «faltan», como Incompleto, y con «faltan»
    ///      vacío termina en <see cref="ResultadoDeEnvio.EnRevision"/> (antes iba a Rechazada).
    ///   4. Un adjunto que el receptor no acepta porque no coincide con el manifiesto (422 con el paquete aún incompleto)
    ///      se reintenta con el backoff de siempre: el rechazo es del adjunto, no de la fila.
    ///   5. Un adjunto que el servidor pide y ya no está en el teléfono rechaza la fila con su motivo, como la regla 1 de
    ///      <see cref="EnviarAsync"/>: reintentar no lo trae, y el administrador puede cerrarla sin él.
    /// </summary>
    private static async Task<TramoDeEnvio> CompletarPaqueteAsync(
        string clave,
        IReadOnlyList<string> unicas,
        AlmacenDeFotos almacen,
        TramoDeEnvio respuesta,
        RespuestaDelPaquete paquete,
        Func<string, byte[], CancellationToken, Task<TramoDeEnvio>> enviarFoto,
        CancellationToken ct)
    {
        var subidas = 0;
        foreach (var id in unicas)
        {
            // Completo, cerrado o rechazado: no se sube más. K3 3: la versión retirada sube lo que falta, como siempre.
            if (paquete.Estado is not (EstadoDelPaquete.Incompleto or EstadoDelPaquete.VersionRetirada)) break;
            if (!paquete.Faltan.Contains(id, StringComparer.Ordinal)) continue;
            var bytes = await almacen.LeerAsync(clave, id, ct);
            if (bytes is null) return new(ResultadoDeEnvio.Rechazada, MotivoPorFaltantes([id])) { Paquete = paquete };
            var foto = await enviarFoto(id, bytes, ct);
            if (foto.Paquete is { } nuevo) paquete = nuevo;
            if (foto.Resultado is not (ResultadoDeEnvio.Aceptada or ResultadoDeEnvio.EnRevision))
            {
                var resultado = foto.Resultado == ResultadoDeEnvio.Rechazada && foto.Paquete?.Estado == EstadoDelPaquete.Incompleto
                    ? ResultadoDeEnvio.Reintentar
                    : foto.Resultado;
                return FallaDeFoto(almacen, clave, id, bytes.Length, foto, resultado);
            }
            almacen.MarcarEnviada(clave, id, conservar: true);
            subidas++;
        }

        // Las que el servidor ya tiene (no están en «faltan») quedan marcadas, con su archivo guardado.
        foreach (var id in unicas.Where(id => !paquete.Faltan.Contains(id, StringComparer.Ordinal)
                                              && almacen.Estado(clave, id) == EstadoDeLaFoto.Pendiente))
            almacen.MarcarEnviada(clave, id, conservar: true);

        var detalle = $"{respuesta.Detalle} + {subidas} foto(s); paquete {paquete.Estado}"
                      + (paquete.Faltan.Count > 0 ? $", faltan {string.Join(", ", paquete.Faltan)}" : "");
        var final = Termina(paquete.Estado) ? ResultadoDeEnvio.Aceptada
            : paquete.Estado == EstadoDelPaquete.Incompleto ? ResultadoDeEnvio.Incompleto
            : paquete.Estado == EstadoDelPaquete.VersionRetirada
                ? (paquete.Faltan.Count == 0 ? ResultadoDeEnvio.EnRevision : ResultadoDeEnvio.Incompleto)
            : ResultadoDeEnvio.Rechazada;
        return new(final, detalle) { Paquete = paquete };
    }
}
