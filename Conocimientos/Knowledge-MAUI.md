# .NET MAUI en UICascaron: qué va en el contenedor nativo, cómo se compila y cómo se verifica lo que el navegador no ve

**Alias:** MAUI
**Naturaleza:** propio
**Tema:** El contenedor nativo (*native shell*; en la jerga del proyecto, "cascarón") hecho con .NET MAUI: qué vive ahí y qué no, la composición de servicios, el `HybridWebView` que sirve el contenido descargado, las pantallas XAML propias con sus tokens y estados, la compilación para Android e iOS, y la verificación de lo nativo con emulador o teléfono, con su evidencia mínima
**Consumidor:** un equipo de agentes IA o de personas que construye o revisa el contenedor nativo de una app hecha con UICascaron; quien juzga una vista nativa
**Condicion-de-carga:** al tocar `src/*.Shell` (C#, XAML, `.csproj`), al agregar una pantalla nativa o una capacidad del teléfono, al preparar una prueba en emulador o en teléfono, o al juzgar una vista XAML; se carga por secciones según el «Mapa de carga» de §0
**Hereda-de:** `Knowledge-App-Hibrida-OTA-Offline-First.md` (las decisiones de arquitectura; acá, su realización en MAUI)
**Sustituye:** —
**Compatible-con:** `Knowledge-Blazor-WebAssembly.md` (el contenido que corre dentro del `HybridWebView`); demo y plantilla 0.1.6
**Versión:** 1.0
**Estado:** Vigente
**Fecha:** 2026-12-14

---

## 0. Propósito y alcance

Este conocimiento dice **qué va en el contenedor nativo, cómo se compone, cómo se compila y cómo se verifica**, con
.NET MAUI 10. La arquitectura (por qué híbrida, el canal OTA, el outbox, la sesión) está en
`Knowledge-App-Hibrida-OTA-Offline-First.md`, y esta pieza no la repite. El contenido que corre dentro del WebView
tiene su propia pieza: `Knowledge-Blazor-WebAssembly.md`.

**Regla de evidencia.** Igual que en la carpeta: `[ruta:líneas]` relativa a esta carpeta, `[Libro §x]` para
`../MAUI-Framework-Developer-Guide.md`. Lo que no está ensayado se marca **propuesta** o **NO VERIFICADO**.

**Mapa de carga.**

| Si vas a… | Cargá |
|---|---|
| decidir si algo va en el contenedor nativo o en el contenido | §1 |
| registrar un servicio o una pantalla | §2 |
| tocar el `HybridWebView` o el servidor de contenido | §3 |
| hacer o revisar una pantalla XAML | §4 |
| compilar para Android o iOS | §5 |
| verificar una vista nativa o juzgarla | §6 |
| diagnosticar un arranque que falla | §7 |
| cerrar un cambio en el contenedor nativo | §8 |

## 1. Qué va en el contenedor nativo y qué no

El contenedor nativo **se actualiza sólo por tienda**; el contenido, por el canal
[`../Demo/src/UICascaron.Shell/UICascaron.Shell.csproj:3-5`]. De ahí sale la regla para ubicar cada cosa:

| Va en el contenedor nativo (MAUI) | Va en el contenido (Blazor WebAssembly) |
|---|---|
| Lo que toca el teléfono: base SQLite, outbox, red, sesión con el almacén seguro, cámara (desde el puente 2.2.0) o GPS cuando exista | Las pantallas del negocio, sus textos y sus reglas de presentación |
| Las pantallas que se ven **antes** de que haya contenido o **cuando el contenido no puede correr**: arranque, WebView viejo, estado terminal y diagnóstico; ingreso y desbloqueo sólo si se compilan en el contenedor nativo (§4) | Todo lo que tiene que poder cambiar sin pasar por la tienda |
| El actualizador, el servidor de contenido y el puente | Lo que pide al teléfono, siempre por el puente |

- **Una capacidad nueva del teléfono es un cambio de tienda.** Va en el contenedor nativo y en el catálogo del puente.
  [`Knowledge-App-Hibrida-OTA-Offline-First.md:59`] El contenido la declara como `requires` u `optional`
  [`Knowledge-App-Hibrida-OTA-Offline-First.md:155-156`].
- **Una pantalla XAML nueva es casi siempre un error de ubicación.** Sólo se justifica si se tiene que ver sin
  contenido o con el contenido roto.

## 2. Composición: `MauiProgram` y `App`

- **Singletons.** Hay una sola instancia de cada pieza por proceso: una base, un actualizador, un puente y un
  `HybridWebView`. Las pantallas son transitorias y se crean cada vez
  [`../Demo/src/UICascaron.Shell/MauiProgram.cs:15-18`] [`../Demo/src/UICascaron.Shell/MauiProgram.cs:80-85`].
- **EF Core en Android e iOS.** Por defecto, EF arma el modelo compilado en un hilo aparte. En el runtime de Mono, ese
  hilo queda esperando al constructor estático y la app no pasa de la pantalla de presentación, sin error. El
  interruptor `Microsoft.EntityFrameworkCore.Issue31751` lo arma en el mismo hilo
  [`../Demo/src/UICascaron.Shell/MauiProgram.cs:30-39`].
- **Las acciones del negocio las declara la app.** Una app hecha con la plantilla reemplaza la declaración de la PoC
  por la suya [`../Demo/src/UICascaron.Shell/MauiProgram.cs:58-61`].
- **`App`:**
  - suma los tokens (`Estilo.Tokens`) antes de la primera pantalla y fija el tema claro, porque los tokens son sólo
    claros [`../Demo/src/UICascaron.Shell/App.cs:20-24`];
  - arranca siempre por la pantalla de arranque [`../Demo/src/UICascaron.Shell/App.cs:12-15`];
  - en `Stopped` anota la hora para la sesión;
  - en `Resumed` reevalúa la red, consulta el canal y despierta el outbox. MAUI llama a `Resumed` sólo al volver, no
    al abrir [`../Demo/src/UICascaron.Shell/App.cs:27-49`].
- **Barra de navegación.** En Android sale de los tokens; en iOS es la del sistema
  [`../Demo/src/UICascaron.Shell/App.cs:60-63`].

## 3. El `HybridWebView` y el servidor de contenido

- **Uno solo, creado en código** con la versión que decidió el arranque.
  - El contenido descargado lo sirve `WebResourceRequested` desde la carpeta de la versión.
  - `HybridRoot` apunta a una página de reserva del APK y nunca al contenido, porque sólo ve archivos del paquete.
  - El puente es un único objeto, registrado con `SetInvokeJavaScriptTarget`, con un único método: `Call(sobre)`.
  - [`../Demo/src/UICascaron.Shell/Pages/ContenidoPage.xaml.cs:37-46`]
- **Lo que no se atrapa:**
  - `_framework/hybridwebview.js` y `POST /__hwvInvokeDotNet` son el transporte del puente y los sirve el propio
    `HybridWebView`;
  - los archivos se devuelven tal cual, sin `.br` ni `.gz`
  - [`../Demo/src/UICascaron.Shell/Hosting/ServidorDeContenido.cs:5-13`].
- **Origen local fijo** (`0.0.0.1`). En Android se corta todo pedido a otro origen, además de la CSP
  [`../Demo/src/UICascaron.Shell/Hosting/ServidorDeContenido.cs:16-17`]
  [`../Demo/src/UICascaron.Shell/Hosting/ServidorDeContenido.cs:39-40`].
- **Rutas del enrutador.** Una ruta sin extensión es una página de Blazor y se responde con `index.html`
  [`../Demo/src/UICascaron.Shell/Hosting/ServidorDeContenido.cs:92-94`]. Todo servidor que sirva el contenido en una
  prueba tiene que hacer lo mismo (`Knowledge-Blazor-WebAssembly.md` §5).
- **iOS.** Sin el ajuste del `Referer`, el puente sólo anda desde «/»
  [`../Demo/src/UICascaron.Shell/Pages/ContenidoPage.xaml.cs:47-50`].
- **Pisos del motor web:**
  - Android: el runtime de Blazor de .NET 10 necesita Android System WebView 94 o mayor. Se comprueba al arrancar y,
    si no alcanza, se muestra «Actualizá el WebView» sin activar el contenido
    [`../Demo/src/UICascaron.Shell/Hosting/MotorWeb.cs:3-13`]
    [`../Demo/src/UICascaron.Shell/Pages/WebViewViejoPage.xaml:2-4`];
  - iOS: el motor es el WebKit del sistema. El piso es iOS 16.4, porque el runtime se publica con SIMD de WebAssembly
    [`../Demo/src/UICascaron.Shell/UICascaron.Shell.csproj:56-62`].
- **Señales del contenido:**
  - si el contenido no avisa «Listo» en 10 s, la consulta al canal se lanza igual;
  - si el WebView ni pidió el contenido, se anota que la app quizá no llegó al frente
  - [`../Demo/src/UICascaron.Shell/Pages/ContenidoPage.xaml.cs:55-63`].
- **La consola del WebView no llega a logcat en un teléfono real.** Lo que haya que medir dentro del contenido (la
  marca `primer-render`) lo lee el contenedor nativo con un script y lo escribe en su propia bitácora
  [`../Demo/src/UICascaron.Shell/Pages/ContenidoPage.xaml.cs:72-79`].

## 4. Pantallas XAML propias

| Pantalla | Cuándo se ve | Estados a recorrer |
|---|---|---|
| Arranque | Mientras se abre la base y el actualizador decide la versión; no usa la red | Arrancando; mensaje de estado |
| Contenido | Siempre que hay contenido activo: aloja el `HybridWebView` | Normal; con aviso de respuestas en carta muerta |
| WebView viejo | El motor no alcanza el piso | Único |
| Estado terminal | El contenido no puede mostrarse | Los cuatro motivos: sin contenido sano, contenedor nativo no soportado («actualizá la app»), base incompatible y error del arranque. Lo pendiente se conserva y el outbox sigue |
| Diagnóstico | Desde la barra del contenido o el aviso de carta muerta | Las cuatro versiones, el canal, el actualizador, el motor web, la base y el outbox con su carta muerta |
| Ingreso y desbloqueo | **Sólo si se compila con `-p:FcPantallasDeSesion=Cascaron`.** Por defecto, el ingreso y el desbloqueo los muestra la puerta de sesión del contenido | Normal; con motivo de falla a la vista; cerrar sesión |

[`../Demo/src/UICascaron.Shell/Pages/ArranquePage.xaml:2-3`]
[`../Demo/src/UICascaron.Shell/Pages/ContenidoPage.xaml:2-3`]
[`../Demo/src/UICascaron.Shell/Pages/ContenidoPage.xaml:10-18`]
[`../Demo/src/UICascaron.Shell/Pages/EstadoTerminalPage.xaml:2-4`]
[`../Demo/src/UICascaron.Shell/Pages/DiagnosticoPage.xaml:2-4`]
[`../Demo/src/UICascaron.Shell/Pages/ArranquePage.xaml.cs:69-130`]
[`../Demo/src/UICascaron.Shell/Auth/DesbloqueoPage.xaml:15-20`]
[`../Demo/src/UICascaron.Shell/Auth/PresentadorDeSesion.cs:15-16`]
[`../Demo/src/UICascaron.Shell/UICascaron.Shell.csproj:95-105`]

**Tokens.**
- `Estilo/Tokens.xaml` se genera desde `Demo/estilo/tokens.json`, la misma fuente de la hoja del contenido. No se
  edita a mano: se regenera con `scripts/tokens.py`.
- Las páginas usan `{StaticResource Ink}`, `{StaticResource TapMin}` y los demás. Desde el código se usa
  `Estilo.Tokens.Color("Primario")`.
- [`../Demo/src/UICascaron.Shell/Estilo/Tokens.xaml.cs:3-16`] [`../Demo/estilo/Guia-De-Estilo.md` §2]

**Reglas:**
- ningún color literal;
- los controles miden por lo menos `TapMin` (48);
- una acción bloqueada muestra su motivo a la vista;
- cada control que una prueba tiene que encontrar lleva `AutomationId`
  [`../Demo/src/UICascaron.Shell/Auth/IngresoPage.xaml:19-20`]
- [`../Demo/estilo/Guia-De-Estilo.md` §4].

**Pendiente conocido.**
- Las pantallas actuales tienen 11 tamaños de letra literales en XAML (13 cinco veces, 22 cuatro veces, 12 y 24) y
  2 en código [`../Demo/src/UICascaron.Shell/Pages/ContenidoPage.xaml:15`]
  [`../Demo/src/UICascaron.Shell/Pages/ArranquePage.xaml:9`]. Los tokens traen sólo `TextSm`, `Text` y `TextLg`
  (13, 15 y 17), así que los títulos de 22 y 24 no tienen token.
- Ninguna pantalla aplica `TapMin` todavía.

No rompe contraste, pero se aparta de la guía. Una pantalla nueva usa los tokens; un token de título se decide en
`tokens.json`.

## 5. Compilar

- **Destinos según la máquina.** La restauración abarca todos los destinos de la lista y falla (NETSDK1147) si falta
  el workload de alguno.
  - En Linux y Windows se compila sólo Android.
  - En macOS se compila iOS, y además Android si está su workload.
  - [`../Demo/src/UICascaron.Shell/UICascaron.Shell.csproj:22-30`]
- **Android en el contenedor de compilación**, sin instalar nada en la máquina:
  `scripts/contenedor.sh dotnet build src/UICascaron.Shell -c Debug -f net10.0-android -p:RuntimeIdentifier=android-arm64 -p:AndroidPackageFormat=apk -p:FcCanalUrl=https://<servidor-del-canal>`
  - `android-arm64` es para un teléfono; `android-x64`, para el emulador.
  - [`../Demo/src/UICascaron.Shell/UICascaron.Shell.csproj:7-12`]
- **La configuración se fija al compilar** con las propiedades `Fc*`: canal, receptor, emisor OIDC, quién muestra las
  pantallas de sesión y el modo de ingreso. Quedan grabadas en el ensamblado. Sin `FcCanalUrl`, el canal queda en
  `https://canal.invalid` y el APK no llega ni al canal ni al receptor
  [`../Demo/src/UICascaron.Shell/UICascaron.Shell.csproj:90-117`].
- **Ensamblados dentro del APK también en Debug** (`EmbedAssembliesIntoApk`). El APK se instala con `adb install`,
  sin el despliegue rápido del IDE. Sin esto, el proceso aborta al abrir con «No assemblies found»
  [`../Demo/src/UICascaron.Shell/UICascaron.Shell.csproj:48-52`].
- **iOS:**
  - sólo en una Mac con Xcode;
  - el simulador firma ad hoc con las *entitlements* del llavero; sin ellas, el almacén seguro devuelve -34018;
  - todo se compila de antemano, así que el modelo de EF sale compilado de `Data/Compilado/`. Sin eso, el Release
    aborta al abrir. Si cambia el modelo de datos del contenedor nativo, se regenera con `scripts/modelo-compilado.sh`;
    el Debug no lo detecta porque corre con intérprete
  - [`../Demo/src/UICascaron.Shell/UICascaron.Shell.csproj:13-16`]
    [`../Demo/src/UICascaron.Shell/UICascaron.Shell.csproj:64-80`].
- **La CI compila el APK en cada PR** con el workflow «Cascarón», con las versiones de la receta del contenedor
  [`../.github/workflows/cascaron.yml:6-9`] [`../.github/workflows/cascaron.yml:45-51`].
  - Compila con los avisos como error (`CI=true` activa `TreatWarningsAsErrors`). Para reproducirlo en la máquina, se
    compila con `-p:CI=true` [`../Demo/Directory.Build.props:18`] [`../.github/workflows/cascaron.yml:48`].
  - Sólo prueba que compila; no instala ni abre la app.
  - Compila el cascarón de la demo, que usa proyectos y no paquetes.

## 6. Verificar lo nativo

**El navegador no ve lo nativo.** Ni el XAML ni el WebView real: un juicio en navegador sobre el contenido no dice
nada de las pantallas de §4, ni del puente real, ni de los tiempos. En una vista nativa sin emulador ni teléfono el
juicio es **«Sin observar»**, y «Sin observar» nunca da «validado».

**Medios, en este orden:**
1. Emulador Android `x86_64`, con aceleración por hardware (KVM) y un WebView de 94 o más. Un emulador con WebView 83
   sólo llega a «Actualizá el WebView» [`../Demo/README.md:26-27`].
2. Teléfono real, que es el único medio que sirve para los umbrales de tiempo: «Las cifras del emulador no sirven
   para el umbral» [`../Demo/README.md:398-401`].
3. Simulador de iOS, en una Mac [`../Demo/README.md` «El contenedor nativo en iOS»].

La compuerta no corre el emulador: según la estrategia de pruebas, el runner no tiene KVM. Por eso **la prueba en
dispositivo es manual y con registro**, no parte de la compuerta [`../04-Estrategia-De-Pruebas.md:78`] [`../04-Estrategia-De-Pruebas.md:150`].

**Evidencia mínima por recorrido nativo:**

| Pieza | Cómo se obtiene (Android) |
|---|---|
| Una captura por pantalla y por estado de §4 | `adb exec-out screencap -p > <pantalla>-<estado>.png` |
| La traza del dispositivo | `adb logcat -s FC`: la bitácora del contenedor nativo escribe con la etiqueta `FC` [`../Demo/src/UICascaron.Shell/Bitacora.cs:37`]; en iOS, `xcrun simctl spawn booted log stream --level info --predicate 'subsystem == "com.uicascaron.demo"'`; sin `--level info` no sale ninguna línea [`../Demo/src/UICascaron.Shell/Bitacora.cs:9-11`] |
| El guion | Pasos, datos y cómo se provocó cada estado: sin red, sin servidor, WebView viejo, contenido sin «Listo» |
| El dispositivo | Imagen y nivel de API, versión del WebView (`adb shell dumpsys webviewupdate`), versión de la app y del contenido |
| El resultado | Por estado: observado, «Sin observar» con su motivo, o defecto |

**Señales de que el contenido corre:** en la traza, el aviso «Listo» del puente y el estado de red. Si no aparecen,
el problema es del arranque y no de la pantalla (§7).

**Medir lo emulado.** Igual que en el navegador, cada captura dice con qué dispositivo y tamaño se tomó. Un tamaño de
ventana no es un dispositivo (`Juicio-De-Interfaces-En-Navegador-Real` §2.3, por remisión).

## 7. Errores conocidos

| Síntoma | Causa | Arreglo |
|---|---|---|
| Aborta al abrir: «No assemblies found … Fast Deployment» | APK sin ensamblados | `EmbedAssembliesIntoApk` [`../Demo/src/UICascaron.Shell/UICascaron.Shell.csproj:48-51`] |
| Se queda en la pantalla de presentación, sin error | Hilo del modelo de EF bloqueado en Mono | Interruptor `Issue31751` [`../Demo/src/UICascaron.Shell/MauiProgram.cs:32-37`] |
| Release de iOS aborta: «Model building is not supported…» | Modelo de EF armado en ejecución | Modelo compilado [`../Demo/src/UICascaron.Shell/UICascaron.Shell.csproj:69-73`] |
| `SecItemAdd` devuelve -34018 en el simulador | Sin grupo de llavero firmado | *Entitlements* [`../Demo/src/UICascaron.Shell/UICascaron.Shell.csproj:64-67`] |
| «Actualizá el WebView» en el emulador | WebView menor que 94 | Imagen de emulador con un WebView más nuevo |
| El puente anda en «/» y no en otras rutas (iOS) | `Referer` exacto | `RefererDelPuente` [`../Demo/src/UICascaron.Shell/Pages/ContenidoPage.xaml.cs:47-50`] |
| La marca de tiempo no aparece en logcat (teléfono) | La consola del WebView no llega a logcat | Leerla desde el contenedor nativo [`../Demo/src/UICascaron.Shell/Pages/ContenidoPage.xaml.cs:76-79`] |
| El cascarón deja de compilar tras un cambio en Core, y nadie lo ve hasta armar el APK | La compuerta no compilaba el cascarón | Lo atrapa el workflow «Cascarón» (§5) [`../.github/workflows/cascaron.yml:1-3`] |

## 8. Lista de control de un cambio en el contenedor nativo

- [ ] ¿Tiene que estar en el contenedor nativo (§1)? Si no, va al contenido.
- [ ] Si es una capacidad nueva: entra al catálogo del puente, y el contenido la declara (`requires` u `optional`).
- [ ] Servicios registrados como singleton y pantallas como transitorias (§2).
- [ ] XAML sin colores literales, con `TapMin`, tamaños de letra de los tokens y `AutomationId` donde una prueba lo
      busca (§4).
- [ ] Si cambió el modelo de datos: modelo compilado regenerado (`scripts/modelo-compilado.sh`).
- [ ] El workflow «Cascarón» en verde: el APK compila.
- [ ] Recorrido en emulador o teléfono con la evidencia mínima de §6, o «Sin observar» declarado con su motivo.
- [ ] Si cambió algo de iOS: compilado y abierto en el simulador, o declarado sin verificar.

## 9. Lo que esta pieza no cubre

- **Audio, GPS y subida de archivos grandes.** No están en el catálogo del puente de la demo. Cuando se construyan,
  se agregan acá: dónde se piden los permisos, qué pantalla nativa los explica y cómo se prueban. La cámara ya está
  (`camera.capture`, puente 2.2.0): permiso en el uso con el motivo del cascarón antes del diálogo del sistema, y la
  foto queda en el cascarón ([FC-TEM-02 §2.9](../02-Cascaron-Puente-Y-Capacidades.md#29-fotos)).
- **El juicio automático de XAML.** No hay un medio que lo haga; queda el recorrido manual de §6.
- **Tema oscuro.** Los tokens son sólo claros y el contenedor nativo fija el claro (§2).
- **Windows y Mac Catalyst.** No son destinos.

## 10. Fuentes

- Código de la demo: `../Demo/src/UICascaron.Shell/` (las rutas citadas arriba) y `../.github/workflows/cascaron.yml`.
- `../Demo/README.md`, `../04-Estrategia-De-Pruebas.md`, `../Demo/estilo/Guia-De-Estilo.md`.
- `Knowledge-App-Hibrida-OTA-Offline-First.md` (arquitectura) y `Knowledge-Blazor-WebAssembly.md` (contenido).
- Por alias, sin copiar su texto: `Juicio-De-Interfaces-En-Navegador-Real` (medios, «listo» de cada captura,
  emulación).
