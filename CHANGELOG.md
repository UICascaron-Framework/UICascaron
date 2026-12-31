# Cambios

Cada versión dice qué número cambió y por qué. Hay tres números distintos, que no hay que confundir:

| Número | Dónde vive | Qué versiona |
| --- | --- | --- |
| **Paquetes** | `Demo/versionado/paquetes.props` | `UICascaron.Core` y `UICascaron.Content.Kit` en GitHub Packages |
| **Puente** | `Demo/src/UICascaron.Core/Contracts/contrato.json` | El contrato entre el contenido y el cascarón ([FC-TEM-02 §2.6](02-Cascaron-Puente-Y-Capacidades.md#26-cómo-se-clasifica-un-cambio-del-puente)) |
| **Cascarón** | `Demo/versionado/version-cascaron.props` | El APK: `ApplicationDisplayVersion` y `ApplicationVersion` |

Los pasos para llevar cada versión a una app ya generada están en la wiki,
[Instalar los paquetes → Actualizar una app ya generada](wiki/Instalar-los-paquetes.md#actualizar-una-app-ya-generada).

## Sin publicar

### El permiso de avisos se pide una vez por ingreso (D4, notifications.local 1.0.0)
- Antes el cascarón lo pedía una vez por proceso: con cuenta y sin desbloqueo volvía a pedirlo en cada arranque en
  frío, y también después de «Ahora no» o de que el sistema lo bloqueara.
- Ahora lo pide una vez por ingreso con cuenta, o una vez por instalación sin cuenta. La sesión guarda una marca nueva
  en cada ingreso (`sesion.ingreso`) y el trabajo de fondo guarda en qué ingreso lo pidió (`avisos.pedidoEn`), antes
  del diálogo. Después de «Ahora no» no lo vuelve a pedir solo hasta el próximo ingreso. Un arranque en frío que
  desbloquea la misma sesión (`FC_DESBLOQUEO=Sistema`) no es un ingreso nuevo.
- Nunca lo pide cuando el sistema ya lo bloqueó: desde Android 13, se pidió antes y el sistema no sugiere el motivo;
  antes de Android 13, los avisos apagados sólo se encienden en Ajustes (`INotificacionesLocales.BloqueadasPorElSistema`).
- La regla sigue en `PoliticaDelTrabajoDeFondo.HayQuePedirElPermisoDeAvisos`, con sus pruebas en Core.Tests. El
  contenido puede pedirlo cuando quiera con `notifications.request`, con el motivo antes: el puente no cambia.

### El permiso de avisos se pide con el ajuste ya encendido (D4, notifications.local 1.0.0)
- Con una instalación limpia, la app nunca pedía `POST_NOTIFICATIONS` en Android 13 o más: el permiso sólo se pedía
  por `notifications.request` del puente, y ningún contenido lo llamaba. Sin permiso, el aviso «hay N pendientes» del
  trabajo de fondo no salía.
- Ahora lo pide el cascarón por el estado y no por un cambio: `TrabajoDeFondo.AsegurarPermisoDeAvisosAsync`, en cada
  reprogramación, con `sync.segundoPlano` encendido y sin permiso, una vez por proceso, con el motivo antes del diálogo
  del sistema y sólo con una pantalla al frente. Vale también cuando el ajuste ya viene encendido al arrancar o al
  ingresar. La regla está en `PoliticaDelTrabajoDeFondo.HayQuePedirElPermisoDeAvisos`, con su prueba en Core.Tests.
  El puente no cambia.
- El motivo sale siempre antes del diálogo del sistema, también la primera vez, como dice `notifications.request`.
  Antes sólo salía si el sistema lo sugería (`ShouldShowRationale`), y en el primer pedido eso da false.

### Cuándo encender el desbloqueo del sistema (documentación; el valor por defecto no cambia)
- README de la plantilla, «Conservar la sesión cuando el sistema cierra la app»: por qué con `FcDesbloqueo=Ninguno` la
  sesión con cuenta no sobrevive a la muerte del proceso, cuándo encender `Sistema` (ADR-0002 §2 y §4), lo que pide del
  teléfono (Android 11 o más y bloqueo de pantalla), cómo se enciende y cómo se prueba en el emulador.
- Capítulo 07 y README de la Demo: con `Sistema`, sin bloqueo de pantalla y con ingreso con cuenta, la app abre y se
  ingresa con la cuenta en cada apertura (ADR-0002, enmienda 1). Decían que la app no abría.

### La credencial propia del teléfono, sólo para subir (el PO, 21/12/2026, K3 1)
- Receptor: `POST /sesion/credencial-de-equipo` emite, a una sesión con cuenta, un secreto de 256 bits atado a la
  cuenta, al equipo, a la generación y a las revocaciones del equipo; guarda sólo su SHA-256 y reemplaza la anterior.
- Receptor: el esquema `Authorization: Equipo <credencial>` vale sólo en `POST /respuestas`, fotos y adjuntos, la
  subida por partes, el cierre y la anulación (política `subida`); en otro punto, 403. Deja de servir con `cuenta-reseteo`, con
  `cuenta-revocar` del equipo y tras `--credencial-dias` sin uso (180 por defecto). `cuenta-equipos` la muestra con
  su último uso.
- Core: `ClienteDeLaApi.PedirCredencialAsync`, `CredencialDelTelefono` (cuándo se pide y cuándo se olvida) y
  `SubidaReanudable` con una autorización dada.
- Cascarón: `ICredencialesDeEquipo` y `CredencialesDeEquipo` (en `SecureStorage`, una por dueño); la sesión la pide
  tras cada ingreso, alta o renovación y la olvida al cerrar si el dueño no tiene pendientes; `ClienteDelReceptor`
  sube con la credencial en lugar del token (`EnviarConCredencialAsync` y afines). El trabajo de fondo todavía no la usa.

### Trabajo de fondo de la bandeja y puente 2.9.0 (ADR-0004, K2-6; el PO, 21/12/2026, K3 1 y 4)
- Puente **2.9.0**, cambio menor: `outbox.status` y `outbox.changed` suman `otrosDuenos?: int` y `segundoPlano?: "envia" | "avisa" | "apagado"`; capacidad nueva `notifications.local` 1.0.0 (`POST_NOTIFICATIONS`) con `notifications.status` y `notifications.request` → `{permitidas}`.
- Android: un solo trabajo de `JobScheduler` por app, persistido (`RECEIVE_BOOT_COMPLETED`), con la red de `sync.segundoPlano` (`cualquiera`: cualquier red; `wifi`: no medida). Se programa con filas pendientes y el ajuste encendido; se cancela sin pendientes o apagado. En `Dispositivo` envía; con cuenta, con `ICredencialesDeEquipo` por dueño (en esta versión, sin emitir: avisa «hay N pendientes: abrí la app» si hay permiso).
- Clave administrada `sync.segundoPlano` (`apagado`, `cualquiera`, `wifi`; `apagado` por defecto en la demo).
- Consulta nueva `IDb.ContarPendientesDeOtrosAsync`: cuenta las filas pendientes de otros dueños sin leer sus datos.
- Diagnóstico muestra el ajuste, la última corrida del trabajo de fondo y «sin avisos» cuando falta el permiso.

### El teclado en pantalla achica el contenido (cascarón; el puente no cambia)
- La página del contenido respeta también el teclado (`SafeAreaEdges="All"` en su `Grid` raíz, con `SoftInput`):
  con MAUI 10 de borde a borde, el `Grid` respetaba sólo las barras del sistema (`Container`) y el teclado tapaba los
  campos de abajo y el botón del formulario (en el alta, «Repetí la clave» y «Entrar con el código») hasta bajarlo.
  Ahora el WebView se achica arriba del teclado y `js/teclado.js`, que ya contemplaba los dos modos, oculta las
  pestañas.

### La primera entrada con código de alta, el reseteo y la revocación (puente 2.8.0, cambio menor; el PO, 20/12/2026)
- Puente: `auth.signInWithCode {codigo, clave}`, con las reglas de `auth.signInWithPassword` (la clave cruza una sola
  vez y el contenido no ve tokens); `PuertaDeSesion.razor` suma «Tengo un código de alta».
- Cascarón: `-p:FcEsquemaDeAlta` (por defecto, el `ApplicationId`) y el filtro de intents de `<esquema>://alta?codigo=…`,
  que abre la pantalla de alta con el código cargado; `IngresoPage` suma «Tengo un código de alta», con el código y la
  clave nueva repetida. «Demasiados intentos: probá en N segundos.» reemplaza el texto anterior.
- Demo: `guion.sh servir` pasa `--formas-de-alta codigo` con Api (`FC_FORMAS_DE_ALTA` vacía lo apaga).
- Core: `CodigoDeAlta` (12 caracteres de Crockford, `XXXX-XXXX-XXXX`, normalización, enlace `<esquema>://alta?codigo=…`,
  hash), `FormasDeAlta`, `POST /sesion/alta` y `GET /sesion/formas` en `ClienteDeLaApi`; el ingreso manda el `equipo`.
- Receptor: `--formas-de-alta codigo`, `/sesion/formas`, `/sesion/alta`, y los comandos `alta-nueva`, `cuenta-reseteo`,
  `cuenta-equipos` y `cuenta-revocar`; relee el archivo de cuentas cuando cambia (generación y revocación por equipo).
- Receptor: `--clave-minima` (15 por defecto, NIST SP 800-63B-4 §3.1.1.2; 8 sólo junto con otro factor); el 400
  `clave-corta` trae `minimo` y el teléfono muestra ese número.
- Cascarón: el 401 en la renovación con Api avisa «Tu cuenta fue reseteada o este equipo fue revocado. Pedile un
  código al administrador.» y conserva lo pendiente; `IngresarConCodigoAsync`.
- Puente: `auth.takeSignupCode` (el código del último enlace de alta, una vez) y el evento `auth.signupLink`. El enlace
  de alta llegaba al cascarón, pero sólo lo escuchaba la pantalla propia de ingreso: con la puerta HTML del contenido, la
  pantalla seguía en «Ingresá con tu cuenta». Ahora la puerta pide el código al montarse y con cada `auth.signupLink`, y
  abre el alta con él cargado.
- `config.managed` estaba en el catálogo sin implementación declarada: `config.get` contestaba CapacidadNoDisponible y
  Ajustes decía que el cascarón no informa la configuración. Ajustes muestra además con qué cuenta se entró.
- El botón de envío de la puerta queda entero a la vista sin tapar ningún campo: va en el flujo (sin sticky) y la puerta
  desplaza el formulario de alta hasta su final al abrirse y al mostrar un error (`js/puerta.js` del Kit, cargado con
  `import`). En un teléfono bajo quedaba en el pliegue y el toque en su centro caía en la línea de estado («Por
  enviar»); pegado abajo, tapaba «Repetí la clave».
- El enlace de alta deja el foco en «Clave nueva»: el destino del foco se resuelve después del render (antes se tomaba
  la referencia del campo cuando todavía no existía y el foco no llegaba). En Android, el cascarón le pide al WebView
  el foco nativo y, cuando la página ya enfocó el campo, muestra el teclado (`InputMethodManager.ShowSoftInput`): un
  `focus()` sin gesto del usuario no lo abre. Cubre la app abierta y el arranque en frío.

### Autocompletado fuera de toda la actividad en Android (falla 1c)
- `MainActivity` pone `importantForAutofill=noExcludeDescendants` en la raíz (DecorView): el pedido venía del campo HTML como hijo virtual del WebView (`dumpsys autofill`, `i=…:65536`), no del `Entry` de `IngresoPage`.
- Segunda vuelta: esa marca no alcanzaba, porque el WebView avisa el foco de cada campo HTML directo al `AutofillManager` (Android, `setImportantForAutofill`: «does not guarantee the view (and its children) will not be used for autofill purpose»). Mientras se crea el WebView del contenido, la actividad le da un `AutofillManager` nulo y Chromium no abre sesiones de autocompletado.

### Pruebas de la anulación
- El receptor, por HTTP (07 §2.6): 200 «anulada», «repetida» y «completada»; 404 sin la original; 409 con otro motivo u otro reemplazo; 400 con un cuerpo o un código inválido, y 401 sin token, como el cierre. El orden de salida en el outbox, en Core. Las pruebas de la compuerta referencian el receptor (`InternalsVisibleTo`) en vez de enlazar sus archivos.

### Tema en vivo (el PO, 20/12/2026, pregunta 5)
- Con `ui.tema` en «sistema», cuando el sistema cambia de tema con la app abierta, el contenido web también cambia. En Android la actividad no se recrea y el WebView seguía respondiendo `prefers-color-scheme` con el tema del arranque: ahora el cascarón (`TemaDelCascaron`, con `Application.RequestedThemeChanged`) le pasa el tema del sistema a `js/tema.js` del Kit con `uicascaronTema.sistema(oscuro)`. No es un método ni un evento del puente: el contrato no cambia. Con «claro» u «oscuro» elegidos, el cambio del sistema no mueve nada.
- `ResolucionDelTema` (Core) junta lo que el cascarón decide del tema sin MAUI: el valor resuelto, las claves de color de las barras y el aviso al contenido. Pruebas nuevas en `TemaTests` (22 casos), entre ellas la que pide cada clave de color de las barras a `Tokens.xaml` en los dos temas.
- El simulador suma `puenteSimulado.cambiarTemaDelSistema(oscuro)` y el recorrido del navegador, un paso del tema en vivo.

### Anulación de una encuesta guardada (puente 2.7.0, cambio menor; el PO, 20/12/2026)
- `outbox.anular {claveDeEnvio, motivo: {codigo, texto?}, reemplazadaPor?}`: la original no se toca ni se borra; la anulación es una fila más del outbox que sale después de ella (también si la original está rechazada o en carta muerta). Repetida no cambia nada; con el mismo motivo y `reemplazadaPor` nuevo, la completa; otro motivo, error.
- `outbox.items` suma `anulada: {codigo, texto?, el, reemplazadaPor?, enviada}`, opcional. `outbox.datos {claveDeEnvio}` devuelve la carga de la fila, o `null`.
- Receptor: `POST /respuestas/{clave}/anulacion {codigo, texto?, el, reemplazadaPor?, firma}` (200 anulada, completada o repetida; 404 sin respuesta, y el teléfono reintenta; 409 otro motivo).

### Tema oscuro del framework (el PO, 20/12/2026)
- «El tema es del usuario, por accesibilidad»: el valor resuelto de `ui.tema` (sugerencia del administrador más la elección del usuario; el administrador no lo puede fijar) rige el contenido y las pantallas nativas.
- Tokens: `estilo/tokens.json` suma el grupo `oscuro` (todos los colores, cada opción de marca y las sombras). `scripts/tokens.py` lo emite en `tokens.css` (`html[data-theme="dark"]`), en `marcas.css` y en `Tokens.xaml` (pares `…Oscuro`), y mide los 29 pares de contraste también en el oscuro; `--verificar` falla si un color no tiene oscuro o si el oscuro no llega a su piso.
- Contenido: `js/tema.js` del Kit (en el `<head>`, sin dependencias) pone el atributo antes del primer pintado desde lo guardado y sigue a `prefers-color-scheme` en vivo; `TemaDelContenido` lo actualiza con cada cambio de configuración, sin reiniciar.
- Cascarón: `TemaDelCascaron` fija `Application.UserAppTheme`, las pantallas propias usan `AppThemeBinding` y las barras del sistema (Android) siguen el tema. iOS deja de forzar el claro en `Info.plist`.

### Subida reanudable, del lado del teléfono (ADR-0004, K2-12)
- Un adjunto de un tipo activado que supera una parte sube por partes sobre `/respuestas/{clave}/adjuntos/{id}/subida`: HEAD para saber cuánto tiene el receptor, PUT con `Content-Range` y 204 por parte, y la última contesta como el PUT entero (con el `paquete`). Un 404 en el HEAD vuelve al PUT entero; un 409 se corrige con un HEAD; un 422 vuelve a 0 y cuenta un intento. La verdad es el HEAD.
- `-p:FcReanudableTipos=video` (por prefijo del tipo MIME; `ninguno` la apaga) y `-p:FcReanudableParteKiB=4096` (valor inicial sin medir).
- El teléfono guarda `{id}.subida` (`modo`, `confirmados`, `intentos`, `L`, `sha256`) después de cada 204. Tope y vigía por parte (K2-4). DELETE de lo parcial cuando la fila pasa a carta muerta o a revisión.
- Puente 2.5.0: `EstadoDeEnvio.adjuntos` suma `avance? [{id, bytes, confirmados}]`.
- Bitácora: `red: adjunto {id} parte {a}-{b}/{L} confirmada`, `red: adjunto {id} reanuda desde el HEAD: {N}/{L} confirmados` y `red: adjunto {id} sin subida reanudable en el receptor (HEAD {código}): va por el PUT entero`.

### Subida reanudable en el receptor (ADR-0004, K2-12)
- Nuevo recurso `/respuestas/{clave}/adjuntos/{id}/subida`, debajo del PUT de cada adjunto y con su misma autorización: `HEAD` (`Upload-Offset`, `Upload-Length`, `Upload-Complete`, `Upload-Limit`), `PUT` por partes con `Content-Range` (204; la última, lo mismo que el PUT entero) y `DELETE`. Códigos 400, 404, 409, 413, 422 y 200 «repetida». Sin dependencias nuevas.
- Cada parte es atómica y hay un candado por `{clave, id}`. La última se verifica con el SHA-256 del manifiesto y pasa por la regla del PUT entero (`SubidasPorPartes`, sin HTTP, con pruebas en `Gate.Tests`).
- Lo parcial queda en `{datos}/parciales/` y se borra al completar, ante una huella que no coincide, con un DELETE, cuando la respuesta pasa a `VersionRetirada` o a carta muerta, y a los 7 días sin avance (se barre al arrancar y en cada HEAD o PUT de la clave).
- Opción `--parte-max-kib` (5120 por defecto). `/fotos/{id}` no tiene subida por partes.
- Adjuntos grandes (K3 8, el video): el PUT entero sigue con 10 MB y un adjunto más grande sólo entra por partes, con su propio tope por adjunto, la opción `--reanudable-max-mib` (2048 por defecto, un valor inicial sin medir): un `Upload-Length` más grande da 413 en el HEAD y en la primera parte.
- La verificación final va por flujo: el SHA-256 se calcula leyendo el `.part`, la regla del PUT entero recibe el archivo (nueva sobrecarga `FotosRecibidas.RecibirAdjunto` con un `FileInfo` y su huella; el camino de `byte[]` queda igual) y el `.part` aceptado se mueve al lugar del adjunto. La estructura se comprueba sólo en JPEG.

### Clientes al cambiar de red (ADR-0004, K2-5, B2)
- Al cambiar de red se recrean los clientes HTTP del receptor y del canal (`ClienteRenovable`, `RenovadorDeClientes`) y se cancela el PUT en vuelo: falla de red que se reintenta, nunca va a carta muerta y no suma al contador de la foto.
- `network.changed` y `network.status` llevan el motivo «Reconectando…» con el estado `RedSinServidor` hasta el próximo chequeo bueno; el puente no suma valores.
- Bitácora: `red: clientes recreados (<de> → <a>)` y `red: foto {id} cancelada por cambio de red ({enviados} de {total} bytes)`.
- El reintento corto de DNS (B4) queda pendiente de una medida en un teléfono real (`07-Red-Y-Autenticacion.md`).

### El estado de cada envío y el aviso de espacio (puente 2.5.0, cambio menor)

- `outbox.items {claves?}` → `{envios: EstadoDeEnvio[]}` (`clave`, `estado` pendiente/enviando/enviado/rechazado/enRevision, `intentos`, `enviadoEn?`, `motivo?`, `adjuntos? {subidos, faltan}`), sólo del dueño visible; recibo de 24 h. `outbox.status` suma `enviando`; `outbox.changed`, `enviando` y `claves`. En el Kit, `OutboxItemsAsync`. 02 §2.8 pasa a contrato vigente.
- Diagnóstico: espacio libre, lo que ocupan las fotos pendientes y las enviadas guardadas, desfase y última respuesta del servidor. Aviso fijo de poco espacio con `-p:FcUmbralDeEspacioMb` (500, valor inicial sin medir); nunca borra lo pendiente.
- Las filas `EnRevision` ya no se listan como sin enviar (`ListarOutboxSinEnviarAsync`).

### Sincronización con comprobante y hora del servidor (ADR-0004, regla 5 y K3 2, 3 y 10)

- Puente 2.5.0, un cambio menor: `sync.run`, `sync.status`, `sync.setAutomatic`, el evento `sync.changed` y el tipo `Comprobante`, con `fin` en la hora del servidor. La acción nueva es `sync.sincronizar` (`SoloEnLinea`). El Kit suma `Red/Sincronizar.razor`, que reemplaza a «Enviar ahora» en la demo.
- El desfase con el servidor se lee del encabezado `Date` de cada respuesta del receptor y del canal, y se guarda entre arranques. El vencimiento de la sesión (Oidc y Api) se calcula y se compara en la hora del servidor. El aviso «Revisá la hora del teléfono» sale desde `-p:FcUmbralDeDesfaseSeg`, que vale 300 por defecto (un valor inicial sin medir), y nunca bloquea.
- `-p:FcSincronizacionAutomatica` (`apagada`, `wifi` o `wifiYDatos`; por defecto `wifiYDatos`) decide si la bandeja envía sola, y lo que la persona elige con `sync.setAutomatic` manda sobre ese valor. `-p:FcBajada` (`automatica` o `manual`; por defecto `manual`) decide si las referencias bajan solas o con aviso.
- Una fila de una versión retirada que el receptor acepta con un 202 pasa al estado final `EnRevision`: no se reintenta y no es carta muerta. Antes iba a rechazada.

### Configuración en dos capas (puente 2.6.0, cambio menor)

- `config.get`, `config.set`, el evento `config.changed` y la entrada del catálogo `config.managed` 1.0.0, con los
  errores `AjusteFijo` (-32008, con `data.motivo`), `AjusteDesconocido` (-32009) y `ValorInvalido` (-32010)
  ([FC-TEM-02 §2.12](02-Cascaron-Puente-Y-Capacidades.md#212-el-puente-250-la-configuración-en-dos-capas)).
- Kit: `BridgeClient.ConfigGetAsync` y `ConfigSetAsync`, `ConfiguracionDelContenido` (se actualiza con
  `config.changed`) y `BridgeException.Motivo`.
- Demo: la página «Ajustes» en el menú y el puente simulado en 2.6.0.
- Receptor de la demo: la versión se lleva por equipo (huella de la configuración efectiva y número que sube cuando
  cambia) con la época del receptor; antes era la suma de los archivos y bajaba si se borraba la excepción de un equipo.
- La tabla `ajustes` está en el modelo compilado de EF (esquema 2); el SQL propio queda sólo para subir una base del esquema 1.

Pendientes:

- El almacén de ajustes serializa por reflexión; no está probado con recorte en Release.

### Topes del adjunto (ADR-0004, K2-4)

- El PUT de cada foto tiene su propio tope, que crece con el tamaño: `min(300 s, 20 s + bytes / 15 000 B/s)`, con la velocidad mínima de unos 120 kbit/s medida en la prueba de la bandeja (E5 y E6). La fila (JSON) sigue con su tope fijo de 20 s, y la conexión tiene un tope corto propio de 10 s (en Android). Antes, un solo tope de 20 s por pedido no dejaba llegar nunca una foto de 1 MB en red lenta.
- Vigía de «sin avance»: si el cuerpo del PUT no avanza un byte en 30 s, el pedido se corta y la fila se reintenta (K2-7), sin carta muerta.
- Contador de intentos por foto (`{id}.intentos`, junto a la foto), visible en Diagnóstico con el último motivo y los bytes; desde el tercer intento, el aviso «la foto X no termina de subir: probá con wifi».

### Versión retirada en revisión en el receptor (ADR-0004, K3 3, K2-3 y K2-4)

- El receptor guarda como `versionRetirada` y contesta 202 la respuesta de una versión retirada cuyos valores la cumplen
  (antes, carta muerta con 422); queda fuera de `completas` y de `aceptadas`, `GET /respuestas` la lista aparte y el
  administrador la decide con `POST /respuestas/{clave}/decision` (`aceptar` o `rechazar`, motivo y firma; 409 si ya se decidió).
- Los PUT de adjuntos del receptor van sin mínimo de tasa del cuerpo: con la red lenta ya no cortan con 408.

### Paquete completo (ADR-0004, K2-1, K2-7 y K2-8)

- El cascarón arma el `manifiesto` de cada respuesta con adjuntos al guardar la fila: por adjunto, `id`, `tipo`, `bytes` y `sha256`. `fotos` sigue como forma vieja.
- Si el receptor contesta con `paquete`, la fila pasa a `Enviada` sólo con `completo` o `cerradoSinAdjunto`; con `faltan` vuelve a subir sólo esos adjuntos, aunque tengan su marca `.ok`; `incompleto` no cuenta intentos ni va a carta muerta.
- Los adjuntos aceptados se guardan hasta el `completo` y después los días de `-p:FcDiasDeLoEnviado` (por defecto 7, valor inicial sin medir).
- Sin `paquete` en la respuesta (receptor con la pieza apagada), el teléfono hace lo de antes.
- El campo `adjuntos` y el sentido nuevo de `enviado` quedan en la propuesta de `EstadoDeEnvio` (FC-TEM-02 §2.8); el puente no cambia todavía.

## 0.6.1

- Cierre anterior: «Última salida del sistema» es la del proceso de la app. Se piden varias salidas al sistema y se toma la del proceso principal; antes se tomaba la última del paquete, que suele ser la del proceso aislado del WebView («isolated not needed»).
- Cámara: si el sistema cierra la app con la cámara abierta y la app arranca bloqueada, después del desbloqueo vuelve sola a la pantalla del campo de fotos. Antes la lectura de la pantalla anotada se rechazaba por el bloqueo y no se volvía a intentar.
- Ingreso del contenido: el campo Usuario va con `autocomplete="off"` y, en Android, el WebView con `importantForAutofill=noExcludeDescendants`, para que el sistema no ofrezca cuentas guardadas.
  **Sigue abierto:** medido en el dispositivo, el servicio de autocompletado del sistema todavía recibe pedidos desde el campo Usuario del WebView. Las dos medidas no alcanzan y se investiga cómo apagarlo del lado del WebView.

## 0.6.0

**Paquetes 0.6.0 · puente 2.4.0 (cambio menor, aditivo) · cascarón 2.5.0 (`ApplicationVersion` 7).** El cascarón ya se
llamaba 2.4.0 en la 0.5.x; el puente llega ahora a 2.4.0. Son números distintos.

### Sesión e ingreso
- **Teléfono sin bloqueo de pantalla.** Con `-p:FcDesbloqueo=Sistema` y un teléfono sin bloqueo, una app con ingreso
  (Api u Oidc) pide la cuenta en cada apertura y no guarda la renovación; una app sin ingreso no abre. Antes la app
  quedaba trabada en el desbloqueo. La regla está en `PuertaDelDesbloqueo` (Core) y es la enmienda 1 de
  [ADR-0002](Decisiones/ADR-0002-Autenticacion-Por-Piezas.md#7-enmienda-1--el-teléfono-sin-bloqueo-de-pantalla).
- **Restauración en frío.** La sesión Api se restaura después de un arranque en frío (también cuando el sistema mató
  el proceso con la cámara abierta).
- **Pantalla de ingreso.** «Ingresar» ya no queda debajo del teclado o del pie, y el campo Usuario queda fuera del
  autocompletado del sistema.
- El diálogo de PIN de Android 13 está documentado en [FC-TEM-07 §4.4](07-Red-Y-Autenticacion.md#44-el-diálogo-de-pin-de-android-13).

### Captura de fallas (nuevo)
- **Registro de fallas** en archivos propios, fuera de la base: JSONL rotado (256 KiB por archivo, dos archivos) y una
  cola local de reportes. El envío a un servidor queda como puerto (`IPuertoDeReporte`) sin implementación.
- **El cascarón captura** las excepciones no manejadas (.NET, tareas no observadas y Android) y, en Android 11 o
  posterior, la causa del cierre anterior (`ApplicationExitInfo`): bajo memoria, falla nativa, ANR, falla
  administrada u otro. Diagnóstico tiene una sección «Fallas».
- **El Kit** trae `LimiteDePantalla` (límite de error por pantalla) y `AvisoDeCierreAnterior` (la banda que avisa una
  sola vez que la app se cerró). Ver la wiki, [Captura de fallas](wiki/Captura-de-fallas.md).

### Cámara
- **La foto sobrevive a la muerte del proceso.** En Android el cascarón usa su propia captura (`ACTION_IMAGE_CAPTURE`
  con un FileProvider propio) y guarda la marca de la captura antes de abrir la cámara. Si el sistema mata la app con
  la cámara al frente, al volver `camera.pending` entrega la foto recuperada o avisa que se perdió. En iOS sigue
  MediaPicker.
- **Componente `CampoDeFotos`** en el Kit: vista previa con Aceptar o Repetir, tira de miniaturas, tope declarado
  (1 a 20) y borrador guardado antes de cada captura. Ver la wiki, [Componente de foto](wiki/Componente-de-foto.md).

### Puente 2.4.0
Tres métodos nuevos; ninguno cambia los que había ([FC-TEM-02 §2.10](02-Cascaron-Puente-Y-Capacidades.md#210-el-puente-240)):
`diagnostics.lastExit`, `diagnostics.reportFault` y `camera.pending`.

### Presentación
- Diagnóstico: «Actualizar» pasa a la página y la barra queda para el título, que ya no se corta.
- Cabecera del teléfono: alto mínimo en vez de fijo y letra en rem; con la letra grande el estado y el menú bajan a un
  segundo renglón y el título no se recorta.
- Cortes de ancho: el teléfono es la base y lo ancho se agrega desde `min-width: 600px`.
- La versión del contenido sale de la cabecera; sigue en Diagnóstico y en Inicio.

### Pendiente (no entró en la 0.6.0)
- Sacar de Inicio la sección «Versiones», que ya está en Diagnóstico.
- Un solo indicador de red más un aviso para «Sin conexión», en lugar de los avisos que hoy se suman.
- La barra inferior de navegación todavía tiene el alto en px; tiene que crecer con la letra.
