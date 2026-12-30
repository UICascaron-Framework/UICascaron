using System.Text.Json;
using UICascaron.Core.Outbox;
using UICascaron.Core.Auth;
using UICascaron.Core.Contracts;
using UICascaron.Core.Contracts.Encuestas;
using UICascaron.Core.Contracts.Puente;
using UICascaron.Core.Fallas;
using UICascaron.Core.Fotos;
using UICascaron.Core.Red;
using UICascaron.Shell.Actualizacion;
using UICascaron.Shell.Auth;
using UICascaron.Shell.Catalogo;
using UICascaron.Shell.Data;
using UICascaron.Shell.Hosting;
using UICascaron.Shell.Red;
using UICascaron.Shell.Sync;

namespace UICascaron.Shell.Bridge;

/// <summary>
/// Atiende cada sobre que llega por <see cref="PuenteDelCascaron.Call"/>: lo valida contra la tabla de métodos del
/// contrato (Core/Contracts/Puente/TablaDeMetodos.cs) y lo resuelve. Un caso por fila de la tabla.
///
/// Validación, en orden (P3):
///   1. JSON-RPC 2.0 con id y method          → si no, PedidoInvalido (-32600) o JsonInvalido (-32700)
///   2. el mayor de «v» es el de este puente   → si no, VersionDelPuenteIncompatible (-32001)
///   3. el método está en la tabla              → si no, MetodoInexistente (-32601)
///   4. su capacidad está en el catálogo        → si no, CapacidadNoDisponible (-32002)
///   5. vienen los parámetros obligatorios      → si no, ParametrosInvalidos (-32602)
///   6. la app está bloqueada (ADR-0002, pieza A) → todo lo que no esté en PuertaDelDesbloqueo (auth.*, el saludo y el
///      aviso de listo del puente, device.info, network.status, outbox.status, actions.policy), AccionBloqueada (-32005)
///   7. si el método es una acción del negocio  → la guardia la evalúa; si no está permitida, AccionBloqueada (-32005)
///      (borrador §7: el cascarón evalúa; la interfaz sólo deshabilita el botón)
///
/// Folio 038 — Los métodos de red y acciones los resuelve Red/AtencionDeRed.cs; los auth.*, Auth/AtencionDeSesion.cs.
/// Puente 2.4 — diagnostics.lastExit y diagnostics.reportFault los resuelve la captura de fallas (Core/Fallas/).
/// camera.capture — camera.* los resuelve Catalogo/CamaraDelCascaron.cs. Con la app bloqueada responden -32005 como
/// cualquier método de datos (paso 6: no están en PuertaDelDesbloqueo).
/// </summary>
public sealed class DespachadorDelPuente(
    IDb db,
    AlmacenDeDefinicionesSqlite definiciones,
    ProveedorDelActualizador proveedor,
    ContenidoActivo contenido,
    SincronizadorDelOutbox sincronizador,
    EmisorDeEventos emisor,
    ISesionDelUsuario sesion,
    IGuardiaDeAcciones guardia,
    AtencionDeRed atencionDeRed,
    AtencionDeSesion atencionDeSesion,
    AtencionDeAcciones atencionDeAcciones,
    CamaraDelCascaron camara,
    UICascaron.Shell.Configuracion.AtencionDeConfiguracion atencionDeConfiguracion,
    AlmacenDeFotos fotos,
    CapturaDeFallas fallas,
    UICascaron.Shell.Sync.INotificacionesLocales avisos)
{
    /// <summary>Colección de documentos donde quedan las respuestas de encuesta, junto a su fila del outbox.</summary>
    public const string ColeccionDeRespuestas = "respuestas";

    /// <summary>El contenido confirmó «Listo(version)». El arranque lo usa para lanzar la consulta del canal (P2).</summary>
    public event Action<VersionSemantica>? ListoRecibido;

    /// <summary>
    /// diagnostics.open (puente 2.3): el contenido pidió la pantalla Diagnóstico desde su menú. ContenidoPage la abre en
    /// el hilo principal, igual que al tocar el aviso de carta muerta.
    /// </summary>
    public event Action? DiagnosticoPedido;

    public async Task<string> AtenderAsync(string textoDelSobre)
    {
        SobrePedido? pedido;
        try
        {
            pedido = JsonDelContrato.Leer<SobrePedido>(textoDelSobre);
        }
        catch (JsonException ex)
        {
            return Responder(Fallo("", CodigosDeError.JsonInvalido, "El sobre no es JSON válido: " + ex.Message));
        }

        var id = pedido.Id ?? "";
        try
        {
            var error = Validar(pedido);
            if (error is not null) return Responder(error);

            // ADR-0002, pieza A — Bloqueada, con cuenta o sin ella: el cascarón tapa el contenido y acá le rechaza los
            // datos. Va después de la versión, el método, la capacidad y los parámetros, y antes de la acción.
            if (PuertaDelDesbloqueo.Rechaza(pedido.Method, sesion.Actual))
                return Responder(Fallo(id, CodigosDeError.AccionBloqueada, PuertaDelDesbloqueo.Mensaje));

            var parametros = pedido.Params is { ValueKind: JsonValueKind.Object } p ? p : default;

            // Borrador §7 — La acción del negocio que ejecuta este método, si lo es, se evalúa ANTES de ejecutarla.
            // T1-6 — Las acciones de la app van por acciones.ejecutar, que dice su id en «accion».
            var accion = pedido.Method == AccionesDelFramework.MetodoEjecutar
                ? guardia.Politica.Buscar(Texto(parametros, "accion")) is { } deLaApp && !EsDelFramework(deLaApp.Id)
                    ? deLaApp
                    : throw new ArgumentException($"«{Texto(parametros, "accion")}» no es una acción declarada por la app.")
                : guardia.Politica.DelMetodo(pedido.Method);
            if (accion is not null && await guardia.EvaluarAlEjecutarAsync(accion.Id) is { Permitida: false } evaluacion)
                return Responder(Bloqueada(id, evaluacion));

            var resultado = await ResolverAsync(pedido.Method, parametros);
            return Responder(SobreRespuesta.Exito(VersionDelPuente, id, JsonSerializer.SerializeToElement(resultado, JsonDelContrato.Opciones)));
        }
        catch (ConflictoDeVersionException ex)
        {
            return Responder(Fallo(id, CodigosDeError.ConflictoDeVersion, ex.Message));
        }
        catch (UICascaron.Shell.Configuracion.ExcepcionDeAjuste ex)
        {
            // Puente 2.5 — config.set negado: AjusteFijo con data.motivo (ADR-0005, §2, configuración en dos capas; K2-15 para la configuración cerrada).
            var data = ex.Motivo is null ? (JsonElement?)null : JsonSerializer.SerializeToElement(new { motivo = ex.Motivo }, JsonDelContrato.Opciones);
            return Responder(new SobreRespuesta(SobrePedido.VersionJsonRpc, VersionDelPuente, id, Error: new ErrorDelSobre(ex.Codigo, ex.Message, data)));
        }
        catch (ExcepcionDeCapacidad ex)
        {
            // camera.capture — permiso negado (-32003) o sin cámara (-32002); el mensaje es para la persona.
            return Responder(Fallo(id, ex.Codigo, ex.Message));
        }
        catch (ExcepcionDeAutenticacion ex)
        {
            // Folio 038 — auth.* cancelado (-32006) o fallido (-32007), DISENO §6.4.
            return Responder(Fallo(id, ex.Codigo, ex.Message));
        }
        catch (Exception ex) when (ex is JsonException or FormatException or ArgumentException or KeyNotFoundException or InvalidOperationException)
        {
            return Responder(Fallo(id, CodigosDeError.ParametrosInvalidos, ex.Message));
        }
        catch (Exception ex)
        {
            Bitacora.Error($"puente {pedido.Method}", ex);
            return Responder(Fallo(id, CodigosDeError.ErrorInterno, ex.Message));
        }
    }

    private static string VersionDelPuente => ContratoDelPuente.Version.ToString();

    private static SobreRespuesta? Validar(SobrePedido pedido)
    {
        var id = pedido.Id ?? "";
        if (pedido.Jsonrpc != SobrePedido.VersionJsonRpc || string.IsNullOrEmpty(pedido.Id) || string.IsNullOrEmpty(pedido.Method))
            return Fallo(id, CodigosDeError.PedidoInvalido, "Falta jsonrpc «2.0», id o method.");

        if (!VersionSemantica.TryParse(pedido.V, out var v) || v.Mayor != ContratoDelPuente.Version.Mayor)
            return Fallo(id, CodigosDeError.VersionDelPuenteIncompatible,
                $"El contenido espera el puente «{pedido.V}» y este cascarón implementa el {ContratoDelPuente.Version}.");

        var metodo = TablaDeMetodos.Buscar(pedido.Method);
        if (metodo is null)
            return Fallo(id, CodigosDeError.MetodoInexistente, $"«{pedido.Method}» no está en la tabla de métodos.");

        if (metodo.Capacidad is { } capacidad
            && (CatalogoDeCapacidades.Buscar(capacidad) is null || !ImplementacionesDelCatalogo.Implementa(capacidad)))
            return Fallo(id, CodigosDeError.CapacidadNoDisponible, $"Este cascarón no tiene la capacidad «{capacidad}».");

        var parametros = pedido.Params is { ValueKind: JsonValueKind.Object } p ? p : default;
        foreach (var campo in metodo.Parametros.Where(c => !c.Opcional))
        {
            if (parametros.ValueKind != JsonValueKind.Object
                || !parametros.TryGetProperty(campo.Nombre, out var valor)
                || valor.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
                return Fallo(id, CodigosDeError.ParametrosInvalidos, $"Falta el parámetro «{campo.Nombre}» ({campo.Tipo}).");
        }
        return null;
    }

    private async Task<object> ResolverAsync(string metodo, JsonElement p)
    {
        // Folio 038 — Red, acciones y sesión viven en sus carpetas (DISENO §6).
        if (AtencionDeRed.Atiende(metodo)) return await atencionDeRed.ResolverAsync(metodo, p, CancellationToken.None);
        if (AtencionDeAcciones.Atiende(metodo)) return await atencionDeAcciones.ResolverAsync(metodo, p, CancellationToken.None);
        if (AtencionDeSesion.Atiende(metodo)) return await atencionDeSesion.ResolverAsync(metodo, p, CancellationToken.None);
        if (CamaraDelCascaron.Atiende(metodo)) return await camara.ResolverAsync(metodo, p, CancellationToken.None);
        if (UICascaron.Shell.Configuracion.AtencionDeConfiguracion.Atiende(metodo)) return await atencionDeConfiguracion.ResolverAsync(metodo, p, CancellationToken.None);

        switch (metodo)
        {
            // --- Arranque (P2, P3) ---
            case "bridge.handshake":
                emisor.Habilitado = true;   // desde acá el contenido ya tiene su función de eventos
                return new RespuestaDeHandshake(ContratoDelPuente.Version, CatalogoDeCapacidades.Versionadas(), ContratoDelPuente.Huella());

            case "bridge.ready":
            {
                // P2 — «Listo(version)»: borra la marca «pendiente». Sin esta llamada, el próximo arranque vuelve a previous.
                var version = VersionSemantica.Parse(Texto(p, "version"));
                var actualizador = await proveedor.ObtenerAsync();
                await actualizador.ConfirmarListoAsync(version);
                await db.AnotarVersionDeContenidoAsync(version.ToString(), "listo");
                var aceptado = version.Equals(contenido.Version);
                Bitacora.Log($"puente Listo({version}){(aceptado ? "" : $" — la activa es {contenido.Version}")}");
                ListoRecibido?.Invoke(version);
                // El contenido está a la vista aunque no pida auth.status (un contenido sin cuenta): desde acá la
                // pantalla de desbloqueo del cascarón puede ir encima (ADR-0002, pieza A).
                PresentadorDeSesion.ContenidoVisible(sesion.Actual);
                return new { aceptado };
            }

            // --- Documentos del contenido (P5) ---
            case "documents.get":
            {
                var fila = await db.ObtenerDocumentoAsync(Texto(p, "coleccion"), Texto(p, "id"));
                return fila is null ? new { } : (object)new { documento = ADocumento(fila) };
            }

            case "documents.list":
                return new { documentos = (await db.ListarDocumentosAsync(Texto(p, "coleccion"))).Select(ADocumento).ToList() };

            case "documents.put":
            {
                ColeccionDelContenido(Texto(p, "coleccion"));
                int? esperada = p.TryGetProperty("versionEsperada", out var e) && e.ValueKind == JsonValueKind.Number ? e.GetInt32() : null;
                var version = await db.GuardarDocumentoAsync(
                    Texto(p, "coleccion"), Texto(p, "id"), p.GetProperty("versionDeForma").GetInt32(),
                    p.GetProperty("json").GetRawText(), esperada);
                await AnotarFotosNombradasAsync(Texto(p, "coleccion"), Texto(p, "id"), FotosNombradas.En(p.GetProperty("json").GetRawText()));
                return new { version };
            }

            case "documents.delete":
            {
                ColeccionDelContenido(Texto(p, "coleccion"));
                var borrado = await db.BorrarDocumentoAsync(Texto(p, "coleccion"), Texto(p, "id"));
                await AnotarFotosNombradasAsync(Texto(p, "coleccion"), Texto(p, "id"), []);
                return new { borrado };
            }

            // --- Encuestas (P1, P13) ---
            case "encuestas.getDefinicion":
            {
                // P13.2 — para EMPEZAR una encuesta: la más nueva que el contenido activo sabe dibujar.
                var encuestaId = Texto(p, "encuestaId");
                var definicion = await definiciones.ObtenerParaEmpezarAsync(encuestaId, contenido.Version)
                    ?? throw new KeyNotFoundException($"No hay una definición de «{encuestaId}» para el contenido {contenido.Version}.");
                return new { definicion };
            }

            case "encuestas.enqueueRespuesta":
                // camera.capture — Los ids van DENTRO del envío (envio.fotos): un parámetro nuevo, aunque sea opcional,
                // cambia la forma del sobre y sería un mayor del puente (ClasificadorDeCambios). Al lado no se ignora en
                // silencio: se rechaza, para que las fotos no queden sin enviar.
                if (p.TryGetProperty("fotos", out _))
                    throw new ArgumentException("«fotos» va dentro del envío (envio.fotos), no al lado.");
                return await EncolarRespuestaAsync(p.GetProperty("envio"));

            // --- Pantallas propias del cascarón (puente 2.3) ---
            case "diagnostics.open":
                DiagnosticoPedido?.Invoke();   // la página la empuja en el hilo principal; no se espera a que se cierre
                return new { };

            // --- Captura de fallas (puente 2.4): Core/Fallas/, en archivos propios fuera de la base ---
            case "diagnostics.lastExit":
                return new { cierre = fallas.TomarCierreSinVer() };   // queda visto: se avisa una sola vez

            case "diagnostics.reportFault":
                fallas.Anotar(OrigenDeFalla.Contenido, "contenido", Texto(p, "mensaje"),
                    TextoOpcional(p, "detalle"), TextoOpcional(p, "pantalla"), reportar: true);
                return new { };

            case "outbox.status":
            {
                var (pendientes, rechazadas) = await db.ContarOutboxDeAsync(sesion.DuenoVisible);   // P4 — sólo lo del dueño visible
                var (otrosDuenos, segundoPlano) = await sincronizador.OtrosYSegundoPlanoAsync(CancellationToken.None);   // 2.9.0
                return new { pendientes, rechazadas, enviando = sincronizador.EnviandoDe(sesion.DuenoVisible), otrosDuenos, segundoPlano };   // 2.5.0
            }

            // notifications.local 1.0.0 (puente 2.9.0, D4) — El permiso de avisos: se consulta, y se pide en el uso con el
            // motivo antes, como camera.capture (capítulo 02, §2.9). Negado o negado para siempre: {permitidas: false}.
            case "notifications.status":
                return new { permitidas = avisos.Permitidas };

            case "notifications.request":
                return new { permitidas = await MainThread.InvokeOnMainThreadAsync(avisos.PedirAsync) };

            case "outbox.items":   // Puente 2.5.0, 02 §2.8 — el estado de cada envío, sólo del dueño visible
                return new { envios = await sincronizador.EstadosAsync(ListaOpcional(p, "claves"), CancellationToken.None) };

            // --- Anulación de una encuesta guardada (puente 2.7.0, 02 §2.9; el PO, 20/12/2026) ---
            case "outbox.anular":
            {
                var motivo = p.GetProperty("motivo");
                return new
                {
                    anulada = await sincronizador.AnularAsync(Texto(p, "claveDeEnvio"),
                        new MotivoDeAnulacion(Texto(motivo, "codigo"), TextoOpcional(motivo, "texto")),
                        TextoOpcional(p, "reemplazadaPor"), CancellationToken.None)
                };
            }

            case "outbox.datos":   // 02 §2.9 — la carga de la fila, o null si el teléfono ya no la guarda
                return new { datos = await sincronizador.DatosAsync(Texto(p, "claveDeEnvio"), CancellationToken.None) };

            // --- Capacidades del dispositivo: sólo por el puente (P12) ---
            default:
                if (ImplementacionesDelCatalogo.Todas.TryGetValue(metodo, out var capacidad))
                    return capacidad();
                throw new InvalidOperationException($"«{metodo}» está en la tabla y este cascarón no lo implementa.");
        }
    }

    /// <summary>
    /// camera.pending — Las fotos que nombra un documento del contenido (el borrador de un formulario con su lista de
    /// fotos) no son huérfanas: la limpieza del arranque las conserva (SincronizadorDelOutbox). Si anotarlo falla, el
    /// documento ya quedó guardado; lo peor es que el próximo arranque borre esas fotos, y eso queda en la bitácora.
    /// </summary>
    private async Task AnotarFotosNombradasAsync(string coleccion, string id, IReadOnlyList<string> fotos)
    {
        try
        {
            var mapa = await db.LeerConfiguracionAsync(FotosNombradas.ClaveDeConfiguracion);
            if (fotos.Count == 0 && (mapa is null || !mapa.Contains(FotosNombradas.Documento(coleccion, id)))) return;
            await db.EscribirConfiguracionAsync(FotosNombradas.ClaveDeConfiguracion,
                FotosNombradas.Actualizar(mapa, FotosNombradas.Documento(coleccion, id), fotos));
        }
        catch (Exception ex)
        {
            Bitacora.Error("cámara: no se pudieron anotar las fotos del documento", ex);
        }
    }

    /// <summary>
    /// P5, P13 — La respuesta y su fila del outbox, en UNA transacción. La fila guarda desde ahora la acción, la versión
    /// del payload, la versión de contenido y {encuestaId, versionDefinicion}; nada de eso cambia después.
    /// </summary>
    private async Task<object> EncolarRespuestaAsync(JsonElement envioJson)
    {
        var envio = envioJson.Deserialize<EnvioDeRespuesta>(JsonDelContrato.Opciones)
            ?? throw new JsonException("envio vacío");
        if (string.IsNullOrWhiteSpace(envio.ClaveIdempotencia))
            throw new ArgumentException("El envío no trae claveIdempotencia.");

        // P13.3 — la definición con que se tomó tiene que estar guardada acá (se conserva mientras haya pendientes).
        if (await db.ObtenerDefinicionAsync(envio.EncuestaId, envio.VersionDefinicion) is null)
            throw new ArgumentException($"La definición {envio.EncuestaId} v{envio.VersionDefinicion} no está en este teléfono.");

        // La versión de contenido la pone el cascarón, que sabe cuál está corriendo (atribución, folio 023 ítem 4).
        if (contenido.Version is { } activa && !activa.Equals(envio.VersionContenido))
            envio = envio with { VersionContenido = activa };

        // camera.capture — Las fotos se adjuntan a la fila ANTES de guardarla: el sincronizador nunca ve la fila sin ellas.
        await AdjuntarFotosAsync(envio);
        // K2-8 — El manifiesto (id, tipo, bytes y SHA-256 de cada adjunto) lo arma el contenedor al guardar la fila, de
        // los archivos ya adjuntados; lo que haya mandado el contenido en «manifiesto» no cuenta. «fotos» sigue igual.
        if (envio.Fotos is { Count: > 0 } adjuntos)
            envio = envio with { Manifiesto = await fotos.ManifiestoAsync(envio.ClaveIdempotencia, adjuntos) };
        else if (envio.Manifiesto is not null)
            envio = envio with { Manifiesto = null };

        var payload = JsonDelContrato.Escribir(envio);
        var documento = new FilaDeDocumento
        {
            Coleccion = ColeccionDeRespuestas,
            Id = envio.ClaveIdempotencia,
            VersionDeForma = 1,
            Json = payload
        };
        var fila = new FilaDeOutbox
        {
            ClaveIdempotencia = envio.ClaveIdempotencia,
            Dueno = await sesion.ObtenerDuenoAsync(),   // P4 — la identidad presente (en modo Dispositivo, la instalación)
            Accion = ClienteDelReceptor.AccionCrearRespuesta,
            Entidad = $"{ColeccionDeRespuestas}/{envio.ClaveIdempotencia}",
            VersionPayload = 1,
            VersionContenido = envio.VersionContenido.ToString(),
            EncuestaId = envio.EncuestaId,
            VersionDefinicion = envio.VersionDefinicion,
            Payload = payload,
            Estado = EstadoDeFila.Pendiente
        };

        var encolada = await db.GuardarYEncolarAsync(documento, fila);
        Bitacora.Log($"outbox: {(encolada ? "encolada" : "ya estaba")} {envio.ClaveIdempotencia} ({envio.EncuestaId} v{envio.VersionDefinicion})");
        if (encolada)
        {
            sincronizador.Despertar();
            await guardia.RefrescarAsync();   // T1-6: un «terminé» no puede pasar con esta fila recién encolada
        }
        return new { claveIdempotencia = envio.ClaveIdempotencia, encolada };
    }

    /// <summary>
    /// camera.capture — Mueve las fotos de envio.fotos a la carpeta de la clave (AlmacenDeFotos.Asociar). Un id con otra
    /// forma, o que no fue sacado o ya se descartó, es ParametrosInvalidos (-32602), salvo que la respuesta ya estuviera
    /// encolada: entonces es un reintento del contenido y sus fotos pueden haberse enviado y borrado ya.
    /// </summary>
    private async Task AdjuntarFotosAsync(EnvioDeRespuesta envio)
    {
        if (envio.Fotos is not { Count: > 0 } ids) return;
        foreach (var id in ids) IdDeFoto.Validar(id);
        // Todo o nada (AlmacenDeFotos.Asociar): si falta una, no queda ninguna movida a una carpeta sin fila.
        var faltan = fotos.Asociar(envio.ClaveIdempotencia, ids);
        if (faltan.Count == 0) return;
        if (await db.ObtenerDocumentoAsync(ColeccionDeRespuestas, envio.ClaveIdempotencia) is null)
            throw new ArgumentException($"La foto {string.Join(", ", faltan)} no está en el teléfono (no se sacó o ya se descartó).");
        Bitacora.Log($"outbox: {envio.ClaveIdempotencia} ya estaba; fotos que ya no están en el teléfono: {string.Join(", ", faltan)}");
    }

    private static Documento ADocumento(FilaDeDocumento f)
    {
        using var json = JsonDocument.Parse(f.Json);
        return new Documento(f.Coleccion, f.Id, f.VersionDeForma, f.Version, json.RootElement.Clone());
    }

    /// <summary>T1-6 — Las colecciones que empiezan con «_» son del cascarón (los datos de referencia): el contenido no las escribe.</summary>
    private static void ColeccionDelContenido(string coleccion)
    {
        if (AlmacenDeReferencias.EsReservada(coleccion))
            throw new ArgumentException($"La colección «{coleccion}» es del cascarón: el contenido no la escribe.");
    }

    private static bool EsDelFramework(string accion) =>
        AccionesDelFramework.Todas.Any(a => string.Equals(a.Id, accion, StringComparison.Ordinal));

    private static string Texto(JsonElement p, string nombre) =>
        p.GetProperty(nombre).GetString() ?? throw new ArgumentException($"«{nombre}» vacío.");

    private static string? TextoOpcional(JsonElement p, string nombre) =>
        p.TryGetProperty(nombre, out var valor) && valor.ValueKind == JsonValueKind.String ? valor.GetString() : null;

    /// <summary>Una lista de textos opcional («claves» de outbox.items): null si no vino o no es una lista.</summary>
    private static IReadOnlyCollection<string>? ListaOpcional(JsonElement p, string nombre) =>
        p.ValueKind == JsonValueKind.Object && p.TryGetProperty(nombre, out var valor) && valor.ValueKind == JsonValueKind.Array
            ? valor.EnumerateArray().Where(v => v.ValueKind == JsonValueKind.String).Select(v => v.GetString()!).ToArray()
            : null;

    /// <summary>Borrador §7 — AccionBloqueada: «message» es el motivo para mostrar y «data» la evaluación completa.</summary>
    private static SobreRespuesta Bloqueada(string id, EvaluacionDeAccion evaluacion) =>
        new(SobrePedido.VersionJsonRpc, VersionDelPuente, id, Error: new ErrorDelSobre(
            CodigosDeError.AccionBloqueada,
            evaluacion.Motivo ?? $"La acción «{evaluacion.Accion}» no está disponible ahora.",
            JsonSerializer.SerializeToElement(evaluacion, JsonDelContrato.Opciones)));

    private static SobreRespuesta Fallo(string id, int codigo, string mensaje) =>
        SobreRespuesta.Fallo(VersionDelPuente, id, codigo, mensaje);

    private static string Responder(SobreRespuesta respuesta) => JsonDelContrato.Escribir(respuesta);
}
