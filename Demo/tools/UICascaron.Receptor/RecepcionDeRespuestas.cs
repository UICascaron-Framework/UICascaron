using System.Text.Json;
using UICascaron.Core.Contracts;
using UICascaron.Core.Contracts.Encuestas;
using UICascaron.Core.Update;

namespace UICascaron.Receptor;

/// <summary>
/// POST /respuestas — recibe lo que envía el outbox del cascarón (P5, P13). Las reglas, en orden:
///
///   1. Idempotencia (P5, P13.6): la clave de idempotencia identifica la respuesta. Si la misma respuesta llega
///      dos veces (el teléfono no supo si la primera llegó), se contesta igual que la primera vez y no se duplica.
///   2. Concurrencia (D-04 = versión + 412): cada respuesta guardada tiene una versión, que viaja como ETag.
///      Para MODIFICAR una respuesta ya recibida hay que mandar If-Match con esa versión:
///        — sin If-Match y con otro contenido → 428 (hace falta If-Match);
///        — con un If-Match viejo → 412 (alguien la cambió antes: «último gana» no es el default).
///   3. Definición (P13.4): se acepta si la definición con que se tomó está publicada y no retirada, aunque ya
///      haya una más nueva. Si nunca se publicó, o los valores no cumplen esa definición, va a CARTA MUERTA: se
///      guarda, visible, y se contesta 422 para que el teléfono la muestre. ADR-0004, K3 3 — Si está retirada (P13.5)
///      y los valores cumplen la versión con que se tomó, NO es carta muerta: se guarda como VersionRetirada y se
///      contesta 202 («recibida, en revisión»); la decide el administrador (POST /respuestas/{clave}/decision).
///   4. P13.10: la versión de CONTENIDO con que se tomó no se mira. Retirar un contenido no rechaza respuestas.
///
/// Códigos: 201 creada · 200 repetida o modificada · 202 versión retirada, en revisión · 400 mal formada · 403 de otra identidad (corrector E03) ·
/// 412 / 428 concurrencia · 422 carta muerta.
///
/// ADR-0004, K2-8 y K2-9 — Con la pieza del paquete completo encendida (ReglaDelPaqueteCompleto.cs):
///   — la contestación suma «paquete» = {estado, faltan}; los códigos no cambian (un Incompleto sigue siendo 201/200);
///   — cada pedido del dueño deja el último contacto del teléfono (respuesta 13 del PO);
///   — GET /respuestas suma «completas», «incompletas» y «paquetes» (clave → estado) sin cambiar «aceptadas»;
///   — GET /respuestas/incompletas: lo que le falta a cada una y la marca «trabado»;
///   — POST /respuestas/{clave}/cierre {motivo, firma}: el cierre a mano como CerradoSinAdjunto (respuesta 14 del PO).
/// ADR-0004, K3 3 — POST /respuestas/{clave}/decision {decision: aceptar | rechazar, motivo, firma}: el administrador decide
/// una VersionRetirada (con la pieza encendida o apagada); GET /respuestas las lista aparte en «versionRetirada».
/// </summary>
internal static class RecepcionDeRespuestas
{
    /// <param name="conAutenticacion">Con --ingreso-api (ADR-0002) o --oidc-emisor, POST /respuestas exige un token válido (401 si no) y
    /// guarda el «sub» como dueño de la respuesta (P4).</param>
    /// <param name="regla">ADR-0004, K2-8 — La pieza del paquete completo; null = encendida con la cifra por defecto.</param>
    public static void Mapear(WebApplication app, AlmacenDeRespuestas almacen, RegistroDeDefiniciones registro, IReloj reloj, bool conAutenticacion = false,
        ReglaDelPaqueteCompleto? regla = null, SubidasPorPartes? subidas = null)
    {
        var paquete = regla ?? ReglaDelPaqueteCompleto.PorDefecto;
        // ADR-0004, K2-12 — Cuando una respuesta PASA a VersionRetirada o CartaMuerta, lo parcial de sus adjuntos se borra.
        void AlPasarA(EstadoDeRecepcion? antes, RespuestaRecibida? despues)
        {
            if (despues is { Estado: EstadoDeRecepcion.VersionRetirada or EstadoDeRecepcion.CartaMuerta } && despues.Estado != antes)
                subidas?.DescartarClave(despues.Clave);
        }
        // Respuesta 13 del PO — Con la pieza encendida, cada pedido del dueño deja el último contacto del teléfono.
        DateTimeOffset? Contacto(RespuestaRecibida r, DateTimeOffset ahora) => paquete.Encendida ? ahora : r.UltimoContacto;

        var recepcion = app.MapPost("/respuestas", async (HttpContext http, ILogger<Program> log) =>
        {
            // P4 — La identidad del dueño: el «sub» del token ya validado (firma, iss, aud, exp).
            var dueno = http.User.FindFirst("sub")?.Value;
            var usuario = http.User.FindFirst("preferred_username")?.Value;

            EnvioDeRespuesta? envio;
            try
            {
                envio = await JsonSerializer.DeserializeAsync<EnvioDeRespuesta>(http.Request.Body, JsonDelContrato.Opciones);
            }
            catch (JsonException e)
            {
                return Problema(400, $"el cuerpo no es un envío de respuesta: {e.Message}");
            }
            if (envio is null || string.IsNullOrWhiteSpace(envio.ClaveIdempotencia) || envio.Valores is null)
                return Problema(400, "faltan claveIdempotencia o valores");

            // La clave también puede venir en el encabezado estándar; si viene, tiene que coincidir.
            var encabezado = http.Request.Headers["Idempotency-Key"].ToString();
            if (encabezado.Length > 0 && encabezado != envio.ClaveIdempotencia)
                return Problema(400, "Idempotency-Key no coincide con claveIdempotencia");

            var ifMatch = http.Request.Headers.IfMatch.ToString();
            var clasificacion = Clasificar(envio, registro);
            var ahora = reloj.Ahora;
            var cuerpo = JsonDelContrato.Escribir(envio);
            EstadoDeRecepcion? antes = null;

            var (status, guardada, duplicada) = almacen.Con<(int Status, RespuestaRecibida? Guardada, bool Duplicada)>(respuestas =>
            {
                if (respuestas.TryGetValue(envio.ClaveIdempotencia, out var existente))
                {
                    antes = existente.Estado;
                    // Corrector E03 — Una respuesta sólo la toca su dueño: otra identidad (otro «sub») recibe 403, ni
                    // reenvío ni modificación. Sin --oidc-emisor los dos dueños son null y no cambia nada (A1–A3).
                    if (!string.Equals(existente.Dueno, dueno, StringComparison.Ordinal))
                        return ((403, null, false), false);

                    if (ifMatch.Length == 0)
                    {
                        if (JsonDelContrato.Escribir(existente.Envio) != cuerpo)
                            return ((428, existente, false), false);

                        // 1. La misma respuesta otra vez: se cuenta y se contesta lo mismo que la primera vez.
                        var repetida = existente with { Reenvios = existente.Reenvios + 1, UltimoContacto = Contacto(existente, ahora) };
                        respuestas[repetida.Clave] = repetida;
                        return ((StatusDe(repetida, 200), repetida, true), true);
                    }

                    if (!Coincide(ifMatch, existente.Version))
                        return ((412, existente, false), false);

                    // 2. Modificación con la versión correcta, por su dueño: la versión sube.
                    var modificada = Nueva(envio, clasificacion, existente.Version + 1, existente.RecibidaEn, ahora, existente.Reenvios) with
                    {
                        Dueno = existente.Dueno,
                        Usuario = existente.Usuario ?? usuario,
                        FotosRecibidas = existente.FotosRecibidas,
                        UltimoContacto = Contacto(existente, ahora),
                        Cierre = existente.Cierre,
                        // K3 3 — Si vuelve a caer en una versión retirada, es contenido nuevo: hace falta otra decisión.
                        Decision = clasificacion.Estado == EstadoDeRecepcion.VersionRetirada ? null : existente.Decision
                    };
                    respuestas[modificada.Clave] = modificada;
                    return ((StatusDe(modificada, 200), modificada, false), true);
                }

                // If-Match sobre algo que no existe no se cumple nunca (RFC 9110 §13.1.1).
                if (ifMatch.Length > 0) return ((412, null, false), false);

                var creada = Nueva(envio, clasificacion, 1, ahora, null, 0) with { Dueno = dueno, Usuario = usuario };
                creada = creada with { UltimoContacto = Contacto(creada, ahora) };
                respuestas[creada.Clave] = creada;
                return ((StatusDe(creada, 201), creada, false), true);
            });
            AlPasarA(antes, guardada);

            // K3 3 — La bitácora nombra la clave, la versión de la definición y el estado con que quedó.
            log.LogInformation("respuestas: {Clave} {Encuesta} v{Version} → {Status} {Estado}{Duplicada}{Dueno}",
                envio.ClaveIdempotencia, envio.EncuestaId, envio.VersionDefinicion, status, guardada?.Estado.ToString() ?? "sin guardar", duplicada ? " (repetida, no se duplicó)" : "",
                dueno is null ? "" : $" dueño {usuario ?? "?"} ({dueno})");

            return status switch
            {
                403 => Problema(403, "la respuesta con esa clave es de otra identidad"),
                428 => Problema(428, "ya existe una respuesta con esa clave y otro contenido: para modificarla mandá If-Match con su versión (ETag)", guardada),
                412 => Problema(412, guardada is null
                    ? "If-Match sobre una respuesta que no existe"
                    : $"If-Match no coincide: la versión actual es {guardada.Version}", guardada),
                _ => Respuesta(http, status, guardada!, duplicada, paquete.Contestar(guardada))
            };
        });

        if (conAutenticacion) recepcion.RequireAuthorization(AutenticacionDelReceptor.PoliticaDeSubida);

        // Corrector E03 — Con autenticación (--ingreso-api o --oidc-emisor), GET /respuestas* exige token y muestra sólo las respuestas de ese «sub»
        // (clave, versión y valores ajenos daban lo necesario para pisarlas). El operador lee el almacén
        // (salida/receptor/respuestas.json; «guion.sh respuestas» lo hace así en modo Oidc).
        var listado = app.MapGet("/respuestas", (HttpContext http) =>
        {
            var todas = almacen.Todas().Where(r => !conAutenticacion || r.Dueno == http.User.FindFirst("sub")?.Value).ToList();
            var ahora = reloj.Ahora;
            // K2-9 — «aceptadas» no cambia de sentido; «completas» (Completo y CerradoSinAdjunto) es lo que cuenta en
            // totales y exportes (respuesta 12 del PO) y un incompleto se ve marcado aparte. Apagada, como antes.
            return Results.Json(new
            {
                aceptadas = todas.Where(r => r.Estado == EstadoDeRecepcion.Aceptada),
                cartaMuerta = todas.Where(r => r.Estado == EstadoDeRecepcion.CartaMuerta),
                // K3 3 — Las de una versión retirada, aparte: en revisión, fuera de «aceptadas» y de «completas».
                versionRetirada = todas.Where(r => r.Estado == EstadoDeRecepcion.VersionRetirada),
                reenviosQueNoSeDuplicaron = todas.Sum(r => r.Reenvios),
                completas = paquete.Encendida ? todas.Where(ReglaDelPaqueteCompleto.Cuenta) : null,
                incompletas = paquete.Encendida ? Incompletas(todas, paquete, ahora) : null,
                paquetes = paquete.Encendida ? todas.ToDictionary(r => r.Clave, ReglaDelPaqueteCompleto.Estado) : null
            }, JsonDelContrato.Opciones);
        });
        // K2-8, respuesta 13 del PO — La vista de incompletos: lo que le falta a cada uno y «trabado» desde el último contacto.
        var incompletas = app.MapGet("/respuestas/incompletas", (HttpContext http) =>
            paquete.Encendida
                ? Results.Json(Incompletas(almacen.Todas().Where(r => !conAutenticacion || r.Dueno == http.User.FindFirst("sub")?.Value), paquete, reloj.Ahora),
                    JsonDelContrato.Opciones)
                : Results.NotFound());
        // Respuesta 14 del PO — El cierre a mano de un incompleto, con motivo y firma. El receptor no tiene un rol de
        // administración: lo protege lo mismo que los listados (con cuentas, sólo el dueño de la respuesta; ajena = 404).
        var cierre = app.MapPost("/respuestas/{clave}/cierre", async (string clave, HttpContext http, ILogger<Program> log) =>
        {
            if (!paquete.Encendida) return Results.NotFound();
            PedidoDeCierre? pedido;
            try
            {
                pedido = await JsonSerializer.DeserializeAsync<PedidoDeCierre>(http.Request.Body, JsonDelContrato.Opciones);
            }
            catch (JsonException e)
            {
                return Problema(400, $"el cuerpo no es un cierre {{motivo, firma}}: {e.Message}");
            }
            var dueno = http.User.FindFirst("sub")?.Value;
            var (status, detalle, cerrada) = almacen.Con<(int, string, RespuestaRecibida?)>(respuestas =>
            {
                if (!respuestas.TryGetValue(clave, out var r) || conAutenticacion && r.Dueno != dueno) return ((404, "no hay una respuesta con esa clave", null), false);
                var resultado = paquete.Cerrar(r, pedido?.Motivo, pedido?.Firma, reloj.Ahora);
                if (resultado.Cerrada is { } c) respuestas[clave] = c;
                return (resultado, resultado.Cerrada is not null);
            });
            log.LogInformation("cierre: {Clave} → {Status} {Detalle}", clave, status, detalle);
            return cerrada is null
                ? Problema(status, detalle)
                : Results.Json(new { clave, detalle, cierre = cerrada.Cierre, paquete = paquete.Contestar(cerrada) }, JsonDelContrato.Opciones);
        });

        // ADR-0004, K3 3 — La decisión del administrador sobre una VersionRetirada, con el patrón del cierre: motivo y firma
        // (400), ya decidida u otro estado (409), ajena = 404. No depende de la pieza: con la pieza apagada también hay 202.
        var decision = app.MapPost("/respuestas/{clave}/decision", async (string clave, HttpContext http, ILogger<Program> log) =>
        {
            PedidoDeDecision? pedido;
            try
            {
                pedido = await JsonSerializer.DeserializeAsync<PedidoDeDecision>(http.Request.Body, JsonDelContrato.Opciones);
            }
            catch (JsonException e)
            {
                return Problema(400, $"el cuerpo no es una decisión {{decision, motivo, firma}}: {e.Message}");
            }
            var dueno = http.User.FindFirst("sub")?.Value;
            var (status, detalle, decidida) = almacen.Con<(int, string, RespuestaRecibida?)>(respuestas =>
            {
                if (!respuestas.TryGetValue(clave, out var r) || conAutenticacion && r.Dueno != dueno) return ((404, "no hay una respuesta con esa clave", null), false);
                var resultado = ReglaDelPaqueteCompleto.Decidir(r, pedido?.Decision, pedido?.Motivo, pedido?.Firma, reloj.Ahora);
                if (resultado.Decidida is { } d) respuestas[clave] = d;
                return (resultado, resultado.Decidida is not null);
            });
            AlPasarA(EstadoDeRecepcion.VersionRetirada, decidida);
            log.LogInformation("decisión: {Clave} v{Version} → {Status} {Estado} {Detalle}", clave, decidida?.Envio.VersionDefinicion, status,
                decidida?.Estado.ToString() ?? "sin cambio", detalle);
            return decidida is null
                ? Problema(status, detalle)
                : Results.Json(new { clave, detalle, estado = decidida.Estado, decision = decidida.Decision, paquete = paquete.Contestar(decidida) },
                    JsonDelContrato.Opciones);
        });

        // 07 §2.6, el PO 20/12/2026 — La anulación de una respuesta, con el patrón del cierre (misma autenticación; ajena
        // o todavía sin llegar = 404, y el teléfono reintenta). Se guarda junto a la respuesta, sin borrar nada. La misma
        // otra vez: 200 «repetida»; la misma con reemplazadaPor nuevo: 200 «completada»; otro motivo: 409.
        var anulacion = app.MapPost("/respuestas/{clave}/anulacion", async (string clave, HttpContext http, ILogger<Program> log) =>
        {
            UICascaron.Core.Outbox.CuerpoDeAnulacion? pedido;
            try
            {
                pedido = await JsonSerializer.DeserializeAsync<UICascaron.Core.Outbox.CuerpoDeAnulacion>(http.Request.Body, JsonDelContrato.Opciones);
            }
            catch (JsonException e)
            {
                return Problema(400, $"el cuerpo no es una anulación {{codigo, texto?, el, reemplazadaPor?, firma}}: {e.Message}");
            }
            if (UICascaron.Core.Outbox.AnulacionDeEnvio.ErrorDelCodigo(pedido?.Codigo) is { } error) return Problema(400, error);
            if (string.IsNullOrWhiteSpace(pedido!.Firma) || pedido.El <= 0) return Problema(400, "la anulación no trae firma o momento (el)");
            var dueno = http.User.FindFirst("sub")?.Value;
            var (status, detalle) = almacen.Con<(int, string)>(respuestas =>
            {
                if (!respuestas.TryGetValue(clave, out var r) || conAutenticacion && r.Dueno != dueno) return ((404, "no hay una respuesta con esa clave"), false);
                if (r.Anulacion is { } previa)
                {
                    if (previa.Codigo != pedido.Codigo || previa.Texto != pedido.Texto) return ((409, "ya está anulada con otro motivo"), false);
                    if (pedido.ReemplazadaPor is null || pedido.ReemplazadaPor == previa.ReemplazadaPor) return ((200, "repetida"), false);
                    if (previa.ReemplazadaPor is not null) return ((409, "ya informa otra que la reemplaza"), false);
                    respuestas[clave] = r with { Anulacion = previa with { ReemplazadaPor = pedido.ReemplazadaPor } };
                    return ((200, "completada"), true);
                }
                respuestas[clave] = r with { Anulacion = new(pedido.Codigo, pedido.Texto, pedido.El, pedido.ReemplazadaPor, pedido.Firma, reloj.Ahora) };
                return ((200, "anulada"), true);
            });
            log.LogInformation("anulación: {Clave} ({Codigo}) → {Status} {Detalle}", clave, pedido.Codigo, status, detalle);
            return status == 200 ? Results.Json(new { clave, detalle }, JsonDelContrato.Opciones) : Problema(status, detalle);
        });

        var una = app.MapGet("/respuestas/{clave}", (string clave, HttpContext http) =>
        {
            var encontrada = almacen.Todas().FirstOrDefault(r => r.Clave == clave);
            // Ajena = como si no existiera: no se confirma ni que la clave existe.
            if (encontrada is null || conAutenticacion && encontrada.Dueno != http.User.FindFirst("sub")?.Value) return Results.NotFound();
            http.Response.Headers.ETag = Etiqueta(encontrada.Version);
            return Results.Json(encontrada, JsonDelContrato.Opciones);
        });

        if (conAutenticacion)
        {
            listado.RequireAuthorization(AutenticacionDelReceptor.Politica);
            incompletas.RequireAuthorization(AutenticacionDelReceptor.Politica);
            cierre.RequireAuthorization(AutenticacionDelReceptor.PoliticaDeSubida);
            // 07 §2.9 — La anulación lleva la misma autenticación que el cierre: es una fila del outbox más, y el trabajo de
            // fondo la sube con la credencial del teléfono (el PO, 21/12/2026, K3 1).
            anulacion.RequireAuthorization(AutenticacionDelReceptor.PoliticaDeSubida);
            decision.RequireAuthorization(AutenticacionDelReceptor.Politica);
            una.RequireAuthorization(AutenticacionDelReceptor.Politica);
        }
    }

