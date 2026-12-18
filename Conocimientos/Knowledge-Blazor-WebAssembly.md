# Blazor WebAssembly en UICascaron: el contenido que corre dentro del contenedor nativo, cómo se arma y cómo se prueba en un navegador

**Alias:** Blazor-WebAssembly
**Naturaleza:** propio
**Tema:** El contenido de una app UICascaron hecho con Blazor WebAssembly: por qué WebAssembly sin AOT y no Server ni Hybrid, el proyecto y su `index.html` con la CSP, los servicios y el enrutado, la red y la sesión siempre por el puente, el estilo con los tokens del Kit, las reglas que rigen el contenido (estados, textos de red, envío de cada registro, una acción por intención y errores), qué no se copia de las piezas Blazor InteractiveServer, y la prueba en navegador con el puente simulado, con lo que ese medio mide y lo que no
**Consumidor:** un equipo de agentes IA o de personas que construye o revisa el contenido de una app hecha con UICascaron; quien juzga sus pantallas en un navegador
**Condicion-de-carga:** al tocar `src/*.Content` o el Kit (Razor, `index.html`, `.csproj`, `Program.cs`), al agregar una pantalla, al preparar o correr la prueba en navegador, o al adaptar una pieza Blazor pensada para servidor; se carga por secciones según el «Mapa de carga» de §0
**Hereda-de:** `Knowledge-App-Hibrida-OTA-Offline-First.md` (las decisiones de arquitectura; acá, su realización en Blazor WebAssembly)
**Sustituye:** —
**Compatible-con:** `Knowledge-MAUI.md` (el contenedor nativo que lo sirve); demo y plantilla 0.1.6
**Versión:** 1.1
**Estado:** Vigente
**Fecha:** 2026-12-15

---

## 0. Propósito y alcance

Este conocimiento dice **cómo se arma, se ubica y se prueba el contenido Blazor WebAssembly** de una app UICascaron.
La arquitectura está en `Knowledge-App-Hibrida-OTA-Offline-First.md`; el contenedor nativo que lo sirve, en
`Knowledge-MAUI.md`.

**Regla de evidencia.** `[ruta:líneas]` relativa a esta carpeta; `[Libro §x]` para
`../MAUI-Framework-Developer-Guide.md`; las páginas de Microsoft Learn, por su título. Lo que no está ensayado se
marca **propuesta** o **NO VERIFICADO**.

**Mapa de carga.**

| Si vas a… | Cargá |
|---|---|
| entender por qué WebAssembly y no otro modelo | §1 |
| tocar el `.csproj`, `index.html` o la CSP | §2, §3 |
| registrar servicios o pantallas, o usar la red | §4, §5 |
| dar estilo a una pantalla, o escribir sus estados, textos de red, envíos y errores | §6 |
| adaptar una pieza Blazor de servidor | §7 |
| probar o juzgar el contenido en un navegador | §8 |
| diagnosticar un contenido que no arranca o no carga | §9 |
| cerrar un cambio en el contenido | §10 |

## 1. Por qué Blazor WebAssembly sin AOT

- **Lo que se actualiza sin tienda tiene que correr dentro de un WebView** y tocar el teléfono indirectamente. Por
  eso las pantallas son Blazor WebAssembly sin AOT, código intermedio interpretado, y todo acceso al dispositivo pasa
  por el puente [`../Developer-Guide.md:130-136`].
- **Blazor Hybrid no sirve para el contenido.** Corre .NET nativo dentro de la app (Microsoft Learn, *ASP.NET Core
  Blazor hosting models*), así que cada cambio de pantalla sería un cambio de tienda.
- **Blazor Server tampoco.** Necesita una conexión viva con el servidor, y la app tiene que trabajar sin red
  (`Knowledge-App-Hibrida-OTA-Offline-First.md` §1).
- **AOT no es una optimización disponible.** Con AOT, el código descargado deja de ser IL interpretado y cambia de
  clase ante las tiendas. Habilitarlo es una decisión con su propia revisión. La compuerta lo prueba con un rojo
  provocado [`../Demo/src/UICascaron.Content/UICascaron.Content.csproj:17-20`].
- **El costo es el arranque.** La demo mide 6,9 a 7,3 s de primer render en régimen, contra un umbral de 5 s
  [`Knowledge-App-Hibrida-OTA-Offline-First.md:61-62`]. **Propuesta:** una pantalla nueva no agrega trabajo que
  bloquee el handshake, ni en `Program.cs` ni en `MainLayout`.

