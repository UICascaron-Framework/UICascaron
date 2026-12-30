namespace UICascaron.Core.Contracts.Puente;

/// <summary>
/// La tabla de métodos del puente, versión 1 del contrato (1.1: red combinada, política de acciones y sesión,
/// folio 038; 1.2: login tradicional, auth.signInWithPassword y auth.lock; ver DISENO-RED-Y-AUTENTICACION.md §6;
/// 1.4: acciones de la app y datos de referencia, acciones.ejecutar y referencias.*, T1-6; 2.0: auth.session 2.0.0,
/// ingreso Api de la ADR-0002: el mayor de una entrada del catálogo es mayor del puente, P7; 2.1: auth.session 2.1.0,
/// desbloqueo con la seguridad del teléfono también sin cuenta, pieza A de la ADR-0002; 2.2: camera.capture 1.0.0,
/// métodos camera.capture y camera.discard; 2.3: diagnostics.open, la pantalla Diagnóstico desde el menú del contenido;
/// 2.4: captura de fallas, diagnostics.lastExit y diagnostics.reportFault, y camera.pending, la foto que dejó una
/// captura interrumpida; 2.5: configuración en dos capas, config.get, config.set y config.changed, y config.managed 1.0.0;
/// 2.7: el trabajo de fondo de la bandeja, otrosDuenos y segundoPlano en outbox.status y outbox.changed, y
/// notifications.local 1.0.0 con notifications.status y notifications.request).
///
/// P3 — Clasificación de un cambio (hueco de VPI §2.6 para este objeto):
///   método nuevo, entrada nueva del catálogo, campo opcional nuevo en una respuesta → MENOR;
///   método quitado, parámetro obligatorio nuevo, cambio de tipo o de forma, cambio del transporte → MAYOR.
/// Cualquier cambio acá exige subir <see cref="ContratoDelPuente.Version"/> y regenerar contrato.json;
/// la instantánea de la compuerta lo detecta si alguien se olvida.
/// </summary>
public static class TablaDeMetodos
{
    private static CampoDelSobre C(string nombre, string tipo, bool opcional = false) => new(nombre, tipo, opcional);