    private sealed record Clasificacion(EstadoDeRecepcion Estado, string? Motivo, IReadOnlyDictionary<string, string>? Errores, string? Aviso);

    private static Clasificacion Clasificar(EnvioDeRespuesta envio, RegistroDeDefiniciones registro)
    {
        var consulta = registro.Buscar(envio.Definicion);
        switch (consulta.Situacion)
        {
            case RegistroDeDefiniciones.Situacion.NoPublicada:
                return new(EstadoDeRecepcion.CartaMuerta, $"la definición {envio.EncuestaId} v{envio.VersionDefinicion} no está publicada", null, null);
        }

        var errores = ValidacionDeValores.Validar(consulta.Definicion!, envio.Valores);
        if (errores.Count > 0)
            return new(EstadoDeRecepcion.CartaMuerta, $"los valores no cumplen la definición v{envio.VersionDefinicion}", errores, null);

        // ADR-0004, K3 3 — Retirada, pero los valores cumplen la versión con que se tomó: en revisión, no carta muerta.
        if (consulta.Situacion == RegistroDeDefiniciones.Situacion.Retirada)
            return new(EstadoDeRecepcion.VersionRetirada,
                $"la definición {envio.EncuestaId} v{envio.VersionDefinicion} se retiró el {consulta.RetiroEl:yyyy-MM-dd} (P13.5): en revisión del administrador", null, null);

        var aviso = consulta.RetiroEl is { } fecha ? $"esta versión de la definición se retira el {fecha:yyyy-MM-dd}" : null;
        return new(EstadoDeRecepcion.Aceptada, null, null, aviso);
    }