## 2. El proyecto

| Ajuste | Por qué | Fuente |
|---|---|---|
| `Sdk="Microsoft.NET.Sdk.BlazorWebAssembly"`, `net10.0` | Contenido descargable | [`../Demo/src/UICascaron.Content/UICascaron.Content.csproj:1-14`] |
| `RunAOTCompilation=false` | §1 | [`../Demo/src/UICascaron.Content/UICascaron.Content.csproj:17-20`] |
| `CompressionEnabled=false` | El servidor de contenido devuelve el archivo tal cual y no negocia `Content-Encoding` | [`../Demo/src/UICascaron.Content/UICascaron.Content.csproj:22-24`] |
| `WasmFingerprintAssets=false` | Con huellas, Blazor escribe un `importmap` en línea y la CSP lo bloquea. La integridad la da el índice firmado | [`../Demo/src/UICascaron.Content/UICascaron.Content.csproj:26-29`] |
| `JsonSerializerIsReflectionEnabledByDefault=true` | El contrato del puente se serializa por reflexión | [`../Demo/src/UICascaron.Content/UICascaron.Content.csproj:31-32`] |
| Versión desde `versionado/contenido.json`, SemVer sin *pre-release* | La madurez la da el canal, no un sufijo | [`../Demo/src/UICascaron.Content/UICascaron.Content.csproj:35-58`] |
| `declaracion-del-contenido.json` embebido | Rango del puente y capacidades `requires` y `optional`: una sola fuente para el empaquetador y para el contenido | [`../Demo/src/UICascaron.Content/UICascaron.Content.csproj:72-76`] |
| `Testing/**` fuera del paquete | El puente simulado no viaja | [`../Demo/src/UICascaron.Content/UICascaron.Content.csproj:77-79`] |
| Referencia a Core y al Kit | Las reglas del dominio no se copian: se referencian. El Kit es la parte del contenido que es del framework | [`../Demo/src/UICascaron.Content/UICascaron.Content.csproj:86-91`] |

El **Kit** (`UICascaron.Content.Kit`) es una librería Razor que trae:
- el cliente del puente;
- la sesión, la red y el renderizador de encuestas;
- `css/tokens.css` y `js/puente.js`.

[`../Demo/src/UICascaron.Content.Kit/UICascaron.Content.Kit.csproj:2-10`]

Una app hecha con la plantilla lo recibe como paquete.

## 3. `index.html` y la CSP

- **CSP:**
  - `default-src 'self'; script-src 'self' 'wasm-unsafe-eval'; connect-src 'self'; object-src 'none'`;
  - sin `'unsafe-inline'`: ni scripts ni estilos en línea en `index.html` ni en las páginas;
  - la red del contenido pasa por el puente, no por `fetch`
  - [`../Demo/src/UICascaron.Content/wwwroot/index.html:7-12`].
- **Interop con JavaScript, sólo desde archivos.** Dentro de la página no hay `eval` ni `new Function`, porque la CSP
  no los admite. Un guion de prueba que dependa de ellos falla (§8).
- **`<base href="/">` y `_framework/hybridwebview.js`.** Ese archivo no viene en el paquete: lo sirve el
  `HybridWebView`, porque es el transporte del puente [`../Demo/src/UICascaron.Content/wwwroot/index.html:14-20`].
  - En la prueba en navegador, el servidor de prueba sirve en su lugar el puente simulado (§8).
- **Orden de las hojas:** primero `_content/UICascaron.Content.Kit/css/tokens.css` y después la hoja de la app
  [`../Demo/src/UICascaron.Content/wwwroot/index.html:17-18`].

## 4. Servicios y red

- **`Scoped` equivale a una instancia por arranque del contenido.** En WebAssembly hay un solo usuario por página
  [`../Demo/src/UICascaron.Content/Program.cs:23-26`] (Microsoft Learn, *ASP.NET Core Blazor dependency injection*).
  Un servicio con estado por usuario no necesita nada más.
- **El puente es un solo método.** `BridgeClient` arma los parámetros, y `puente.js` los mete en un sobre JSON-RPC 2.0
  que entrega a `window.HybridWebView.InvokeDotNet('Call', …)`. La respuesta vuelve con `result` o con `error`
  [`../Demo/src/UICascaron.Content.Kit/Bridge/BridgeClient.cs:12-14`]
  [`../Demo/src/UICascaron.Content.Kit/wwwroot/js/puente.js:5-6`].
