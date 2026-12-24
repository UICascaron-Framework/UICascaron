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

### Configuración en dos capas (puente 2.5.0, cambio menor)

- `config.get`, `config.set`, el evento `config.changed` y la entrada del catálogo `config.managed` 1.0.0, con los
  errores `AjusteFijo` (-32008, con `data.motivo`), `AjusteDesconocido` (-32009) y `ValorInvalido` (-32010)
  ([FC-TEM-02 §2.11](02-Cascaron-Puente-Y-Capacidades.md#211-el-puente-250-la-configuración-en-dos-capas)).
- Kit: `BridgeClient.ConfigGetAsync` y `ConfigSetAsync`, `ConfiguracionDelContenido` (se actualiza con
  `config.changed`) y `BridgeException.Motivo`.
- Demo: la página «Ajustes» en el menú y el puente simulado en 2.5.0.
- Receptor de la demo: la versión se lleva por equipo (huella de la configuración efectiva y número que sube cuando
  cambia) con la época del receptor; antes era la suma de los archivos y bajaba si se borraba la excepción de un equipo.

Pendientes:

- La tabla `ajustes` se crea con SQL propio, fuera del modelo compilado de EF, hasta que se regenere el modelo.
- El almacén de ajustes serializa por reflexión; no está probado con recorte en Release.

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