    private static RespuestaRecibida Nueva(EnvioDeRespuesta envio, Clasificacion c, int version, DateTimeOffset recibidaEn, DateTimeOffset? modificadaEn, int reenvios) =>
        new(envio.ClaveIdempotencia, version, c.Estado, c.Motivo, c.Errores, c.Aviso, recibidaEn, modificadaEn, reenvios, envio);

    /// <summary>422 carta muerta; K3 3 — 202 «recibida, en revisión» para una VersionRetirada, también al repetirla.</summary>
    private static int StatusDe(RespuestaRecibida r, int siAceptada) =>
        r.Estado switch
        {
            EstadoDeRecepcion.CartaMuerta => 422,
            EstadoDeRecepcion.VersionRetirada => 202,
            _ => siAceptada
        };

    /// <summary>K2-8, respuesta 13 del PO — Un renglón de la vista de incompletos.</summary>
    private sealed record Incompleta(string Clave, string EncuestaId, DateTimeOffset RecibidaEn, DateTimeOffset UltimoContacto, IReadOnlyList<string> Faltan, bool Trabado);

    /// <summary>Respuesta 14 del PO — El cuerpo del cierre a mano.</summary>
    private sealed record PedidoDeCierre(string? Motivo, string? Firma);

    /// <summary>ADR-0004, K3 3 — El cuerpo de la decisión del administrador.</summary>
    private sealed record PedidoDeDecision(string? Decision, string? Motivo, string? Firma);