- **Lo que hace el contenido por el puente:**
  - **la red:** guardar, enviar, consultar referencias;
  - **la sesión:** el contenido nunca ve tokens [`../Demo/src/UICascaron.Content/Program.cs:28-31`];
  - **los datos:** un `HttpClient` del contenido hacia otro origen lo corta la CSP (`connect-src 'self'`) y, en Android,
    también el servidor de contenido (`Knowledge-MAUI.md` §3).
- **Cultura fija.** La PoC fija `es-AR` para números y fechas [`../Demo/src/UICascaron.Content/Program.cs:11-14`].
- **Servicios de la app.** Una app agrega los suyos en `Program.cs`. Las reglas que valen también en las pruebas van
  en un proyecto `net10.0` referenciado, no en el contenido
  [`../Demo/src/UICascaron.Content/Program.cs:33-34`]
  [`../Demo/src/UICascaron.Content/UICascaron.Content.csproj:86-88`].

## 5. Enrutado y marco de las páginas

- **`Router`:**
  - `FocusOnNavigate` lleva el foco al `h1` de cada página, así que toda página tiene uno;
  - `NotFound` dice «No existe esa pantalla» dentro del marco
  - [`../Demo/src/UICascaron.Content/App.razor:1-11`].
- **Rutas profundas.** `/formulario` o `/actas` no son archivos. El servidor que sirve el contenido tiene que responder
  `index.html` para toda ruta sin extensión. El contenedor nativo lo hace sólo sin extensión, y un archivo con extensión
  que falta no se responde [`../Demo/src/UICascaron.Shell/Hosting/ServidorDeContenido.cs:92-94`]. El recorrido
  automático responde `index.html` para toda ruta que no existe, con o sin extensión
  [`../Demo/src/UICascaron.Content/Testing/recorrido.mjs:33-34`].
  - Un servidor estático común da 404 al recargar una ruta profunda. Es un defecto del servidor de prueba, no del
    contenido. Se observó en un juicio en navegador de la PoC (2026-12-12, evidencia local no publicada), porque cada
    emulación de dispositivo recarga la página.
- **`MainLayout`:**
  - espera el handshake con el contenedor nativo antes de mostrar una página;
  - si no hay puente o es incompatible, lo dice en lugar de mostrar pantallas que no podrían guardar nada;
  - con el puente listo, monta el aviso de red arriba de todo y la página dentro de la puerta de sesión
  - [`../Demo/src/UICascaron.Content/Layout/MainLayout.razor:4-12`].

## 6. Estilo, piezas del Kit y reglas del contenido

### 6.1 Qué rige el contenido

El contenido de una app cumple, además de este conocimiento:
- **`Estilo-Web` 0.4.0 §6.1:** rótulos con palabras de la persona, sin códigos del producto, y a lo sumo una acción
  primaria por estado de la vista. Una primaria deshabilitada también cuenta.
- **El piso de estados de cada vista con datos:** vacío, cargando, datos y error (`Estilo-Web` 0.4.0 §5;
  `Template-HTML-Sistema-De-Diseno-V2` 3.2 §6). Mientras carga, la vista lo dice y lleva `aria-busy="true"`: nunca muestra
  «vacío» ni un dato viejo como si fuera el actual.
- **Los criterios de aceptación de `Template-HTML-Sistema-De-Diseno-V2` 3.2 §6** para campos, diálogos y botones en
  curso, con el contrato mínimo de foco de §5.10 (al abrir, mientras está abierto y al cerrar).
- **La guía de estilo** [`../Demo/estilo/Guia-De-Estilo.md` §4] y, en una app de campo, su subestilo
  [`../Demo/estilo/Guia-De-Estilo.md` §6].
- **Las reglas de §6.4 a §6.7:** los textos de los estados de red, el estado del envío de cada registro, una acción por
  intención y cuándo se va un error.

**Las excepciones se declaran** en el comentario de la página: qué regla, por qué y cuándo se cierra. Una pantalla que
enseña una pieza a propósito (un demostrador) también se declara. Lo que no está declarado y no cumple es un defecto.

Por qué: sin esta lista, un juicio de la PoC encontró casi todo como «sin norma», y cada juicio volvía a abrir los mismos
hallazgos.

### 6.2 Tokens y reglas de estilo

