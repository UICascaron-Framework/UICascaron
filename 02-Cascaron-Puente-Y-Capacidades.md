---
doc_id: FC-TEM-02
doc_type: tema
title: Cascarón y servicios nativos — puente, capacidades, base local y encuestas como datos
status: borrador
origin: ia-generated
confidence: media
owner: UICascaron
last_review: 2026-12-15
audience: [humano, agente]
traces: [FC-MARCO-REFERENCIA, FC-TEM-01, FC-TEM-03, FC-TEM-04, FC-TEM-07, FC-TEM-08, FC-ANEXO-99]
---

# Cascarón y servicios nativos — puente, capacidades, base local y encuestas como datos

## Índice

1. [Resumen ejecutivo](#1-resumen-ejecutivo)
2. [Definición](#2-definición)
3. [Aplicación por escenario](#3-aplicación-por-escenario)
4. [Ejemplos concretos](#4-ejemplos-concretos)
5. [Preguntas guía](#5-preguntas-guía)
6. [Criterios de calidad](#6-criterios-de-calidad)
7. [Anexo — Plantilla comentada](#7-anexo--plantilla-comentada)
8. [Observaciones](#8-observaciones)
9. [Referencias](#9-referencias)

Viene de: [`FC-TEM-01`](01-Actualizacion-Sin-Tienda.md) ·
Sigue en: [`FC-TEM-03`](03-Integracion-Y-Versionado.md)

## 1. Resumen ejecutivo

El contenido que se baja no toca el teléfono directamente: todo lo que necesita del dispositivo (estado de la red,
guardar un documento, encolar una respuesta, la sesión) lo pide al **cascarón** por un único método, `Call(sobre)`,
con sobres JSON-RPC 2.0. Esa tabla de métodos, el **catálogo de capacidades** y el transporte forman el **contrato del
puente**, que tiene versión propia y se fija con una prueba de instantánea. El cascarón es dueño de la base SQLite y
del **outbox**; el contenido guarda documentos JSON por el puente y nunca hace DDL. Las encuestas viajan como **datos**
(definiciones con `encuestaId` y `version`) que unas páginas genéricas dibujan; cada respuesta guarda con qué versión se
tomó. Le sirve a quien escribe el cascarón y a quien escribe el contenido, porque el contrato es lo que comparten.

## 2. Definición

### 2.1 Qué es

**Puente.** El único canal por el que el contenido del WebView le pide algo al cascarón. En la demo es un método
`Call(sobre)` registrado con `SetInvokeJavaScriptTarget` de `HybridWebView`; los eventos vuelven por
`window.puenteRecibirEvento(texto)`, que el cascarón evalúa en la página (P3).

**Cómo se aplica.** Desde una página Razor llamás, por ejemplo, `network.status`; el cascarón responde con
`{conectado, estado, motivo}`.

**Un caso.** Al cargar, el contenido hace `bridge.handshake` y recibe la versión del puente (1.3.0) y el catálogo con la
versión de cada entrada; con eso decide si muestra o esconde funciones `optional`.

**Catálogo de capacidades.** Lista constante en el código del cascarón, una entrada por capacidad del dispositivo, con
id estable y versión propia (P12). En la demo: `device.info` 1.0.0, `network.status` 1.1.0, `auth.session` 2.1.0 y `camera.capture` 1.0.0
([`CatalogoDeCapacidades.cs`](Demo/src/UICascaron.Core/Contracts/Puente/CatalogoDeCapacidades.cs)
L37–L49).

**Cómo se aplica.** Si tu contenido necesita una capacidad, la declarás en su manifiesto como `requires` (sin ella no
se activa) u `optional` (sin ella degrada).

**Un caso.** `declaracion-del-contenido.json` de la demo declara `camera.capture` como `optional`. Hasta el puente
2.1.0 el catálogo no la tenía y el contenido escondía la función en lugar de fallar. Desde 2.2.0 la entrada existe y
el formulario muestra «Agregar foto» (§2.9). La declaración no cambió: un cascarón viejo sigue abriendo el contenido
nuevo, sin el botón.

**Permiso en el uso (P12).** Un permiso peligroso se pide cuando la persona usa la función, nunca al instalar ni al
arrancar. Primero va el motivo del cascarón y después el diálogo del sistema.

**Un caso.** `camera.capture` declara `CAMERA` y, sólo hasta Android 12, `WRITE_EXTERNAL_STORAGE`
(`maxSdkVersion=32`), porque MediaPicker de MAUI lo exige ahí. La primera vez que se toca «Agregar foto» se abre directo el diálogo de Android. Si la persona lo niega, el
siguiente intento muestra antes «Permiso para la cámara» con «Continuar / Ahora no», como recomienda Android
(`shouldShowRequestPermissionRationale`), y recién con «Continuar» vuelve el diálogo del sistema.

**Outbox.** Tabla del cascarón donde cada acción que necesita servidor queda escrita en la misma transacción que el
cambio local, con clave de idempotencia y dueño, hasta que se envía (P5).

**Cómo se aplica.** Registrás la encuesta sin red; se guarda con su fila de outbox; el sincronizador la envía al volver
la red y sesión válida.

**Un caso.** E02 paso 2: «Por enviar: 1», `outbox: intento 1 → Pendiente (Connection failure)`; paso 3: «`intento 2 →
Enviada (HTTP 201)`».

**Definición de encuesta.** Archivo JSON con `encuestaId`, `version` entero monótono y `compatibleConContenido` con
techo, publicado como entrada propia del índice firmado (P1, P13).

**Cómo se aplica.** Para corregir una etiqueta, editás `definiciones/encuesta-movilidad/v2.json` con `version: 2`, y
publicás sólo la definición, sin paquete de contenido nuevo.

**Un caso.** La v2 de la demo corrige una etiqueta y suma una pregunta opcional (README de la demo, tramo A1).

### 2.2 Qué problema resuelve

Sin un contrato explícito, un contenido nuevo puede llamar a un método que el cascarón instalado no tiene, y el error
aparece en el teléfono de alguien. Con contrato versionado e instantánea, ese error aparece en el PR. Sin outbox, una
encuesta tomada sin red se pierde o queda a mitad de camino.

### 2.3 Qué NO es

| Se confunde con | Por qué no es lo mismo |
| --- | --- |
| Interfaces C# compartidas | El contrato es la **tabla de métodos + catálogo + transporte**, serializada en `contrato.json`; no interfaces que el contenido referencia (P3) |
| API web del navegador (`navigator.geolocation`, `getUserMedia`) | Prohibidas para el contenido: toda capacidad pasa por el puente, y la compuerta lo prueba (P8, P12) |
| `minShellVersion` | Salió del teléfono: la compatibilidad la decide un **predicado** con rangos con techo (P3) |
| Una migración de base al actualizar | El esquema es del cascarón y fijo (C-1, folio 023); una actualización de contenido nunca migra |
| «Sincronizar antes de actualizar» | Ninguna actualización espera a vaciar el outbox ni descarta pendientes (P13.7) |

### 2.4 El transporte: lo que dice Microsoft y lo que hizo la demo

La documentación de .NET 10 describe el evento nuevo que hace posible servir el contenido bajado (E01 §2, cita de la
documentación de *What's new*):

> «You can now intercept and respond to web requests made from `BlazorWebView` and `HybridWebView` … supplying local
> responses»

**Qué implica.** El cascarón no necesita un servidor HTTP local: atiende cada pedido del WebView respondiendo el archivo
desde la carpeta de la versión activa. E01 fijó las condiciones: usar `HybridWebView` con `WebResourceRequested` (no
`HybridRoot`, que sólo ve el APK), incluir `_framework/hybridwebview.js` y `<base href="/">`, WebView ≥ 94 y archivos
planos (C-1 a C-4).

**Dónde se materializa.** `src/UICascaron.Shell/Hosting/ServidorDeContenido.cs` atiende los pedidos y deja
pasar sin atrapar `_framework/hybridwebview.js` y `POST /__hwvInvokeDotNet`, porque son el transporte del puente y su
dueño es el cascarón (comentario de la L10 y condición de la L53); el transporte figura en el contrato como
`Script: "_framework/hybridwebview.js"` (`Contracts/Puente/TransporteDelPuente.cs` L22). Un arreglo
de integración de E02 obligó a mandar el sobre en ASCII con escapes `\uXXXX`, porque en Android `hybridwebview.js` lleva
el cuerpo en un encabezado HTTP que no admite UTF-8 (en el g42, «¿Qué» llegaba como «�Qu�»;
`src/UICascaron.Content/wwwroot/js/puente.js`).

### 2.5 El predicado de compatibilidad

Antes de activar un contenido, el cascarón negocia con lo que el contenido declara en su manifiesto y, al cargarlo,
el puente cierra el apretón de manos. El recorrido, según el predicado de abajo y la respuesta del handshake
([`Handshake.cs`](Demo/src/UICascaron.Core/Contracts/Puente/Handshake.cs) L3–L10: versión del puente, catálogo y huella; `bridge.ready` es el `Listo(version)`):

```mermaid
sequenceDiagram
    participant Cn as Contenido (manifiesto)
    participant Ca as Cascarón
    participant Pu as Puente
    Ca->>Cn: lee compatibleConPuente, capabilities.requires, motor mínimo
    alt puente fuera de rango, capacidad faltante o motor viejo
        Ca-->>Ca: no activa; sigue la versión anterior con el motivo
    else compatible
        Ca->>Pu: activa y sirve el contenido en el HybridWebView
        Cn->>Pu: bridge.handshake
        Pu-->>Cn: versión del puente + catálogo + huella
        Cn->>Pu: Listo(version)
        Note over Ca,Pu: sin Listo en 2 cargas → rollback por marca (FC-TEM-01)
    end
```

```csharp
        if (!manifiesto.CompatibleConPuente.Contiene(entorno.VersionDelPuente))
            motivos.Add($"puente {entorno.VersionDelPuente} fuera de {manifiesto.CompatibleConPuente}");

        foreach (var requisito in manifiesto.Capabilities.Requires)
        {
            var entrada = entorno.Catalogo.FirstOrDefault(e => string.Equals(e.Id, requisito.Id, StringComparison.Ordinal));
            if (entrada is null)
                motivos.Add($"requires «{requisito.Id}»: el catálogo del cascarón no la tiene");
            else if (!requisito.Rango.Contiene(entrada.Version))
                motivos.Add($"requires «{requisito.Id}»: versión {entrada.Version} fuera de {requisito.Rango}");
        }
```

*Fuente: [`Demo/src/UICascaron.Core/Update/PredicadoDeCompatibilidad.cs`](Demo/src/UICascaron.Core/Update/PredicadoDeCompatibilidad.cs) L44–L54, en `MotivosDelContrato`; versión fijada por `sha256` 9e8a3322e995 del archivo (`sha256sum` de la ruta, primeros 12 dígitos).*

El predicado evalúa siempre las tres dimensiones (puente, `requires`, motor), aunque la primera falle, para que el
diagnóstico diga todo lo que falta (comentario de la L14). El motor mínimo nunca baja de
`ParametrosDeProducto.WebViewMinimo = 94`.

**Con el ingreso `Api` o con `-p:FcDesbloqueo=Sistema`** ([ADR-0002](Decisiones/ADR-0002-Autenticacion-Por-Piezas.md)), el cascarón suma una condición:
el contenido tiene que declarar `auth.session >=2.0.0` en `requires`. Un contenido que no la declara no se activa:
sigue el anterior que sí la declare o, si no hay ninguno, el cascarón muestra su pantalla con el motivo. Al arrancar
vuelve a evaluar el contenido activo, así que un contenido viejo ya activado tampoco se ve sin la puerta.

### 2.6 Cómo se clasifica un cambio del puente

| Cambio | Clase | Qué hacer |
| --- | --- | --- |
| Método nuevo, entrada nueva del catálogo, campo opcional nuevo en una respuesta | **Menor** | Subir el menor de `versionado/puente.json` y regenerar `contrato.json` |
| Método quitado, parámetro obligatorio nuevo, cambio de tipo o de forma, cambio del transporte | **Mayor** | Nuevo mayor del puente, índice nuevo `/canal/puente-N+1/` con su semilla, cascarón por tienda |

El incremento de red y autenticación fue todo menor: 1.0.0 → 1.1.0, con métodos `actions.*`, `outbox.sendNow`,
`auth.*` y campos opcionales `estado`, `motivo` en `network.status`
([DISENO §6](Demo/DISENO-RED-Y-AUTENTICACION.md#6-contrato-del-puente-110-120-desde-el-login-tradicional)).
El login tradicional sumó otro incremento menor, 1.1.0 → 1.2.0: los métodos `auth.signInWithPassword` y
`auth.lock`, y `auth.session` 1.1.0 (DISENO §6). El portado a iOS lo llevó a 1.3.0: los eventos se entregan
evaluando `window.puenteRecibirEvento(texto)` en la página; el receptor no cambió, y la compuerta lo clasifica menor.

El ingreso `Api` llevó el puente a **2.0.0**, con `auth.session` 2.0.0: `SesionInformada.modo` admite `"api"` y hay
estados que un contenido viejo no sabe leer. La regla P7 de la compuerta dice que si una entrada del catálogo cambia de
mayor, cambia de mayor el puente. Si no, el contenido publicado que pide `auth.session <2.0.0` dejaría de encontrarla y
se abriría sin puerta. El índice del canal pasa a `puente-2`.

El desbloqueo con la seguridad del sistema (pieza A) lo llevó a **2.1.0**, con `auth.session` 2.1.0: la sesión
`"dispositivo"` también puede estar `bloqueada`. Es semántica nueva sin valores nuevos, así que el cambio es menor.
Un contenido 2.0.0 no sabe que «dispositivo» se bloquea: por eso, con `Sistema`, el cascarón tapa el contenido con su
propia pantalla mientras la app está bloqueada (DISENO §6).

La cámara lo llevó a **2.2.0**: entrada nueva `camera.capture` 1.0.0 y métodos nuevos `camera.capture` y
`camera.discard`. Nada se quitó ni cambió de forma, así que es menor. Los paquetes pasaron a 0.4.0 y el contenedor a
2.2.0.

### 2.7 Encuestas tomadas con una versión cuando llega otra (P13)

Diez reglas del dictamen, resumidas en las que el desarrollador toca:

1. Cada respuesta guarda `{encuestaId, versionDefinicion}` desde que se empieza a cargar.
2. La encuesta en curso termina con su versión; la nueva aplica a la próxima.
3. El cliente conserva toda definición con respuestas pendientes.
4. El servidor acepta versiones publicadas y no retiradas.
5. Retirar una versión de definición se anuncia en el índice con 30 días de aviso; una respuesta de una versión
   retirada va a carta muerta, visible, nunca se borra.
6. Dentro de un `encuestaId`, el nombre y el tipo de un campo publicado no cambian; agregar preguntas, corregir textos
   y aflojar restricciones sí. Un cambio destructivo es un `encuestaId` nuevo.

La regla 1 se materializa en el dominio portado del caso base, que suma dos campos a la respuesta
([`MAPA-CASO-BASE.md`](Demo/MAPA-CASO-BASE.md),
fila `Domain/Entities/RespuestaDeEncuesta.cs`, «Adaptado»).

### 2.8 El estado de cada envío (contrato vigente desde el puente 2.5.0)

**Qué falta.** Hoy el puente informa sólo cuentas: `outbox.status` y `outbox.changed` dicen cuántas filas esperan y
cuántas quedaron en carta muerta
([`TablaDeMetodos.cs`](Demo/src/UICascaron.Core/Contracts/Puente/TablaDeMetodos.cs) L66–L69 y L180). Con eso, una
pantalla no puede decir si *su* registro salió: con dos pendientes, la cuenta en 0 puede venir del otro. El cascarón sí
lo sabe: cada fila guarda su estado (`Pendiente`, `Enviada`, `Rechazada`, `Error`) y la hora en que se aceptó
([`Tablas.cs`](Demo/src/UICascaron.Shell/Data/Tablas.cs) L57–L66;
[`SincronizadorDelOutbox.cs`](Demo/src/UICascaron.Shell/Sync/SincronizadorDelOutbox.cs) L186–L188).

**Contrato**, vigente desde el puente 2.5.0, por clave de envío (la clave de idempotencia de la fila):

| Pieza | Cambio | Forma |
| --- | --- | --- |
| `outbox.items` | Método nuevo | Entrada: `claves: string[]` (opcional; sin ella, las filas del dueño visible de las últimas 24 h). Salida: `envios: EstadoDeEnvio[]` |
| `EstadoDeEnvio` | Tipo nuevo | `clave: string`, `estado: "pendiente" \| "enviando" \| "enviado" \| "rechazado" \| "enRevision"` (`enRevision`: «recibida, en revisión», K3 3), `intentos: int`, `enviadoEn: long` (opcional, ms Unix), `motivo: string` (opcional, con palabras de la persona) |
| `outbox.status` | Campo opcional nuevo en la respuesta | `enviando: int` |
| `outbox.changed` | Campos opcionales nuevos | `enviando: int`, `claves: string[]` (las que cambiaron de estado) |

- **`adjuntos`** (ADR-0004, K2-1 y K2-8): campo opcional de `EstadoDeEnvio`, sólo en filas con adjuntos, con dos listas
  de ids: `subidos` (los que el receptor aceptó) y `faltan` (los que el receptor dice que le faltan, de su `paquete`).
  Con un campo opcional, `avance: [{id, bytes, confirmados}]` (ADR-0004, K2-12; Propuesta §3.4): por cada adjunto
  pendiente que sube por partes, sus bytes y los que el receptor ya confirmó (el último `Upload-Offset`). No aparece si
  ninguno va por partes ([FC-TEM-07 §2.7](07-Red-Y-Autenticacion.md#27-fotos-en-el-envío)). Entra en el puente 2.5.0.
- **`enviado`, con la regla del paquete completo:** si el receptor contesta con `paquete`, la fila es `enviado` sólo con
  `completo` o `cerradoSinAdjunto`; con `incompleto` sigue `pendiente`, sin sumar intentos
  ([FC-TEM-07 §2.7](07-Red-Y-Autenticacion.md#27-fotos-en-el-envío)). Sin `paquete`, como antes: cuando llegaron la
  respuesta y todas sus fotos.
- **`enviando`** es el estado de una fila mientras dura su envío; en `outbox.status` y `outbox.changed` cuenta las pendientes que están saliendo (siguen sumando en `pendientes`). `Rechazada` y `Error` se informan los dos como
  `rechazado`, y `motivo` dice cuál fue.
- **Sólo el dueño visible.** Como `outbox.status`, cuenta y lista sólo las filas de la sesión que ve la pantalla
  ([DISENO §3.5](Demo/DISENO-RED-Y-AUTENTICACION.md), «Qué se ve»).
- **El recibo de lo enviado** se conserva al menos 24 h, para que una pantalla abierta después diga «Enviado a las
  HH:MM».
- **Clase del cambio:** menor, por §2.6 (método nuevo y campos opcionales). El simulador se actualiza en el mismo PR
  (`Conocimientos/Knowledge-Blazor-WebAssembly.md` §8).

Qué muestra cada estado, con su texto y su color: `Conocimientos/Knowledge-Blazor-WebAssembly.md` §6.5.

#### 2.8.1 Anulación de un envío (puente 2.7.0; el PO, 20/12/2026: «se anula y, si hace falta, se hace una nueva»)
- `outbox.anular {claveDeEnvio, motivo: {codigo, texto?}, reemplazadaPor?}` → `{anulada}`. `codigo` lo define cada app (`ya_respondio`, `error_de_carga`); el framework lo valida (no vacío, hasta 64 caracteres, sin espacios) y no lo interpreta. Escritura: dueño visible, sesión y desbloqueo. La misma otra vez no cambia nada; con el mismo motivo y sólo `reemplazadaPor` nuevo, la completa; otro motivo, error.
- La anulación es una fila más del outbox (clave `{clave}#anulacion`) y sale **después** de la original: espera mientras la original esté pendiente; si está rechazada o en carta muerta, sale igual y el receptor decide. La original no se toca ni se borra.
- `outbox.items` suma, en la original, `anulada: {codigo, texto?, el (ms Unix), reemplazadaPor?, enviada}`, opcional.
- `outbox.datos {claveDeEnvio}` → `{datos}`: la carga de la fila, para abrir la nueva con los datos de la anulada, o `null`. Hoy el outbox no borra filas: la carga queda mientras la app conserve sus datos.
- Bitácora: `outbox: anulación de {clave} ({codigo}) en cola` y `outbox: anulación de {clave} ({codigo}) enviada (HTTP {n})`.

### 2.9 Fotos

**El contrato.** `camera.capture {maxLado, calidad}` saca una foto con la cámara del sistema. `maxLado` va de 256 a
4096 (1600 por defecto) y `calidad` de 30 a 95 (80). Responde `{foto: {id, tipo, ancho, alto, bytes, miniatura}}`.
La miniatura es un data URL de 32 KB como mucho. **La foto completa nunca cruza el puente:** queda en el cascarón y el
contenido la nombra por su `id`. `camera.discard {id}` borra una foto que no se adjuntó.

| Caso | Respuesta |
| --- | --- |
| La persona cancela | `{foto: null}`, sin error |
| Permiso negado | -32003 con «Podés volver a intentarlo»; negado para siempre, el mismo código con el camino a Ajustes. El almacenamiento tiene sus dos textos propios |
| Teléfono sin cámara | -32002 |
| `maxLado` o `calidad` fuera de rango | -32602 |
| App bloqueada | -32005 |

**Sin ubicación.** El cascarón quita los metadatos que pueden llevarla sin recomprimir: APP1 (Exif y XMP), APP13,
COM, APP2 que no sea ICC y todo lo que viene después del fin de imagen.

**Dónde queda.** En `AppDataDirectory/fotos`: `sueltas/` mientras no se adjuntó y `envios/{clave}/` cuando se registró
la respuesta. Con `-p:FcDesbloqueo=Sistema`, la carpeta queda fuera de la copia de seguridad. Al arrancar se borran
las sueltas que nadie nombra y las carpetas de `envios/` que no son de una fila sin enviar.

**La regla de enviada.** Las fotos van en `envio.fotos`, dentro del envío; al lado se rechaza. Sale primero la
respuesta y después cada foto. La fila queda `Enviada` sólo cuando llegaron todas; una foto que falta en el teléfono
la deja `Rechazada` con su motivo
([FC-TEM-07](07-Red-Y-Autenticacion.md#27-fotos-en-el-envío)).

**Clase del cambio:** menor, por §2.6. El simulador del puente lo imita con `?camara=1`
([README de la demo](Demo/README.md)).

### 2.10 El puente 2.4.0

El puente 2.4.0 suma tres métodos y no cambia ninguno de los que había: es un **cambio menor** por §2.6. Un contenido
que los usa pregunta antes por la versión (§2.5); con un cascarón de puente 2.3, no los llama.

| Método | Parámetros | Respuesta | Para qué |
| --- | --- | --- | --- |
| `camera.pending` | — | `{foto?, perdida?}` | Si el sistema mató el proceso con la cámara abierta, entrega la foto recuperada (`foto`, igual que en `camera.capture`) o `{perdida: true}`. Contesta **una sola vez**; sin captura interrumpida, contesta vacío. Pide la capacidad `camera.capture` |
| `diagnostics.lastExit` | — | `{cierre?}` | La causa del cierre anterior, si fue anormal: clase (bajo memoria, falla nativa, ANR, falla administrada u otro), texto, fecha y código. Se avisa una vez |
| `diagnostics.reportFault` | `mensaje`, `detalle?`, `pantalla?` | `{}` | El contenido anota una falla propia (por ejemplo, la que atrapó el límite de error de una pantalla) en el registro de fallas del cascarón |

**`camera.pending` y la muerte del proceso.** En Android, antes de abrir la cámara el cascarón guarda en la
configuración una marca con el archivo de destino (`files/camara`, con un FileProvider propio). Si la app vuelve en un
proceso nuevo, el desenlace se decide por el archivo: si existe y es una imagen, se procesa como cualquier foto (sin
metadatos de ubicación, a `sueltas/`) y se entrega; si no, la captura se da por perdida. El componente `CampoDeFotos`
del Kit guarda el borrador antes de cada captura y llama a `camera.pending` al volver a su pantalla. La limpieza del
arranque conserva las sueltas que nombra un documento del contenido.

**`diagnostics.lastExit` en Android.** Sale de `ActivityManager.getHistoricalProcessExitReasons`, que existe desde
Android 11; antes, el método responde sin cierre. Un cierre forzado desde afuera (`am kill`, «Forzar detención») no
siempre se distingue de una muerte por memoria: la clase se toma de lo que informa el sistema, no se supone.

**El simulador del navegador** informa 2.4.0 y acepta `?cierre=` para probar la banda del cierre anterior.

### 2.11 El puente 2.5.0: la sincronización con comprobante

**Clase del cambio: menor** (métodos y un evento nuevos; nada cambia de significado). Sale de la Propuesta del expediente 0003, §3.2, y del ADR-0004 (regla 5 y K3 2, 3 y 10). Los métodos no dependen de una capacidad: los tiene todo cascarón desde 2.5.0.

| Fila | Parámetros | Respuesta | Clase |
|---|---|---|---|
| `sync.run` | `subir?: bool`, `bajar?: bool` (los dos `true` por defecto) | `{comprobante: Comprobante}` | `SoloEnLinea` (acción `sync.sincronizar`) |
| `sync.status` | — | `{ultimo?: Comprobante, automatica, desfaseSeg?, avisoDeHora?, novedades?}` | sin acción |
| `sync.setAutomatic` | `red: "apagada" \| "wifi" \| "wifiYDatos"` | `{automatica}` | sin acción; otro valor, error de parámetros |
| evento `sync.changed` | `enCurso: bool`, `comprobante?`, `novedades?` | — | — |

`sync.run` sube con la misma pasada de `outbox.sendNow` (espera que termine) y baja de nuevo, con el camino de `referencias.actualizar`, los conjuntos que el teléfono ya tiene. Los dos métodos viejos no cambian. `sync.changed` sale al empezar (`enCurso: true`, con el comprobante anterior), al terminar (`enCurso: false`, con el nuevo) y cuando cambian las novedades de la bajada manual.

`Comprobante`: `resultado` (`completa` o `incompleta`), `motivo?`, `fin` (ms Unix, en la hora del servidor), `subidas`, `bajadas: {conjunto, version}[]`, `pendientes`, `otrosDuenos` y `enRevision`. Es `completa` si no quedó nada pendiente y la bajada no falló, y se lee «Datos sincronizados». Si no, es `incompleta` y se lee «Sincronización incompleta: …», con el motivo en palabras de la persona: «sin conexión», «quedan N por enviar» o «no se pudo bajar X», separados por «;» si hay más de uno. El cascarón guarda el último comprobante de cada dueño. `pendientes` y `enRevision` son del dueño visible; `otrosDuenos` cuenta los pendientes de las otras cuentas del teléfono (respuesta 4 del PO).

Hay dos campos opcionales que no estaban en la Propuesta. `avisoDeHora` trae «Revisá la hora del teléfono» cuando el desfase pasa `-p:FcUmbralDeDesfaseSeg`. `novedades` lista los conjuntos que el servidor tiene en una versión más nueva, con la bajada manual. Un contenido que no los lee sigue andando.

Una fila tomada con una versión retirada (K3 3) termina en el estado `EnRevision` del outbox: «recibida, en revisión». No suma a `pendientes` ni a las rechazadas de `outbox.changed`, y la pantalla del contenido no la muestra como error. En el Kit, `Red/Sincronizar.razor` reemplaza a «Enviar ahora» en la demo: tiene el botón, el último comprobante con su hora, el aviso de hora y las novedades.

### 2.12 El puente 2.6.0: la configuración en dos capas

El puente 2.6.0 suma, sobre el 2.5.0 de §2.11, dos métodos, un evento y una entrada del catálogo, y no cambia ninguno de los
que había: es un **cambio menor** por §2.6. Un cascarón anterior contesta `MetodoInexistente`; el contenido pregunta antes por la
capacidad `config.managed` (§2.5). La configuración tiene dos capas: la del administrador, que baja del servidor con
ajustes **fijos** o **sugeridos**, y la de la persona (ADR-0005).

| Método o evento | Parámetros | Respuesta | Para qué |
| --- | --- | --- | --- |
| `config.get` | `claves?` | `{ajustes, version?, acceso, avisos}` | Los ajustes que rigen, todos o los pedidos. Cada `Ajuste` trae `clave`, `valor`, `modo` (`fijo`, `sugerido`, `usuario` o `defecto`), `motivo` del administrador si es fijo, `fecha` si es del usuario y `libre`. El orden es fijo > usuario > sugerido > defecto (ADR-0005, K2-1). `version` falta si nunca se aplicó una configuración; `acceso` es `abierta` o `cerrada`; `avisos` trae los «volver a lo sugerido» aplicados |
| `config.set` | `clave`, `valor` | `{ajuste}` | La persona elige un valor: va a la capa usuario de la cuenta de la sesión, o de la instalación sin cuenta (respuesta 8 del PO). Es la acción `SoloLocal` `configuracion.ajustar` |
| `config.changed` (evento) | `{claves, version}` | — | Se aplicó una configuración en un punto seguro (al arrancar, al volver al frente o al terminar una ronda de sincronización) y cambió el valor, el modo o el motivo de esas claves |

**Entrada del catálogo.** `config.managed` 1.0.0: el cascarón resuelve la configuración en dos capas y atiende
`config.get` y `config.set`.

**Errores.** `config.set` se niega con un código del puente y el texto para mostrar:

| Código | Nombre | Cuándo | Fuente |
| --- | --- | --- | --- |
| -32008 | `AjusteFijo` | La clave está fija (`data.motivo`: el motivo del administrador), la configuración está cerrada (`data.motivo`: `configuracion_cerrada`) o la clave es `config.acceso` (`data.motivo`: `solo_administrador`). Las claves libres —tema, tamaño de letra e idioma— nunca se niegan | ADR-0005, §2 y K2-15; respuesta 9 del PO |
| -32009 | `AjusteDesconocido` | El esquema de la app no conoce la clave | ADR-0005, K2-5 |
| -32010 | `ValorInvalido` | El valor no es del tipo de la clave o no está entre sus opciones | ADR-0005, K2-5 |

**La versión de la configuración.** Es `{epoca, numero}` y se compara primero por la época. El teléfono rechaza toda
versión menor que la aplicada (ADR-0005, K2-4). Por eso el receptor de la demo lleva el número **por
equipo**: guarda la huella de la configuración efectiva de cada equipo y sube su número cuando la huella cambia, también
cuando se borra la excepción del equipo. La época es la del receptor y nace con sus datos: si se borran, la época nueva
es mayor y ningún equipo queda trabado. `Demo/scripts/probar-configuracion.sh` prueba el caso.

**En el Kit y en la demo.** `BridgeClient.ConfigGetAsync` y `ConfigSetAsync` son las dos filas; `AjusteFijo` llega como
`BridgeException` con `EsAjusteFijo` y el `Motivo`. `ConfiguracionDelContenido` guarda la última respuesta y la vuelve a
pedir con `config.changed`. La página «Ajustes» del menú muestra cada ajuste con su candado y «Lo definió el
administrador: <motivo>», o «Sugerido (lo podés cambiar)»; con el acceso cerrado deshabilita todo salvo las claves libres.
La página guarda y muestra: el comportamiento de cada ajuste (tema, red, envío) no está conectado.

**El simulador del navegador** informa 2.7.0, con `config.get` y `config.set` contra el esquema de la demo en memoria;
`?acceso=cerrada` cierra la configuración.
### 2.13 El puente 2.9.0: el trabajo de fondo de la bandeja

El puente 2.9.0 suma, sobre el 2.8.0 (la anulación de §2.8.1 en 2.7.0 y la primera entrada de FC-TEM-07 §2.4.1.1
en 2.8.0), dos campos opcionales a un método y a un evento, dos métodos y una entrada
del catálogo, y no cambia ninguno de los que había: es un **cambio menor** por §2.6. Un cascarón anterior no manda los
campos nuevos y contesta `MetodoInexistente` a `notifications.*`; el contenido pregunta antes por la capacidad
`notifications.local` (§2.5).

| Método o evento | Parámetros | Respuesta | Para qué |
| --- | --- | --- | --- |
| `outbox.status`, `outbox.changed` | — | `otrosDuenos?`, `segundoPlano?` | Las filas pendientes de otros dueños del teléfono, sin datos de ellas (el PO, 21/12/2026, K3 4), y qué hace el trabajo de fondo con las del dueño visible: `envia`, `avisa` o `apagado` (ADR-0004, K2-6) |
| `notifications.status` | — | `{permitidas}` | Si el sistema deja publicar avisos. Sin ellos, la app y Diagnóstico muestran «sin avisos» (ADR-0004, regla 6) |
| `notifications.request` | — | `{permitidas}` | Pide el permiso en el uso, con el motivo antes, como `camera.capture` (§2.9). Negado o negado para siempre: `false` |

**Entrada del catálogo.** `notifications.local` 1.0.0 declara `android.permission.POST_NOTIFICATIONS`.

**El trabajo de fondo.** Un solo `JobService` por app, que el `JobScheduler` corre con la red de la clave administrada
`sync.segundoPlano` (`cualquiera`: cualquier red; `wifi`: red no medida; `apagado`: no envía y sólo avisa, el valor de la demo),
persistido con `RECEIVE_BOOT_COMPLETED`. Se programa mientras haya filas pendientes, con el ajuste encendido o apagado (K2-6). En
`Dispositivo` envía; con cuenta pide la credencial del teléfono por dueño (K3 1) y, sin ella, publica «hay N pendientes:
abrí la app» si hay permiso. Guarda la hora de su última corrida, que muestra Diagnóstico. No es una garantía de
entrega: en Doze no corre.

**El simulador del navegador** informa 2.9.0, con `otrosDuenos: 0`, `segundoPlano: "avisa"` y `permitidas: false`.

## 3. Aplicación por escenario

| Escenario | Qué aporta este tema | Según el contexto |
| --- | --- | --- |
| `ESC-1` | El `handshake` le dice al contenido de la semilla qué puede usar | — |
| `ESC-2` | `Listo(version)` es un método del puente: sin él no hay rollback por marca | — |
| `ESC-3` | El predicado rechaza antes de activar; `optional` lo resuelve el contenido | `CTX-2`: motor < 94 → pantalla «WebView viejo»; `CTX-3`: iOS expone el catálogo sólo a la semilla (rama iOS de P12, diseño) |
| `ESC-4` | Outbox con dueño y respuesta atada a su definición | `CTX-5`: sólo sale con la identidad de su dueño (ver [`FC-TEM-07`](07-Red-Y-Autenticacion.md)) |
| `ESC-5` | La instantánea del contrato y la compuerta de definiciones bloquean en `fw-ok` | — |
| `ESC-6` | `auth.*` del puente 2.1.0 (`auth.session` 2.1.0) | `CTX-4`: `auth.status` informa `modo: dispositivo` |
| `ESC-7` | Una obligatoria no descarta ni migra pendientes | No ejecutado en la demo |

## 4. Ejemplos concretos

### 4.1 La respuesta v1 aceptada después de llegar v2 (corrida real)

**Qué demuestra.** P13: la versión de la definición viaja con la respuesta.
**Precondición.** Encuesta tomada sin red con la v1; publicadas la v2 y el contenido 1.1.0.
**Resultado.** E02 paso 5, `receptor-respuestas-final.json`: «1 aceptada: `versionDefinicion: 1`,
`versionContenido: 1.0.0+5d5c2b4`… Carta muerta vacía, 0 duplicados».

### 4.2 La prueba de humo del receptor (corrida de esta guía)

**Qué demuestra.** Que el receptor rechaza respuestas de definiciones no publicadas, inválidas o retiradas, y no
duplica reenvíos.
**Precondición.** Ninguna: `scripts/guion.sh humo` usa sus propias claves en `salida/humo/claves/`.
**Resultado.** Corrida del 2026-10-26 sobre una copia de la demo: «humo: 47 OK, 0 MAL», con carta muerta para
`v7 no está publicada`, `los valores no cumplen la definición v1` y `v1 se retiró … (P13.5)`, y
`reenviosQueNoSeDuplicaron: 1`.

### 4.3 La definición v1 (archivo real)

```json
{
  "encuestaId": "encuesta-movilidad",
  "version": 1,
  "compatibleConContenido": ">=1.0.0 <2.0.0",
  "titulo": "Encuesta de uso del transporte",
```

*Fuente: [`Demo/definiciones/encuesta-movilidad/v1.json`](https://github.com/UICascaron-Framework/UICascaron/blob/antes-del-corte/Demo/definiciones/encuesta-movilidad/v1.json) (etiqueta `antes-del-corte`) L1–L5, árbol de trabajo del 2026-10-26 sin commit; versión fijada por `sha256` c4be9234f718 del archivo (`sha256sum` de la ruta, primeros 12 dígitos).*

`compatibleConContenido` tiene techo (`<2.0.0`): por eso el contenido v2 de la demo es 1.1.0 y no 2.0.0 (comentario del
`.csproj` del contenido).

## 5. Preguntas guía

1. ¿Lo que necesita mi página está en el catálogo? ¿Lo declaro como `requires` u `optional`?
2. ¿Mi cambio al puente es menor o mayor según la tabla de 2.6?
3. ¿Regeneré `contrato.json` (`UICascaron.Tools contrato`) y subí `versionado/puente.json`?
4. ¿Mi cambio a la encuesta conserva nombre y tipo de cada campo publicado?
5. ¿La acción que agrego necesita servidor? ¿Va por el outbox?
6. ¿Algo de mi contenido usa una API web que pida permisos?

## 6. Criterios de calidad

| Bueno | Pobre |
| --- | --- |
| Un solo método `Call(sobre)` y una tabla de métodos versionada | Un método del puente por función, sin versión |
| Toda capacidad del dispositivo por el puente; pedida en el uso, con motivo y salida a ajustes | Permisos pedidos en el arranque «por las dudas» |
| Una capacidad nueva entra con declaración y uso en el mismo binario (P12) | Declarar un permiso para un contenido futuro |
| Outbox escrito en la misma transacción que el cambio local | Encolar después de guardar, con riesgo de perder la fila |
| Definición corregida con versión nueva, nunca reescrita | Editar `v1.json` publicado |

## 7. Anexo — Plantilla comentada

Plantilla para declarar un método nuevo del puente (criterio de esta guía):

```markdown
### Método `<area>.<verbo>`                <!-- ¿El área sigue la convención en inglés (network, outbox, auth…)? -->
- Parámetros: …                            <!-- ¿Alguno es obligatorio nuevo? Entonces es MAYOR -->
- Respuesta: …                             <!-- ¿Sólo agrega campos opcionales? Entonces es MENOR -->
- Capacidad del catálogo: …                <!-- ¿Existe la entrada? ¿Con qué versión y qué permiso declara? -->
- Clase de acción: SoloLocal | Encolable | SoloEnLinea   <!-- ¿Qué pasa sin red? (FC-TEM-07) -->
- Versión del puente: 1.1.0 → 1.2.0        <!-- ¿Coincide con versionado/puente.json y contrato.json? -->
- Prueba: Gate.Tests/Contrato/…            <!-- ¿La instantánea quedó en rojo antes de regenerarla? -->
```

## 8. Observaciones

- **Hecho.** `Permissions-Policy` para negar API web al contenido es defensa adicional NO VERIFICADA en `HybridWebView`
  (P12, folio 037 «deuda declarada»).
- **Hecho.** La aceptación de versiones viejas en un servidor real (ODK Central) es NO VERIFICADA; el receptor de la
  demo es un doble de prueba (P13).
- **Hecho.** iOS: el origen `app://0.0.0.1/` interceptable por esquema propio, ECDSA P-256 y piso 16.4 están
  documentados sin ejecutar (P9).

## 9. Referencias

- Microsoft, *HybridWebView – .NET MAUI* (2026-07-08): https://learn.microsoft.com/en-us/dotnet/maui/user-interface/controls/hybridwebview?view=net-maui-10.0 (consultada el 2026-10-25, N2).
- Dossier [N2](https://github.com/hdcm-dev/Lab-Documentos.Documentacion/blob/7803109ae7fe9bc309de652139d5528252aff931/PROMPTs/Concepts/01-Framework-Concept/OUTPUTs/Bitacoras/Nucleos/N2-Cascaron-Y-Servicios-Nativos.md); [E01 §7](https://github.com/hdcm-dev/Lab-Documentos.Documentacion/blob/7803109ae7fe9bc309de652139d5528252aff931/PROMPTs/Concepts/01-Framework-Concept/OUTPUTs/Ensayos/E01-WASM-Descargado-En-WebView/INFORME.md); [E02](https://github.com/hdcm-dev/Lab-Documentos.Documentacion/blob/7803109ae7fe9bc309de652139d5528252aff931/PROMPTs/Concepts/01-Framework-Concept/OUTPUTs/Ensayos/E02-Demo-Integracion/INFORME.md); dictamen P3, P5, P12, P13 del [folio 035](https://github.com/hdcm-dev/Lab-Documentos.Documentacion/blob/7803109ae7fe9bc309de652139d5528252aff931/PROMPTs/Concepts/01-Framework-Concept/OUTPUTs/Expedientes/0001-Framework-Concept-Maui-Autoactualizable/actuaciones/035-informe-r2-jurado-veredicto.md).