    private static List<Incompleta> Incompletas(IEnumerable<RespuestaRecibida> respuestas, ReglaDelPaqueteCompleto regla, DateTimeOffset ahora) =>
        [.. respuestas.Where(r => ReglaDelPaqueteCompleto.Estado(r) == EstadoDelPaquete.Incompleto)
            .Select(r => new Incompleta(r.Clave, r.Envio.EncuestaId, r.RecibidaEn, r.UltimoContacto ?? r.RecibidaEn,
                ReglaDelPaqueteCompleto.Faltan(r), regla.Trabado(r, ahora)))];

    private static IResult Respuesta(HttpContext http, int status, RespuestaRecibida r, bool duplicada, RespuestaDelPaquete? paquete)
    {
        http.Response.Headers.ETag = Etiqueta(r.Version);
        if (status == 201) http.Response.Headers.Location = $"/respuestas/{Uri.EscapeDataString(r.Clave)}";
        return Results.Json(new
        {
            clave = r.Clave,
            estado = r.Estado,
            dueno = r.Dueno,
            version = r.Version,
            duplicada,
            motivo = r.Motivo,
            errores = r.Errores,
            aviso = r.Aviso,
            paquete
        }, JsonDelContrato.Opciones, statusCode: status);
    }

    private static IResult Problema(int status, string detalle, RespuestaRecibida? actual = null) =>
        Results.Json(new { status, detalle, versionActual = actual?.Version }, JsonDelContrato.Opciones, statusCode: status);

    private static string Etiqueta(int version) => $"\"{version}\"";

    /// <summary>
    /// If-Match: una lista de ETags («"3"», «W/"3"»). Corrector E03 — «*» NO se acepta: modificar exige conocer la
    /// versión (D-04); con «*» cualquiera pisaba sin haber leído.
    /// </summary>
    private static bool Coincide(string ifMatch, int version) =>
        ifMatch.Split(',').Select(e => e.Trim().Replace("W/", "", StringComparison.Ordinal).Trim('"'))
                  .Contains(version.ToString(System.Globalization.CultureInfo.InvariantCulture));
}