- **Tokens:**
  - la hoja de la app usa los tokens de `tokens.css`, generados desde `../Demo/estilo/tokens.json`
    [`../Demo/estilo/Guia-De-Estilo.md` §1];
  - puede darles nombres locales que apunten a un token;
  - nunca escribe un color literal
  - [`../Demo/estilo/Guia-De-Estilo.md` §2] [`../Demo/estilo/Guia-De-Estilo.md` §4].
- **Reglas que se juzgan en cada pantalla** [`../Demo/estilo/Guia-De-Estilo.md` §4]:
  - toque de 48 px (`--tap-min`);
  - el borde de un control con `--line-strong`, que llega a 3:1 [`../Demo/estilo/tokens.json:55`];
  - el motivo de una acción bloqueada, a la vista;
  - el espacio entre botones responde al toque.
  - Los ajustes que salieron de un juicio en navegador de la PoC aplican estas reglas
    ([UICascaron #20](https://github.com/UICascaron-Framework/UICascaron/pull/20)).

### 6.3 Las piezas del Kit

- **Su hoja viene con el paquete** (`css/piezas.css`), enlazada entre `tokens.css` y la hoja de la app
  [`../Demo/estilo/Guia-De-Estilo.md` §2]. Hasta la versión del Kit que la traiga, las reglas `fc-*` están en la
  `app.css` de la demo y una app nueva las copia de ahí.
- **Piezas del Kit para trabajo sin red**, que no se rehacen en la app:

| Pieza | Qué hace | Fuente |
|---|---|---|
| `AvisoDeRed` | Aviso permanente y visible del estado de red, arriba de toda página | [`../Demo/src/UICascaron.Content.Kit/Red/AvisoDeRed.razor:4-6`] |
| `IndicadorDeRed` | El chip de red de la línea de estado | [`../Demo/src/UICascaron.Content.Kit/Red/IndicadorDeRed.razor:5-6`] |
| `BotonDeAccion` | Botón de una acción del negocio: se deshabilita si el contenedor nativo no la permite y muestra el motivo. Parámetro obligatorio `Accion` | [`../Demo/src/UICascaron.Content.Kit/Red/BotonDeAccion.razor:4-6`] [`../Demo/src/UICascaron.Content.Kit/Red/BotonDeAccion.razor:33`] |
| `CartelSoloConsulta` | «Sin conexión: sólo consulta», cuando todas las acciones de escritura de la pantalla quedaron bloqueadas. Parámetro obligatorio `Acciones` | [`../Demo/src/UICascaron.Content.Kit/Red/CartelSoloConsulta.razor:4-6`] [`../Demo/src/UICascaron.Content.Kit/Red/CartelSoloConsulta.razor:23`] |
| `EnviarAhora` | Fuerza una pasada del outbox; sin servidor queda deshabilitado con su motivo | [`../Demo/src/UICascaron.Content.Kit/Red/EnviarAhora.razor:4-6`] |

El nombre de cada acción tiene que coincidir con el que declara el contenedor nativo en `Hosting/AccionesDeLaApp.cs`.
El ejemplo está en la demo [`../Demo/src/UICascaron.Content/Pages/Actas.razor:21`]; la plantilla no trae páginas de
ejemplo.

### 6.4 Los textos de los estados de red

**El aviso dice el estado; la promesa la dice cada acción.** Cada estado tiene un nombre y una sola redacción en cada
pieza. El color de cada estado está en la guía [`../Demo/estilo/Guia-De-Estilo.md` §3].

| Estado | Aviso de arriba (`AvisoDeRed`) | Línea de estado (`IndicadorDeRed`) | Cartel (`CartelSoloConsulta`) | Motivo de una `Encolable` | Motivo de una `SoloEnLinea` |
|---|---|---|---|---|---|
| Sin red | «Sin conexión». Detalle: «El teléfono no tiene señal ni WiFi.» | «Sin conexión» | «Sólo consulta: estas acciones necesitan el servidor» | «Se guarda en el teléfono y se envía cuando vuelva la conexión» | «Necesita conexión» |
| Red sin servidor | «Sin acceso al servidor». Detalle: «Hay red, pero el servidor no responde. Reintentando…» | «Sin servidor» | El mismo de arriba | «Se guarda en el teléfono y se envía cuando responda el servidor» | «Necesita que responda el servidor» |
| En línea por datos móviles | «En línea por datos móviles». Detalle: «Datos móviles» | «En línea (datos móviles)» | «Sólo consulta», si las acciones están bloqueadas por otra causa | Ninguno: se envía | `SoloWiFi`: «Sólo con WiFi» |
| En línea | Ninguno | «En línea» | «Sólo consulta», si las acciones están bloqueadas por otra causa | Ninguno: se envía | Ninguno |

Con la sesión vencida, el motivo de una `Encolable` es «Se guarda en el teléfono y se envía cuando vuelvas a
ingresar». Una `SoloLocal` confirma «Guardado sólo en el teléfono; no se envía».

- **Ninguna pieza general promete.** El aviso y la línea de estado no dicen «se guarda» ni «se envía», porque en la
  misma pantalla puede haber acciones que no guardan.
- **El nombre del estado aparece a lo sumo dos veces por pantalla:** en el aviso y en la línea de estado. El cartel y los
  motivos no lo repiten.
- **«Sin conexión» y «sin servidor» se dicen distinto** [`../Demo/estilo/Guia-De-Estilo.md` §6.2].

**Hoy** el mismo estado tiene cinco fuentes de texto, y dos prometen guardar:
[`../Demo/src/UICascaron.Core/Red/TransicionesDeRed.cs:45-46`]
[`../Demo/src/UICascaron.Content.Kit/Red/IndicadorDeRed.razor:15-16`]
[`../Demo/src/UICascaron.Content.Kit/Red/AvisoDeRed.razor:34-35`]
[`../Demo/src/UICascaron.Content.Kit/Red/CartelSoloConsulta.razor:26`]
[`../Demo/src/UICascaron.Core/Red/PoliticaDeAcciones.cs:311-312`]
[`../Demo/src/UICascaron.Core/Red/PoliticaDeAcciones.cs:327-328`].
La tabla se aplica en la próxima versión del Core y del Kit, con las comprobaciones de texto de `recorrido.mjs` en el
mismo PR.

**Cómo se juzga**, sin red y con red sin servidor, a 360 y a 1440 px: si el cartel está visible, ningún texto de la
página promete guardar, y «Sin conexión» aparece dos veces como mucho.

### 6.5 El estado del envío de cada registro

Lo que una acción `Encolable` escribe tiene un estado de envío. Lo informa el contenedor nativo por clave de envío
(propuesta de contrato en `../02-Cascaron-Puente-Y-Capacidades.md` §2.8), y la pantalla lo muestra con la insignia de la
guía [`../Demo/estilo/Guia-De-Estilo.md` §6.5]:

| Estado | Texto | Color (guía §3) | Cuándo |
|---|---|---|---|
| Por enviar | «Por enviar» | `--secundario` | La fila espera su turno |
| Enviando | «Enviando…» | `--secundario` | Hay un envío en curso para esa clave |
| Enviado | «Enviado a las HH:MM», con la hora local | `--success` | El servidor la aceptó |
| Rechazado | «No se envió: » y el motivo | `--danger` | El servidor la rechazó, o falló sin reintento (carta muerta) |
| Sólo en el teléfono | «Sólo en el teléfono» | Texto neutro | Una `SoloLocal`: no tiene fila de envío |

- **Confirmar en una región que no se desmonta.** Lo que se guardó y lo que se envió se dice en un `role="status"`
  del marco, no del componente que lo disparó. Por qué: «Enviar ahora» se desmonta cuando los pendientes llegan a 0, y
  su «Enviadas: N» se iba con él [`../Demo/src/UICascaron.Content/Layout/MainLayout.razor:61-64`].
- **«Enviado» nunca se deduce de que la cuenta llegó a 0.** Con dos registros pendientes, la cuenta en 0 puede venir del
  otro. Mientras el contrato no tenga el estado por clave, una pantalla puede mostrar «Enviado» con la cuenta en 0 y sin
  rechazadas, sólo como arreglo provisorio declarado (§6.1).
- **La pantalla escucha el cambio.** Un resumen que se dibujó con «Por enviar» cambia solo cuando llega `outbox.changed`
  [`../Demo/src/UICascaron.Content.Kit/Bridge/BridgeSession.cs:177-178`]: no queda un texto fijo.
- **La clave de envío no se muestra como texto de la pantalla.** Es un código del producto: va en un «Detalle para
  soporte» plegado, con botón de copiar.

**Cuánto tarda en salir lo pendiente** al volver la red, y qué se ve mientras tanto, lo fija la política de la demo
(`../07-Red-Y-Autenticacion.md` §2.6).

### 6.6 Una acción por intención

**Lo que la persona quiere hacer tiene un solo botón.** Si hay varios caminos (registrar un acta con el servidor, o sin
servidor con el plan vigente), los elige la app según la red y los datos, y la confirmación dice cuál se usó: «Acta
registrada en el servidor» o «Acta guardada en el teléfono; se envía cuando responda el servidor».

- El rótulo nombra la intención («Registrar acta»), no el camino.
- Si ningún camino está permitido, el botón queda bloqueado con el motivo del primero, a la vista (guía §4).
- Las demás acciones de la vista van como secundarias. A lo sumo una primaria por estado (§6.1).

**Propuesta para el Kit:** `BotonDeAccion` acepta varias acciones en orden de preferencia
(`Acciones="actas.alta, actas.altaConPlan"`), ejecuta la primera permitida y, si ninguna lo está, muestra el motivo.
Hasta que exista, una pantalla con dos caminos visibles los declara como excepción (§6.1). Así hace la PoC en Actas,
que enseña el evaluador a propósito [`../Demo/src/UICascaron.Content/Pages/Actas.razor:6-13`].

Por qué: con «Dar de alta» y «Dar de alta según el plan» habilitados a la vez, el inspector no sabía cuál usar.

**Cómo se juzga**, por estado, a 360 y a 1440 px: `main .fc-boton:not(.fc-boton--secundario)` cuenta 1 como mucho.

### 6.7 Cuándo aparece y cuándo se va un error

- **Aparece al intentar avanzar o registrar**, no mientras se escribe por primera vez.
- **Se va cuando el campo pasa su validación**, en el `change` del campo: no espera al próximo intento. Si al salir del
  campo el valor sigue mal, el error se actualiza ahí.
- **Va unido al campo:** `aria-invalid="true"` y `aria-describedby` al texto del error. Al fallar un intento, el foco va
  al primer campo con error.
- **Un error que no es de un campo** (el envío falló, el servidor rechazó) se queda hasta que la persona actúa o el
  estado cambia. Nunca se va solo por tiempo.

**Hoy** el renderizador de encuestas guarda a propósito los errores del último intento hasta el siguiente
[`../Demo/src/UICascaron.Content.Kit/Survey/EncuestaEnCurso.cs:55`]. Cambia en la próxima versión del Kit, junto con
los atributos `aria`.

Por qué: con los valores ya corregidos, los campos seguían en rojo, y con guantes se volvían a escribir.

**Cómo se juzga**, en el paso 1 del formulario a 360 px: provocar tres errores y corregirlos deja 0 nodos
`[data-testid^="error-"]` y ningún `aria-invalid="true"`.

## 7. Lo que no se copia de las piezas Blazor InteractiveServer

Las plantillas Blazor de los conocimientos de diseño que cita UICascaron son de InteractiveServer
(`Template-Blazor-Interactive-Server-Sistema-De-Diseno-V2`, `Template-Blazor-Interactive-Server-Panel-De-Control`,
por alias). Para el contenido de una app UICascaron se toma **la forma visual** (tokens, BEM, motor de modales
propio, estados de cada vista) y se deja **lo que supone un servidor**:

| En una pieza InteractiveServer | En el contenido UICascaron |
|---|---|
| `@rendermode InteractiveServer`, circuito de SignalR | No existe: todo corre en el WebView, sin conexión |
| `DbContext` o repositorios inyectados en el componente | La base es del contenedor nativo: se guarda y se lee por el puente |
| `AuthenticationStateProvider` del servidor, cookies, `[Authorize]` del servidor | La sesión la tiene el contenedor nativo; el contenido ve sólo su estado (`SesionDelContenido`, puerta de sesión) |
| `HttpClient` hacia la API | Prohibido por la CSP; la red va por el puente y el outbox |
| Servicios `Scoped` por circuito | `Scoped` = uno por arranque (§4) |
| Prerenderizado | No hay servidor que prerenderice |
| Scripts en línea, CDN | Prohibidos por la CSP; todo viaja en el paquete firmado |

Este cuadro es **propuesta** de esta pieza: está razonado sobre la CSP, el puente y los modelos de hospedaje, y no se
ensayó portando una plantilla de servidor completa.

## 8. Probar y juzgar en un navegador

**El medio.** El contenido publicado se sirve con un servidor estático que hace tres cosas:
- responde `Testing/puente-simulado.js` en la ruta `_framework/hybridwebview.js`;
- responde las definiciones en `/sim/definiciones/`;
- responde `index.html` para las rutas que no son archivos (§5).

El contenido no se entera de la diferencia
[`../Demo/src/UICascaron.Content/Testing/puente-simulado.js:1-9`]
[`../Demo/src/UICascaron.Content/Testing/recorrido.mjs:28-34`].

**Estados por la dirección**, sin tocar código. El simulador los recuerda en `sessionStorage` y guarda los datos en
`localStorage`. [`../Demo/src/UICascaron.Content/Testing/puente-simulado.js:11-53`]
[`../Demo/src/UICascaron.Content/Testing/puente-simulado.js:74-82`]

| Parámetro | Estado |
|---|---|
| `?estado=sinRed`, `redSinServidor`, `enLinea`, `enLineaMedida` | El estado combinado de red |
| `?red=0` | Sin conectividad (si no se da `estado`) |
| `?sinpuente=1` | El contenido abierto fuera del contenedor nativo |
| `?plan=vencido` o `?plan=no` | Datos de referencia vencidos o sin bajar |
| `?definicion=2` | Otra versión de la definición del formulario |
| `?sesion=…`, `?sesionFalla=cancelar`, `?ingreso=…` | Estados de la sesión |
| `?catalogo=…`, `?puente=…` | Capacidades y versión del puente que informa el handshake |
| `?reiniciar=1` | Borra los datos guardados |

**Automático.** `Testing/probar-en-navegador.sh`:
1. publica las variantes del contenido (v1, v2 y una sin «Listo»);
2. las recorre en Chromium headless, dentro del contenedor de Playwright, con `recorrido.mjs`;
3. deja cada captura con su `.txt` de tres líneas: qué muestra, cómo se obtuvo y qué se comprobó.

Sale con 1 si falla una comprobación [`../Demo/src/UICascaron.Content/Testing/probar-en-navegador.sh:1-12`].

**`Testing/` es de la demo: la plantilla no lo copia** [`../Demo/scripts/plantilla.sh:23`]. Una app hecha con la
plantilla lo toma de `Demo/src/UICascaron.Content/Testing/` y lo adapta: las rutas y las comprobaciones de
`recorrido.mjs` son las de la PoC, y las variantes que publica el `.sh` también.

**Juicio con un servidor MCP de navegador.** Propuesta, a partir de un juicio de la PoC (2026-12-12, evidencia local
no publicada):
- la evidencia es la de `Juicio-De-Interfaces-En-Navegador-Real` §3.2 (por remisión): capturas por paso a 360, 768
  y 1440 px y en oscuro, árbol de accesibilidad, consola y red;
- **emular, no achicar la ventana.** Cada emulación recarga la página: el servidor necesita la respuesta de rutas
  profundas (§5);
- **guiones como funciones.** El guion que corre en la página es una función, sin `eval` ni `new Function` adentro:
  la CSP los corta (§3);
- **las capturas, como archivos.** Si el servidor MCP corre aislado y no puede escribir en disco, se rescatan de los
  adjuntos del cliente y se guardan con su medida de «listo».

**Las historias de la PoC.** El guion de cada juicio de la PoC las copia sin cambiarlas. Si una pantalla contradice una
historia, el hallazgo es del objeto o la historia se corrige acá, con su PR.

| # | Historia | Clase de la acción | Listo cuando |
|---|---|---|---|
| 1 | Guardar una nota sin red y ver que quedó en el teléfono | `SoloLocal` («documentos.guardar»): no se envía nunca [`../Demo/src/UICascaron.Content/Pages/Inicio.razor:5-9`] | «Notas guardadas» sube en 1 y la confirmación dice «Guardado sólo en el teléfono; no se envía» |
| 2 | Completar el formulario sin red, registrarlo y verlo salir cuando vuelve la red | `Encolable` («formulario.enviar») | El resumen pasa de «Por enviar» a «Enviado» sin tocar nada |
| 3 | Registrar un acta con un dominio: con el servidor o, sin servidor, con el plan vigente; si no se puede, ver por qué | `SoloEnLinea` y `EncolableConDatosVigentes` | El acta aparece en la lista con su estado de envío, o el botón muestra el motivo |

La historia 1 decía «verla salir cuando vuelve la red», pero la nota es `SoloLocal`. La salida al volver la red la cubre
la historia 2.

**El simulador y la recuperación.** Hoy el puente simulado vacía la salida sólo ante un cambio de red en vivo
[`../Demo/src/UICascaron.Content/Testing/puente-simulado.js:400-410`]: al recargar con red y pendientes, no sale nada.
La recuperación (`../07-Red-Y-Autenticacion.md` §2.6) se mide en el emulador, contando lo que llega al receptor.

**Lo que este medio no mide:**
- un recurso que falta: el recorrido responde `index.html` con 200 en vez de 404 (§5);
- el WebView real;
- los tiempos de arranque;
- el puente real con su SQLite, el outbox, la firma y el canal;
- las pantallas nativas.

Eso va a `Knowledge-MAUI.md` §6.

**El simulador puede desfasarse.** Escribe a mano las versiones del catálogo y del puente
[`../MAUI-Framework-Developer-Guide.md:1073`]. Cuando cambia el contrato, se actualiza en el mismo PR.

## 9. Errores conocidos

| Síntoma | Causa | Arreglo |
|---|---|---|
| La CSP bloquea un `importmap` en línea | Huellas en los nombres de los archivos | `WasmFingerprintAssets=false` (§2) |
| El contenido no arranca en el WebView: pantalla en blanco o «Actualizá el WebView» | Android System WebView menor que 94, o iOS menor que 16.4 (SIMD de WebAssembly) | `Knowledge-MAUI.md` §3 |
| 404 al recargar `/actas` en la prueba | El servidor de prueba no responde `index.html` en rutas profundas | §5 |
| «No hay puente» en el navegador | Falta servir el puente simulado en `_framework/hybridwebview.js`, o se abrió con `?sinpuente=1` | §8 |
| Un guion de prueba falla con un error de CSP | `eval` o `new Function` dentro de la página | §3 |

## 10. Lista de control de un cambio en el contenido

- [ ] Nada que pida al teléfono fuera del puente; ningún `HttpClient` a otro origen (§4).
- [ ] Ni script ni estilo en línea; la CSP de `index.html` sin cambios (§3).
- [ ] Cada página con su `h1` y su ruta, probada también recargando la ruta profunda (§5).
- [ ] Ningún color literal; toque, bordes y motivos según la guía de estilo (§6.2).
- [ ] Lo que rige el contenido cumplido o declarado como excepción (§6.1); textos de red, estado del envío, una acción por
      intención y errores según §6.4 a §6.7.
- [ ] Cada acción de escritura con `BotonDeAccion` y la pantalla declarada para `CartelSoloConsulta` (§6.3).
- [ ] La prueba en navegador de la app (adaptada de la demo, §8) en verde, y el juicio en navegador con los estados de
      red de §8.
- [ ] Cada `BotonDeAccion` con una `Accion` que declara el contenedor nativo (§6.3).
- [ ] Si cambió el contrato del puente: el simulador actualizado en el mismo PR (§8).
- [ ] Lo que el navegador no ve queda para el recorrido nativo (`Knowledge-MAUI.md` §6) o «Sin observar».

## 11. Lo que esta pieza no cubre

- **Tema oscuro.** Los tokens son sólo claros; el eje está reservado [`../Demo/estilo/Guia-De-Estilo.md` §6].
- **Pruebas de componentes aisladas** (por ejemplo con bUnit). La demo no las tiene: el contenido se prueba en el
  navegador con el puente simulado (§8). **NO VERIFICADO** si conviene sumarlas.
- **Rendimiento del arranque.** Se mide en un teléfono real, no en el navegador (§8).

## 12. Fuentes

- Código de la demo: `../Demo/src/UICascaron.Content/` y `../Demo/src/UICascaron.Content.Kit/` (las rutas citadas
  arriba).
- `../Developer-Guide.md`, `../MAUI-Framework-Developer-Guide.md`, `../Demo/estilo/Guia-De-Estilo.md`.
- `Knowledge-App-Hibrida-OTA-Offline-First.md` (arquitectura) y `Knowledge-MAUI.md` (contenedor nativo).
- Microsoft Learn: *ASP.NET Core Blazor hosting models*; *ASP.NET Core Blazor dependency injection*.
- Por alias, sin copiar su texto: `Juicio-De-Interfaces-En-Navegador-Real` (evidencia mínima, emulación),
  `Template-Blazor-Interactive-Server-Sistema-De-Diseno-V2` y `Template-Blazor-Interactive-Server-Panel-De-Control`
  (§7).
- Por alias, para lo que rige el contenido (§6.1): `Estilo-Web` 0.4.0 (§5, el piso de estados; §6.1, rótulos y una
  primaria por estado) y `Template-HTML-Sistema-De-Diseno-V2` 3.2 (§5.10, contrato de foco; §6, criterios de aceptación
  de campos, diálogos y botones en curso).