    public static IReadOnlyList<MetodoDelPuente> Metodos { get; } =
    [
        // --- Arranque (P2, P3) ---
        new("bridge.handshake",
            "Lo primero que llama el contenido: versión del puente, catálogo con la versión de cada entrada y, sólo para diagnóstico, la huella de contrato.json.",
            [],
            [C("versionPuente", "string"), C("catalogo", "EntradaVersionada[]"), C("huellaContrato", "string")]),

        new("bridge.ready",
            "«Listo(version)»: el contenido arrancó bien. Borra la marca «pendiente»; sin esta llamada, el próximo arranque vuelve a previous.",
            [C("version", "string")],
            [C("aceptado", "bool")]),

        // --- Documentos del contenido (P5: el contenido no hace DDL; guarda documentos JSON) ---
        new("documents.get",
            "Lee un documento por colección e id.",
            [C("coleccion", "string"), C("id", "string")],
            [C("documento", "Documento", opcional: true)]),

        new("documents.list",
            "Lista los documentos de una colección.",
            [C("coleccion", "string")],
            [C("documentos", "Documento[]")]),

        new("documents.put",
            "Crea o reemplaza un documento. Con versionEsperada, falla con ConflictoDeVersion si otro lo cambió.",
            [C("coleccion", "string"), C("id", "string"), C("versionDeForma", "int"), C("json", "json"), C("versionEsperada", "int", opcional: true)],
            [C("version", "int")]),

        new("documents.delete",
            "Borra un documento.",
            [C("coleccion", "string"), C("id", "string")],
            [C("borrado", "bool")]),

        // --- Encuestas (P1, P13) ---
        new("encuestas.getDefinicion",
            "La definición vigente de una encuesta, para EMPEZAR una nueva. La que está en curso sigue con la suya (P13.2).",
            [C("encuestaId", "string")],
            [C("definicion", "DefinicionEncuesta")]),

        new("encuestas.enqueueRespuesta",
            "Guarda la respuesta y su fila del outbox en la misma transacción (P5). Idempotente por claveIdempotencia. Desde 2.2, envio.fotos nombra fotos de camera.capture: se adjuntan a la fila y la fila cuenta como enviada cuando llegaron la respuesta y todas sus fotos.",
            [C("envio", "EnvioDeRespuesta")],
            [C("claveIdempotencia", "string"), C("encolada", "bool")]),

        new("outbox.status",
            "Cuántas filas esperan envío y cuántas quedaron en carta muerta. Desde 2.5, «enviando»: cuántas de las pendientes están saliendo ahora. Desde 2.7, «otrosDuenos»: las filas pendientes de otros dueños del teléfono, sin datos de ellas (K3 4); y «segundoPlano»: qué hace el trabajo de fondo con las del dueño visible, envia, avisa o apagado (K2-6).",
            [],
            [C("pendientes", "int"), C("rechazadas", "int"), C("enviando", "int", opcional: true),
             C("otrosDuenos", "int", opcional: true), C("segundoPlano", "string", opcional: true)]),

        new("outbox.items",
            "Puente 2.5: el estado de cada envío del dueño visible, por su clave de idempotencia. Sin «claves», las filas sin terminar y las enviadas o en revisión de las últimas 24 h (el recibo). Estado: pendiente, enviando, enviado, rechazado (con motivo) o enRevision («recibida, en revisión»); enviado sólo con el paquete completo o cerradoSinAdjunto. «adjuntos» {subidos, faltan, avance?}, sólo en filas con adjuntos; «avance» [{id, bytes, confirmados}], los que suben por partes (subida reanudable).",
            [C("claves", "string[]", opcional: true)],
            [C("envios", "EstadoDeEnvio[]")]),

        // --- Anulación de una encuesta guardada (puente 2.7.0, 02 §2.9; el PO, 20/12/2026: «se anula y, si hace falta,
        // se hace una nueva») ---
        new("outbox.anular",
            "Puente 2.5: anula un envío guardado, sin tocarlo ni borrarlo. Encola la anulación, que sale después de la original. Repetida, no cambia nada; con el mismo motivo y «reemplazadaPor» nuevo, la completa; con otro motivo, error.",
            [C("claveDeEnvio", "string"), C("motivo", "MotivoDeAnulacion"), C("reemplazadaPor", "string", opcional: true)],
            [C("anulada", "AnulacionDelEnvio")]),

        new("outbox.datos",
            "Puente 2.5: la carga de un envío del dueño visible (para abrir la nueva con los datos de la anulada), o null si el teléfono ya no la guarda.",
            [C("claveDeEnvio", "string")],
            [C("datos", "json", opcional: true)]),

        // --- Capacidades del dispositivo: sólo por el puente (P12) ---
        new("device.info",
            "Fabricante, modelo, plataforma y versión del sistema.",
            [],
            [C("fabricante", "string"), C("modelo", "string"), C("plataforma", "string"), C("versionSistema", "string")],
            Capacidad: "device.info"),

        new("network.status",
            "Si hay red en este momento. Desde 1.1: «estado» es el estado combinado del borrador §6 (sinRed, redSinServidor, enLinea, enLineaMedida) y «motivo» el texto para mostrar.",
            [],
            [C("conectado", "bool"), C("estado", "EstadoDeRed", opcional: true), C("motivo", "string", opcional: true)],
            Capacidad: "network.status"),

        // --- Cámara (camera.capture 1.0.0; puente 2.2). La foto completa nunca cruza el puente: queda en el cascarón. ---
        new("camera.capture",
            "Abre la cámara del sistema. La foto queda en el almacenamiento propio del cascarón, reescalada a maxLado (1600 por defecto), en JPEG con calidad (80) y sin metadatos de ubicación; cruza sólo su id, tamaño y una miniatura (data URL de 256 px y 32 KB como mucho). Si la persona cancela, foto va null. Permiso negado: PermisoDenegado, con el mensaje para la persona. Los ids van en envio.fotos de encuestas.enqueueRespuesta.",
            [C("maxLado", "int", opcional: true), C("calidad", "int", opcional: true)],
            [C("foto", "FotoCapturada", opcional: true)],
            Capacidad: "camera.capture"),

        new("camera.discard",
            "Borra una foto sacada que no se usó. Una foto ya adjuntada a una respuesta encolada no se toca.",
            [C("id", "string")],
            [],
            Capacidad: "camera.capture"),

        // Puente 2.4. Si el sistema cerró la app con la cámara abierta, la foto se recupera al volver.
        new("camera.pending",
            "La captura que quedó interrumpida porque el sistema cerró la app con la cámara abierta. Si el archivo llegó, foto trae la recuperada (como la de camera.capture) y desde esta llamada deja de estar pendiente; si no llegó, perdida va true (se avisa «la foto no llegó») y tampoco queda pendiente. Sin captura interrumpida, los dos campos faltan. Puente 2.4: un cascarón anterior contesta MetodoInexistente; uno que no interrumpe capturas contesta siempre sin campos.",
            [],
            [C("foto", "FotoCapturada", opcional: true), C("perdida", "bool", opcional: true)],
            Capacidad: "camera.capture"),

        // --- Configuración en dos capas (puente 2.5, ADR-0005). Core: Configuracion/ServicioDeConfiguracion. ---
        new("config.get",
            "Los ajustes que rigen, clave por clave (fijo > usuario > sugerido > defecto, K2-1), todos o los de claves: valor, modo (fijo, sugerido, usuario o defecto), motivo del administrador si es fijo, fecha si es del usuario, y libre (nunca se niega). version es la de la última configuración aplicada (falta si nunca llegó una); acceso, abierta o cerrada; avisos, los de «volver a lo sugerido». Leer no es una acción: nunca se bloquea. Puente 2.5: un cascarón anterior contesta MetodoInexistente.",
            [C("claves", "string[]", opcional: true)],
            [C("ajustes", "Ajuste[]"), C("version", "VersionDeConfiguracion", opcional: true), C("acceso", "string"), C("avisos", "AvisoDeConfiguracion[]")],
            Capacidad: "config.managed"),

        new("config.set",
            "La persona elige un valor (capa usuario de la cuenta de la sesión, o de la instalación sin cuenta: respuesta 8 del PO). AjusteFijo con data.motivo si la clave está fija, si la configuración está cerrada (configuracion_cerrada; las claves libres nunca se niegan, respuesta 9 del PO) o si es config.acceso; AjusteDesconocido si el esquema no la conoce; ValorInvalido si el valor no es del tipo. Acción SoloLocal configuracion.ajustar. Puente 2.5: un cascarón anterior contesta MetodoInexistente.",
            [C("clave", "string"), C("valor", "json")],
            [C("ajuste", "Ajuste")],
            Capacidad: "config.managed"),

        // --- notifications.local 1.0.0 (puente 2.7, D4): el aviso «hay N pendientes: abrí la app» del trabajo de fondo ---
        new("notifications.status",
            "Si el sistema deja publicar avisos (desde Android 13, el permiso POST_NOTIFICATIONS). Sin permiso, la app y Diagnóstico muestran «sin avisos» (ADR-0004, regla 6).",
            [],
            [C("permitidas", "bool")],
            Capacidad: "notifications.local"),

        new("notifications.request",
            "Pide el permiso de avisos en el uso, con el motivo antes del diálogo del sistema, como camera.capture (capítulo 02, §2.9). Negado o negado para siempre: permitidas en false.",
            [],
            [C("permitidas", "bool")],
            Capacidad: "notifications.local"),

        // --- Pantallas propias del cascarón (puente 2.3). Sin capacidad: las tiene todo cascarón desde esa versión. ---
        new("diagnostics.open",
            "Abre la pantalla Diagnóstico del cascarón (la misma del aviso de carta muerta) encima del contenido; se vuelve con la flecha de su barra. Contesta enseguida, sin esperar a que la persona salga. Con la app bloqueada, AccionBloqueada. Puente 2.3: un cascarón anterior contesta MetodoInexistente; el contenido mira versionPuente del saludo antes de ofrecerlo.",
            [],
            []),

        // --- Captura de fallas (puente 2.4). Sin capacidad: las tiene todo cascarón desde esa versión. ---
        new("diagnostics.lastExit",
            "El cierre inesperado anterior de la app, si la persona todavía no lo vio: clase (bajoMemoria, fallaNativa, anr, fallaAdministrada u otro), texto para mostrar después de «La app se cerró la última vez: », fecha y, en Android 11 o posterior, el código de ApplicationExitInfo. Desde esta llamada queda visto: se avisa una sola vez. Sin cierre sin ver, cierre falta. Con la app bloqueada, AccionBloqueada. Puente 2.4: un cascarón anterior contesta MetodoInexistente.",
            [],
            [C("cierre", "CierreAnterior", opcional: true)]),

        new("diagnostics.reportFault",
            "El contenido anota una falla suya (por ejemplo, una pantalla que no se pudo dibujar) en el registro de fallas del cascarón y en su cola local de reportes. mensaje hasta 500 caracteres, detalle hasta 4000 y pantalla hasta 200: lo que pasa se recorta. Con la app bloqueada, AccionBloqueada. Puente 2.4: un cascarón anterior contesta MetodoInexistente.",
            [C("mensaje", "string"), C("detalle", "string", opcional: true), C("pantalla", "string", opcional: true)],
            []),

        // --- Política de acciones según la red (borrador §7; puente 1.1). La evalúa el cascarón. ---
        new("actions.policy",
            "Todas las acciones declaradas, evaluadas ahora con la red y la sesión: clase, si están permitidas, si quedan pendientes y por qué.",
            [],
            [C("acciones", "EvaluacionDeAccion[]")]),

        new("actions.check",
            "Una acción por id, evaluada ahora.",
            [C("accion", "string")],
            [C("evaluacion", "EvaluacionDeAccion")]),

        new("outbox.sendNow",
            "«Enviar ahora»: una pasada del sincronizador ya. Acción outbox.enviarAhora (SoloEnLinea): sin servidor, AccionBloqueada.",
            [],
            [C("enviadas", "int"), C("pendientes", "int"), C("rechazadas", "int")]),

        // --- Sincronización con comprobante (ADR-0004, Propuesta del expediente 0003 §3.2; puente 2.5). Sin capacidad. ---
        new("sync.run",
            "«Sincronizar»: sube lo pendiente (la pasada de outbox.sendNow, esperando que termine) y baja de nuevo los conjuntos de referencia del teléfono (el camino de referencias.actualizar). Acción sync.sincronizar (SoloEnLinea). Devuelve el comprobante, con «fin» en la hora del servidor.",
            [C("subir", "bool", opcional: true), C("bajar", "bool", opcional: true)],
            [C("comprobante", "Comprobante")]),

        new("sync.status",
            "El último comprobante del dueño visible, la red de la automática (apagada, wifi o wifiYDatos) y el desfase con el servidor en segundos. «avisoDeHora» trae «Revisá la hora del teléfono» si el desfase pasa -p:FcUmbralDeDesfaseSeg; «novedades», los conjuntos que el servidor tiene más nuevos con -p:FcBajada=manual.",
            [],
            [C("ultimo", "Comprobante", opcional: true), C("automatica", "string"), C("desfaseSeg", "int", opcional: true),
             C("avisoDeHora", "string", opcional: true), C("novedades", "string[]", opcional: true)]),

        new("sync.setAutomatic",
            "La red con que la bandeja envía sola: apagada, wifi o wifiYDatos. Se guarda y manda sobre -p:FcSincronizacionAutomatica. Otro valor es un error.",
            [C("red", "string")],
            [C("automatica", "string")]),

        // --- Acciones de la app y datos de referencia (T1-6, §6.6 del plan; puente 1.4) ---
        new("acciones.ejecutar",
            "Ejecuta una acción que declaró la app («actas.alta»…). El cascarón la evalúa: si no está permitida, AccionBloqueada. Encolable (y EncolableConDatosVigentes) guarda el documento y su fila del outbox en la misma transacción; SoloEnLinea y SoloWiFi la envían ya y guardan el documento si el servidor la acepta. Lo que se envía lleva las versiones de los datos de referencia que la acción declara. «claveIdempotencia»: si falta, la genera el cascarón y la devuelve; para reintentar una SoloEnLinea que no se pudo confirmar, el contenido la vuelve a mandar y el servidor no duplica.",
            [C("accion", "string"), C("coleccion", "string"), C("id", "string"), C("datos", "json"), C("claveIdempotencia", "string", opcional: true)],
            [C("resultado", "ResultadoDeAccion")]),

        new("referencias.actualizar",
            "Baja del servidor un conjunto de datos de referencia («plan», «zonas»…) y lo guarda con su versión y la hora de bajada. Acción referencias.actualizar (SoloEnLinea). Si el servidor no lo da, «conjunto» va null y «motivo» dice por qué; lo que ya estaba bajado no se toca.",
            [C("conjunto", "string")],
            [C("conjunto", "ConjuntoDeReferencia", opcional: true), C("motivo", "string", opcional: true)]),

        new("referencias.get",
            "Un conjunto de datos de referencia tal como está en el teléfono, con su versión y cuándo se bajó; null si nunca se bajó.",
            [C("conjunto", "string")],
            [C("conjunto", "ConjuntoDeReferencia", opcional: true)]),

        // --- Sesión (P4; puente 1.1). El refresh token nunca cruza el puente (P3): sólo SesionInformada. ---
        new("auth.status",
            "Modo (dispositivo u oidc), estado de la sesión, usuario y si el desbloqueo local se ofrece.",
            [],
            [C("sesion", "SesionInformada")],
            Capacidad: "auth.session"),

        new("auth.signIn",
            "Primer ingreso o reingreso: OIDC code + PKCE en el navegador del sistema (RFC 8252). Acción sesion.ingresar (SoloEnLinea). Espera a que el navegador vuelva.",
            [],
            [C("sesion", "SesionInformada")],
            Capacidad: "auth.session"),

        // Puente 1.2 (login tradicional, 2026-10-30): método NUEVO y no un parámetro opcional de auth.signIn, porque
        // un parámetro nuevo cambia la forma del sobre (MAYOR, ClasificadorDeCambios) y la credencial cruza una sola
        // vez y por un método propio. auth.signIn sigue siendo el modo Navegador.
        new("auth.signInWithPassword",
            "Ingreso Api (ADR-0002): el cascarón manda usuario y clave a la API del producto y los descarta. Nunca se registran ni se guardan. Sólo con -p:FcIngreso=Api; si no, CapacidadNoDisponible. Acción sesion.ingresar (SoloEnLinea).",
            [C("usuario", "string"), C("clave", "string")],
            [C("sesion", "SesionInformada")],
            Capacidad: "auth.session"),

        // Puente 2.8.0 (primera entrada; el PO, 20/12/2026): método NUEVO, cambio menor. La clave nueva cruza el puente
        // una sola vez y por un método propio, con las mismas reglas que auth.signInWithPassword (ADR-0002).
        new("auth.signInWithCode",
            "Primera entrada: el cascarón canjea el código de alta y la clave nueva en la API del producto (POST /sesion/alta) y los descarta. Nunca se registran ni se guardan. Sólo con -p:FcIngreso=Api; si no, CapacidadNoDisponible. Código que no sirve, clave corta, alta no habilitada o demasiados intentos: AutenticacionFallida con el texto para la persona. Acción sesion.ingresar (SoloEnLinea). Puente 2.8.0.",
            [C("codigo", "string"), C("clave", "string")],
            [C("sesion", "SesionInformada")],
            Capacidad: "auth.session"),

        // Puente 2.8.0 (primera entrada) — El enlace de alta del QR llega al cascarón (Android: filtro de intents), pero la
        // puerta del contenido es HTML: sin un camino por el puente, el código quedaba en el cascarón y la pantalla seguía
        // en «Ingresá con tu cuenta» (verificación en el emulador). El contenido lo pide al montar la puerta (el enlace
        // pudo llegar antes de que el contenido existiera) y cuando llega auth.signupLink.
        new("auth.takeSignupCode",
            "Primera entrada: el código del último enlace de alta, una sola vez (null si no hay o ya se tomó). Lo pide la puerta del contenido al montarse y al recibir auth.signupLink, para abrir el alta con el código cargado. No se registra. Puente 2.8.0.",
            [],
            [C("codigo", "string", opcional: true)],
            Capacidad: "auth.session"),

        new("auth.lock",
            "Bloquea ya, igual que al volver de segundo plano, con cuenta o sin ella (2.1). Exige -p:FcDesbloqueo=Sistema; con Ninguno, CapacidadNoDisponible. Puente 1.2.",
            [],
            [C("sesion", "SesionInformada")],
            Capacidad: "auth.session"),

        new("auth.enableUnlock",
            "ADR-0002, pieza A: con -p:FcDesbloqueo=Sistema el desbloqueo es obligatorio y lo activa el cascarón; este método sólo lo completa si quedó a medias (idempotente). Con Ninguno, CapacidadNoDisponible.",
            [],
            [C("sesion", "SesionInformada")],
            Capacidad: "auth.session"),

        new("auth.unlock",
            "Desbloqueo local, con cuenta o sin ella (2.1): BiometricPrompt (huella, rostro, PIN o patrón) abre la clave de datos del cofre; con cuenta, descifra la renovación y renueva la sesión en segundo plano.",
            [],
            [C("sesion", "SesionInformada")],
            Capacidad: "auth.session"),

        new("auth.signOut",
            "Cierra la sesión: borra tokens y la clave del Keystore. NO borra filas pendientes: quedan con su dueño (P4).",
            [],
            [C("sesion", "SesionInformada"), C("pendientesConservados", "int")],
            Capacidad: "auth.session")
    ];

