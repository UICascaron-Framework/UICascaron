using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using UICascaron.Core.Fotos;

namespace UICascaron.Core.Outbox;

/// <summary>
/// ADR-0004, K2-12, K3 8 — Qué adjuntos van por la subida reanudable, fijado al compilar:
///   -p:FcReanudableTipos=video     lista separada por comas; compara por el prefijo del tipo MIME («video» toma
///                                  video/mp4); vacía, apagada
///   -p:FcReanudableParteKiB=4096   bytes de cada parte, en KiB
/// Un adjunto va por partes si su tipo está en la lista y sus bytes superan una parte; si no, por el PUT entero de siempre.
/// 4 MiB es un valor inicial: queda bajo el techo de 10 MB por pedido del receptor y una parte perdida cuesta poco. Se fija
/// con la regla parte ≤ (subida p10 medida × tope del adjunto) / 2 cuando haya medida (con 256 kbit/s, 1 MiB).
/// </summary>
public sealed record ConfiguracionReanudable(IReadOnlyList<string> Tipos, int ParteBytes)
{
    public const string TiposPorDefecto = "video";
    public const int ParteKiBPorDefecto = 4096;

    /// <summary>La lista de tipos y el tamaño de la parte como vienen de las propiedades; vacía o «ninguno», apagada.</summary>
    public static ConfiguracionReanudable Leer(string? tipos, string? parteKiB)
    {
        var lista = (tipos ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(t => !t.Equals("ninguno", StringComparison.OrdinalIgnoreCase)).ToArray();
        var kib = int.TryParse(parteKiB, NumberStyles.Integer, CultureInfo.InvariantCulture, out var k) && k is > 0 and <= 1024 * 1024
            ? k : ParteKiBPorDefecto;
        return new(lista, kib * 1024);
    }

    /// <summary>Si un adjunto de ese tipo y esos bytes va por la subida reanudable.</summary>
    public bool Aplica(string tipo, long bytes) =>
        bytes > ParteBytes && Tipos.Any(t => tipo.StartsWith(t, StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// ADR-0004, K2-12 (Propuesta §3.4) — La subida reanudable de un adjunto, debajo de su PUT e invisible para el contenido.
/// Contrato con el receptor sobre <c>R = respuestas/{clave}/adjuntos/{id}/subida</c> (nombres de encabezados del borrador del IETF -16):
///   HEAD R                         200 + Upload-Offset (lo confirmado), Upload-Length y, si ya está entero,
///                                  Upload-Complete: ?1; 404 = receptor sin la ruta o adjunto fuera del manifiesto, y
///                                  405 o 501 = receptor que no conoce la ruta (ASP.NET contesta 405 a un HEAD sin
///                                  endpoint, medido en el emulador): el adjunto va por el PUT entero y no se insiste
///                                  (queda en modo «entero»)
///   PUT R + Content-Range a-b/L    204 + Upload-Offset = b+1; la última parte contesta como el PUT entero (201 con el
///                                  paquete de K2-8); 409 = a no es lo confirmado: se corrige con un HEAD; 422 = la
///                                  huella del archivo no coincide: vuelve a 0 y cuenta un intento
///   DELETE R                       204; el receptor borra lo parcial (si falla, no se reintenta)
/// La verdad es el HEAD: cada intento (al arrancar, después de un error o de un cambio de red, K2-5) empieza con un HEAD y
/// sigue desde su Upload-Offset, diga lo que diga lo guardado. Un intento es un ciclo HEAD + partes hasta que algo corta.
/// K2-4 — Cada parte lleva el tope del adjunto calculado con SUS bytes y el vigía de «sin avance»; el HEAD, el tope del JSON.
/// </summary>
public sealed class SubidaReanudable(
    ConfiguracionReanudable configuracion,
    Func<HttpClient> http,
    Func<CancellationToken> corteDeRed,
    Action<string> bitacora,
    Func<long, TimeSpan>? topeDeLaParte = null)
{
    /// <summary>Cuántas veces un 409 se corrige con un HEAD dentro de un mismo intento antes de cortarlo.</summary>
    public const int CorreccionesPorIntento = 3;

    private readonly Func<long, TimeSpan> _tope = topeDeLaParte ?? TopesDelEnvio.TopeDelAdjunto;

    public ConfiguracionReanudable Configuracion => configuracion;

    public static string RutaDeSubida(string clave, string id) =>
        $"respuestas/{Uri.EscapeDataString(clave)}/adjuntos/{Uri.EscapeDataString(id)}/subida";

    /// <summary>
    /// Sube <paramref name="bytes"/> por partes. Devuelve null si el adjunto va por el PUT entero (tipo no activado,
    /// adjunto chico o modo «entero» por un 404 en el HEAD); si no, cómo terminó el intento, como el PUT entero.
    /// </summary>
    public Task<TramoDeEnvio?> SubirAsync(AlmacenDeFotos almacen, string clave, string id, string tipo, byte[] bytes,
        string? token, CancellationToken ct) =>
        SubirConAutorizacionAsync(almacen, clave, id, tipo, bytes, Bearer(token), ct);

    /// <summary>
    /// Lo mismo con otra autorización: la credencial del teléfono («Equipo …», el PO, 21/12/2026, K3 1) en lugar del token
    /// de la sesión, para el envío con la app cerrada.
    /// </summary>
    public async Task<TramoDeEnvio?> SubirConAutorizacionAsync(AlmacenDeFotos almacen, string clave, string id, string tipo, byte[] bytes,
        AuthenticationHeaderValue? autorizacion, CancellationToken ct)
    {
        if (!configuracion.Aplica(tipo, bytes.LongLength)) return null;
        long largo = bytes.LongLength;
        var huella = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        var guardado = almacen.SubidaDe(clave, id);
        if (guardado is { Modo: EstadoDeSubida.Entero } && guardado.L == largo && guardado.Sha256 == huella) return null;
        var estado = guardado is { Modo: EstadoDeSubida.Reanudable } && guardado.L == largo && guardado.Sha256 == huella
            ? guardado : new EstadoDeSubida(EstadoDeSubida.Reanudable, 0, 0, largo, huella);

        var corte = corteDeRed();
        var correcciones = 0;
        var cabeza = await HeadAsync(clave, id, autorizacion, corte, ct);
        while (true)
        {
            if (cabeza.Tramo is { } fallaDelHead) return fallaDelHead;
            if (cabeza.Codigo is 404 or 405 or 501)
            {
                almacen.GuardarSubida(clave, id, estado with { Modo = EstadoDeSubida.Entero, Confirmados = 0 });
                bitacora($"red: adjunto {id} sin subida reanudable en el receptor (HEAD {cabeza.Codigo}): va por el PUT entero");
                return null;
            }

            // La verdad es el HEAD: se sigue desde su Upload-Offset, aunque lo guardado diga otra cosa.
            var desde = Math.Clamp(cabeza.Offset ?? 0, 0, largo);
            estado = estado with { Confirmados = desde };
            almacen.GuardarSubida(clave, id, estado);
            bitacora($"red: adjunto {id} reanuda desde el HEAD: {desde}/{largo} confirmados");

            // Ya está entero en el receptor (se perdió la contestación de la última parte): se reenvía la última parte
            // para recibir el paquete (200 «repetida», idempotencia de hoy).
            if (cabeza.Completo || desde >= largo) desde = Math.Max(0, (largo - 1) / configuracion.ParteBytes * configuracion.ParteBytes);

            var parte = await PartesAsync(almacen, clave, id, bytes, estado, desde, autorizacion, corte, ct);
            if (parte.Tramo is { } fin) return fin;
            // 409: lo que el teléfono creía confirmado no es lo del receptor. Se corrige con un HEAD, pocas veces por intento.
            if (++correcciones > CorreccionesPorIntento)
                return new(ResultadoDeEnvio.Reintentar, $"adjunto {id}: el receptor contestó 409 {correcciones} veces seguidas");
            cabeza = await HeadAsync(clave, id, autorizacion, corte, ct);
            if (cabeza.Completo && parte.Repetida)
                return null;   // el receptor lo tiene entero y no da el paquete por partes: el PUT entero lo iguala (idempotente)
        }
    }

    /// <summary>K2-12 — DELETE de lo parcial: cuando la fila pasa a carta muerta o a versión retirada. Si falla, no se reintenta.</summary>
    public Task DescartarAsync(string clave, string id, string? token, CancellationToken ct) =>
        DescartarConAutorizacionAsync(clave, id, Bearer(token), ct);

    /// <summary>El DELETE de lo parcial con otra autorización (la credencial del teléfono).</summary>
    public async Task DescartarConAutorizacionAsync(string clave, string id, AuthenticationHeaderValue? autorizacion, CancellationToken ct)
    {
        try
        {
            using var pedido = Pedido(HttpMethod.Delete, clave, id, autorizacion);
            using var vence = CancellationTokenSource.CreateLinkedTokenSource(ct);
            vence.CancelAfter(TopesDelEnvio.DelJson);
            using var respuesta = await http().SendAsync(pedido, vence.Token);
            bitacora($"red: adjunto {id} subida parcial descartada (DELETE {(int)respuesta.StatusCode})");
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            bitacora($"red: adjunto {id} DELETE de la subida parcial falló, no se reintenta: {ex.Message}");
        }
    }

    private sealed record Cabeza(int Codigo, long? Offset, bool Completo, TramoDeEnvio? Tramo);

    private sealed record FinDePartes(TramoDeEnvio? Tramo, bool Repetida);

    private async Task<Cabeza> HeadAsync(string clave, string id, AuthenticationHeaderValue? autorizacion, CancellationToken corte, CancellationToken ct)
    {
        using var pedido = Pedido(HttpMethod.Head, clave, id, autorizacion);
        using var vence = CancellationTokenSource.CreateLinkedTokenSource(ct, corte);
        vence.CancelAfter(TopesDelEnvio.DelJson);   // K2-4 — El HEAD lleva el tope corto del JSON.
        try
        {
            using var respuesta = await http().SendAsync(pedido, vence.Token);
            var codigo = (int)respuesta.StatusCode;
            if (codigo is 200 or 404 or 405 or 501) return new(codigo, Offset(respuesta), Completo(respuesta), null);
            var cuerpo = await respuesta.Content.ReadAsStringAsync(vence.Token);
            return new(codigo, null, false, EnvioConFotos.TramoDeRespuesta(codigo, cuerpo) with { Paquete = null });
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            if (corte.IsCancellationRequested)
            {
                bitacora($"red: adjunto {id} HEAD cancelado por cambio de red");
                return new(0, null, false, new(ResultadoDeEnvio.Reintentar, "HEAD cancelado por cambio de red") { CortePorCambioDeRed = true });
            }
            var motivo = vence.IsCancellationRequested ? $"HEAD sin respuesta en {TopesDelEnvio.DelJson.TotalSeconds:0} s" : ex.Message;
            bitacora($"red: adjunto {id} HEAD falló: {motivo}");
            return new(0, null, false, new(ResultadoDeEnvio.Reintentar, $"adjunto {id}: {motivo}"));
        }
    }

    /// <summary>Las partes desde <paramref name="desde"/>: un tramo final, o null + Repetida si hay que corregir con un HEAD (409).</summary>
    private async Task<FinDePartes> PartesAsync(AlmacenDeFotos almacen, string clave, string id, byte[] bytes,
        EstadoDeSubida estado, long desde, AuthenticationHeaderValue? autorizacion, CancellationToken corte, CancellationToken ct)
    {
        long largo = bytes.LongLength;
        var a = desde;
        while (true)
        {
            var b = Math.Min(a + configuracion.ParteBytes, largo) - 1;
            var tamano = b - a + 1;
            var rango = $"{a}-{b}/{largo}";
            using var vigia = new VigiaDeAvance(TopesDelEnvio.SinAvance, TimeProvider.System);
            using var pedido = Pedido(HttpMethod.Put, clave, id, autorizacion);
            pedido.Content = new ContenidoConVigia(bytes[(int)a..(int)(b + 1)], vigia);
            pedido.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            pedido.Content.Headers.ContentRange = new ContentRangeHeaderValue(a, b, largo);
            // K2-4 — El tope del adjunto calculado con los bytes de ESTA parte, y el vigía de 30 s sobre su cuerpo.
            var tope = _tope(tamano);
            using var vence = CancellationTokenSource.CreateLinkedTokenSource(ct, vigia.Token, corte);
            vence.CancelAfter(tope);
            HttpResponseMessage respuesta;
            try
            {
                respuesta = await http().SendAsync(pedido, vence.Token);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                // La parte cortada se descarta entera en el receptor: el próximo intento sigue desde el borde anterior.
                if (corte.IsCancellationRequested)
                {
                    bitacora($"red: adjunto {id} parte {rango} cancelada por cambio de red ({vigia.Bytes} de {tamano} bytes)");
                    return new(new(ResultadoDeEnvio.Reintentar, $"parte {rango} cancelada por cambio de red") { CortePorCambioDeRed = true }, false);
                }
                var motivo = vigia.Corto ? $"vigía: sin avance en {TopesDelEnvio.SinAvance.TotalSeconds:0} s"
                    : vence.IsCancellationRequested ? $"tope de la parte: {tope.TotalSeconds:0} s"
                    : ex.Message;
                bitacora($"red: adjunto {id} parte {rango} cortada, {motivo} ({vigia.Bytes} de {tamano} bytes)");
                return new(new(ResultadoDeEnvio.Reintentar, $"adjunto {id}, parte {rango}: {motivo}"), false);
            }

            using (respuesta)
            {
                var codigo = (int)respuesta.StatusCode;
                if (codigo == 204)
                {
                    var confirmados = Math.Clamp(Offset(respuesta) ?? b + 1, 0, largo);
                    estado = estado with { Confirmados = confirmados };
                    almacen.GuardarSubida(clave, id, estado);   // se persiste después de cada 204
                    bitacora($"red: adjunto {id} parte {rango} confirmada");
                    if (confirmados >= largo)
                        return new(new(ResultadoDeEnvio.Reintentar, $"adjunto {id}: 204 en la última parte, sin el paquete"), false);
                    a = confirmados;
                    continue;
                }

                var cuerpo = await respuesta.Content.ReadAsStringAsync(ct);
                if (codigo == 409)
                {
                    bitacora($"red: adjunto {id} parte {rango}: 409, el receptor tiene {Offset(respuesta)?.ToString(CultureInfo.InvariantCulture) ?? "?"}; se corrige con un HEAD");
                    return new(null, b + 1 == largo);
                }
                if (codigo == 422)
                {
                    // La huella no coincide: el receptor borró lo parcial. Vuelve a 0 y cuenta un intento (EnvioConFotos).
                    almacen.GuardarSubida(clave, id, estado with { Confirmados = 0 });
                    bitacora($"red: adjunto {id} huella no coincide (422): vuelve a 0");
                    var rechazo = EnvioConFotos.TramoDeRespuesta(codigo, cuerpo);
                    return new(rechazo with { Resultado = ResultadoDeEnvio.Reintentar }, false);
                }

                var tramo = EnvioConFotos.TramoDeRespuesta(codigo, cuerpo);
                if (codigo is >= 200 and < 300)
                {
                    almacen.GuardarSubida(clave, id, estado with { Confirmados = largo });
                    bitacora($"red: adjunto {id} parte {rango} confirmada; adjunto completo (HTTP {codigo})");
                }
                else bitacora($"red: adjunto {id} parte {rango}: HTTP {codigo}");
                return new(tramo with { Detalle = $"{tramo.Detalle} (subida reanudable, {largo} bytes)" }, false);
            }
        }
    }

    private static AuthenticationHeaderValue? Bearer(string? token) => token is null ? null : new("Bearer", token);

    private static HttpRequestMessage Pedido(HttpMethod metodo, string clave, string id, AuthenticationHeaderValue? autorizacion)
    {
        var pedido = new HttpRequestMessage(metodo, RutaDeSubida(clave, id));
        if (autorizacion is not null) pedido.Headers.Authorization = autorizacion;
        return pedido;
    }

    private static string? Encabezado(HttpResponseMessage r, string nombre) =>
        r.Headers.TryGetValues(nombre, out var v) || r.Content.Headers.TryGetValues(nombre, out v) ? v.FirstOrDefault() : null;

    private static long? Offset(HttpResponseMessage r) =>
        long.TryParse(Encabezado(r, "Upload-Offset"), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : null;

    private static bool Completo(HttpResponseMessage r) => Encabezado(r, "Upload-Complete")?.Trim() == "?1";
}