    public static IReadOnlyList<EventoDelPuente> Eventos { get; } =
    [
        new("network.changed", "Cambió la conectividad. Desde 1.1 lleva el estado combinado y su motivo (opcionales).",
            [C("conectado", "bool"), C("estado", "EstadoDeRed", opcional: true), C("motivo", "string", opcional: true)]),
        new("outbox.changed", "Cambió la cantidad de filas del outbox. Desde 2.5, también cuando una fila cambia de estado: «enviando» y «claves», las que cambiaron. Desde 2.7, «otrosDuenos» y «segundoPlano», como outbox.status.",
            [C("pendientes", "int"), C("rechazadas", "int"), C("enviando", "int", opcional: true), C("claves", "string[]", opcional: true),
             C("otrosDuenos", "int", opcional: true), C("segundoPlano", "string", opcional: true)]),
        new("sync.changed", "Empezó (enCurso, con el comprobante anterior) o terminó una sincronización, o cambiaron las novedades del servidor.",
            [C("enCurso", "bool"), C("comprobante", "Comprobante", opcional: true), C("novedades", "string[]", opcional: true)]),
        new("actions.changed", "Cambió la evaluación de alguna acción (por la red o por la sesión). Puente 1.1.",
            [C("acciones", "EvaluacionDeAccion[]")]),
        new("auth.changed", "Cambió la sesión. Puente 1.1.", [C("sesion", "SesionInformada")]),
        // Puente 2.8.0 (primera entrada): sin el código, que no viaja en eventos; el contenido lo toma con auth.takeSignupCode.
        new("auth.signupLink", "Llegó un enlace de alta con la app abierta: el contenido pide el código con auth.takeSignupCode. Puente 2.8.0.", []),
        new("config.changed", "Se aplicó una configuración en un punto seguro (al arrancar, al volver al frente o al terminar una ronda de sincronización) y cambió el valor, el modo o el motivo de esas claves. Puente 2.5.",
            [C("claves", "string[]"), C("version", "VersionDeConfiguracion")])
    ];

    public static MetodoDelPuente? Buscar(string nombre) =>
        Metodos.FirstOrDefault(m => string.Equals(m.Nombre, nombre, StringComparison.Ordinal));
}
