# Demo del framework — apps .NET MAUI con pantallas Blazor actualizables sin tienda

Una app Android que se instala una vez por tienda (el **contenedor nativo**, *native shell*; en la jerga del proyecto, "cascarón") y cuyas pantallas de negocio (el **contenido**: contenido web, distribuido como paquete de actualización OTA firmado;
páginas Razor compiladas a Blazor WebAssembly) y encuestas (las **definiciones**, datos JSON) se actualizan
bajándolas de un canal firmado, sin pasar por la tienda.

La explicación completa está en la guía, `../Developer-Guide.md`. Este archivo sólo dice cómo se compila y se
corre la demo y en qué estado está.

> **Desde el corte framework/ejemplo (T1-5, 2026-12-07), `Demo/` es la PoC mínima del framework.**
> - **Qué tiene:** dos pantallas (Inicio y Formulario), una definición genérica (`definiciones/poc-formulario/`), el receptor, el guion y el APK de prueba.
> - **Qué recorre:** publicar → firmar → servir → instalar → «Listo», con una acción de cada clase: «Guardar una nota» (SoloLocal), el formulario (Encolable) y «Enviar ahora» (SoloEnLinea).
> - **Qué salió:** el dominio de la encuesta de movilidad, sus pantallas y su definición quedaron en la etiqueta `antes-del-corte` y los toma EncuestaMovilidadUrbana (`definiciones/trasladadas.json`).
> - **Autoprueba de datos:** `guion.sh autoprueba` ejercita en el teléfono cada lectura de la base del contenedor nativo (R-0003).
>
> Lo que sigue más abajo sobre localidades y la encuesta de tres pasos es la historia medida de la demo (E02, tramo A5), anterior al corte.

## Qué hace falta

- Docker y conexión a internet la primera vez. No hace falta tener .NET instalado: la imagen de compilación sale de
  la receta versionada `contenedor/Dockerfile` (SDK .NET 10.0.400, workload set 10.0.400.1 con `maui-android`
  10.0.20, JDK 17, SDK de Android, python3 y openssl). `scripts/contenedor.sh` la construye sola si no existe
  (`scripts/imagen.sh`, unos minutos la primera vez) y la etiqueta `fc-demo-build:<huella de la receta>`; si la
  receta cambia, se construye otra.
- Para ver el contenido Blazor: un dispositivo Android con Android System WebView 94 o mayor (P1, condición C-3 del
  ensayo E01). Un emulador con WebView 83 sólo llega a la pantalla «WebView viejo» del contenedor nativo. La integración se
  corrió en un emulador Android 13 x86_64 con WebView 155 (ver «Recorrido en el dispositivo»).
- `adb` contra el dispositivo, y que el dispositivo alcance por IP a la máquina que corre el receptor. Ese es el
  único camino de red medido (P11), y se midió sólo con el emulador `fc-android-emu-hpdev` (por Tailscale).
- **Desvío declarado de P11 con el teléfono de medida.** El moto g42 no alcanza por red a la máquina del receptor.
  Con él, el único medio que funcionó (E01) es `guion.sh tunel`: un túnel efímero de cloudflared, que P11 excluye
  como camino de la demo y que acá queda como **medio de laboratorio** (sólo el contenido de la demo, sin secretos,
  se baja con `guion.sh parar`). El candidato de P11, el reenvío inverso de puertos de adb, sigue **NO VERIFICADO**:
  con un servidor adb remoto el reenvío llega a la máquina de ese servidor, no a la del receptor.

## Cómo se compila y se prueba

Todo corre dentro del contenedor, con `scripts/contenedor.sh`, desde esta carpeta:

```bash
scripts/contenedor.sh dotnet build UICascaron.Demo.SinMaui.slnf -c Release   # todo menos el contenedor nativo MAUI
scripts/contenedor.sh dotnet test tests/UICascaron.Core.Tests -c Release      # dominio y contrato
scripts/contenedor.sh dotnet build src/UICascaron.Shell -c Debug \
  -p:RuntimeIdentifier=android-arm64 -p:AndroidPackageFormat=apk                   # el APK del contenedor nativo
```

`UICascaron.Demo.SinMaui.slnf` es la parte que se compila sin el workload de Android: la que corre en la
compuerta rápida del PR. Con `CI=true` los avisos se tratan como errores (`Directory.Build.props`).

Al terminar, `bin/` y `obj/` se pueden borrar sin perder nada; `.gitignore` los excluye.

El equivalente local de la compuerta del PR es `scripts/ci-local.sh` (mismos pasos y orden que
`.github/workflows/framework-concept-demo.yml` de `hdcm-dev/Lab-Documentos`): build sin MAUI con avisos como error, las tres suites, publish y
empaquetado del contenido, y el APK.

## Paquetes del framework

Desde la 0.1.0, el framework se publica como paquetes NuGet, todos con el mismo número (`versionado/paquetes.props`):

| Paquete | Qué trae |
|---|---|
| `UICascaron.Core` | Contrato del puente, actualizador OTA firmado con vuelta atrás, política de acciones sin red y modelo de sesión |
| `UICascaron.Content.Kit` | El lado del contenido Blazor WebAssembly: cliente del puente (`_content/UICascaron.Content.Kit/js/puente.js`), sesión, estado de red, botón de acción, cartel «sólo consulta» y motor de definiciones. La app pone su nombre y su versión en el `.csproj` (`AssemblyMetadata` «NombreDeLaApp» y «ContenidoVersion») y embebe su `declaracion-del-contenido.json` |
| `UICascaron.Tools` | Herramienta de .NET (`dotnet uicascaron …`): empaquetar, firmar el índice, armar la semilla y verificar |

- **En local:** `scripts/paquetes.sh [carpeta]` los deja en un feed local (por defecto `salida/feed`). Un ejemplo prueba ahí un cambio del framework sin publicarlo.
- **Publicados:** el workflow «Paquetes» los publica en GitHub Packages de la organización al empujar la etiqueta `v{versión}`. Para instalarlos hace falta un token con `read:packages`, también para paquetes públicos (regla de GitHub Packages):

```xml
<!-- nuget.config de la app -->
<configuration>
  <packageSources>
    <add key="uicascaron" value="https://nuget.pkg.github.com/UICascaron-Framework/index.json" />
  </packageSources>
  <packageSourceCredentials>
    <uicascaron>
      <add key="Username" value="TU_USUARIO" />
      <add key="ClearTextPassword" value="%GITHUB_PACKAGES_TOKEN%" />
    </uicascaron>
  </packageSourceCredentials>
</configuration>
```

Dentro de este repo, la PoC referencia los proyectos directamente: es la misma solución. Los ejemplos, que viven en otros repos, sólo los consumen como paquete.

### Plantilla de app: `uicascaron-app`

`UICascaron.Templates` trae la plantilla de una app nueva hecha con el framework:

```bash
dotnet new install UICascaron.Templates          # del feed de GitHub Packages (o --add-source con el feed local)
dotnet new uicascaron-app -n MiApp               # carpeta MiApp/, paquete Android com.uicascaron.miapp
```

- **`src/MiApp.Shell`:** el contenedor nativo de este repo, con `UICascaron.Core` como paquete. Las acciones del negocio se declaran en `Hosting/AccionesDeLaApp.cs`.
- **`src/MiApp.Content`:** un contenido mínimo, con `UICascaron.Content.Kit` como paquete.
- **`scripts/guion.sh`:** el mismo guion de esta demo, que usa `UICascaron.Tools` como herramienta local de .NET (`.config/dotnet-tools.json`). Trae también la receta del contenedor de compilación y el versionado.

La plantilla la arma `scripts/plantilla.sh` a partir de `src/UICascaron.Shell` y del contenido de la PoC: el repo no versiona una copia del cascarón. `scripts/paquetes.sh` la empaqueta junto con los otros tres. El código fuente va como `copyOnly`, porque `dotnet new` toma los `#if ANDROID` como condiciones de la plantilla y borraría el código de cada plataforma.

## Cómo se corre la demo

Todo pasa por el guion único, `scripts/guion.sh` (`scripts/guion.sh` sin argumentos lista los subcomandos). Desde
esta carpeta, con `IP` = la IP con la que el dispositivo llega a esta máquina:

```bash
HOST=receptor.example.net                        # el nombre por el que el dispositivo llega a esta máquina (en Android, el nombre completo: no aplica dominios de búsqueda)
scripts/guion.sh claves                             # par ECDSA de demostración (la privada no se versiona); ver abajo
scripts/guion.sh publicar v1                        # contenido 1.0.0, sin AOT, archivos planos
scripts/guion.sh definicion v1                      # encuesta-movilidad v1
scripts/guion.sh firmar                             # índice firmado, expires = ahora + 30 días
scripts/guion.sh semilla                            # lo que ofrece el índice → semilla/ (va dentro del APK)
FC_TLS_DNS=$HOST scripts/guion.sh tls               # CA y certificado HTTPS de demostración con ese nombre (claves/tls/, no se versiona); FC_TLS_IPS=<ip> sólo si llega por IP
scripts/guion.sh servir                             # receptor didáctico en https://0.0.0.0:8099
FC_RID=android-x64 FC_URL_CANAL=https://$HOST:8099 scripts/guion.sh apk   # android-arm64 para un teléfono
export FC_ADB_CONTENEDOR=adb-contenedor           # sólo si adb vive en un contenedor
scripts/guion.sh dispositivo -H <host> -P <puerto> -s <serie>   # comprueba WebView ≥ 94
scripts/guion.sh instalar    -H <host> -P <puerto> -s <serie>
scripts/guion.sh tpr         -H <host> -P <puerto> -s <serie>   # P1: 5 arranques en frío y el TPR de cada uno
```

**Las claves en un clon nuevo.** El clon trae `claves/publica-demo.pem` y `semilla/` (firmada con su privada), pero no
la privada. `guion.sh claves` se niega a pisar la pública sin `--forzar`. Con `claves --forzar` se genera un par nuevo,
y entonces hay que rehacer `publicar v1`, `definicion v1`, `firmar` y `semilla` **antes** de compilar el APK: si no, el
contenedor nativo descarta la semilla («semilla: firma rechazada») y arranca sin contenido. La compuerta lo frena:
`Gate.Tests` verifica `semilla/indice.json.sig` con `claves/publica-demo.pem` (`SemillaTests`). `guion.sh demo` hace
todo eso solo.

**Con el teléfono de medida (desvío de P11):** en lugar de `FC_URL_CANAL`, `scripts/guion.sh tunel` después de
`servir`, y `scripts/guion.sh apk` toma la URL del túnel. Al terminar, `scripts/guion.sh parar` baja el túnel.

Después, el recorrido v1 → v2 (lo mismo que hace `scripts/guion.sh demo`, que pide un paso manual):

| Paso | Comando | Qué tiene que pasar |
| --- | --- | --- |
| 1 | abrir la app | instala la semilla (contenido 1.0.0, definición v1) y la muestra |
| 2 | `parar`; tomar una encuesta en la app | queda «Por enviar: 1» en el outbox, con la definición v1 |
| 3 | `publicar v2`, `definicion v2`, `firmar`, `servir`; abrir en frío | se sigue viendo 1.0.0 (N = 0); el outbox se envía; v2 se baja a staging |
| 4 | abrir en frío | se activa 1.1.0 antes de mostrar (cabecera azul, «Novedades»); la encuesta nueva usa v2 |
| 5 | `respuestas` | la respuesta tomada con v1 figura aceptada con `versionDefinicion: 1` (P13) |
| 6 | `firma-invalida`; abrir en frío; `firmar` | `Rechazado FirmaInvalida`, sigue 1.1.0 |
| 7 | `publicar sin-listo`, `firmar`; abrir en frío cuatro veces | 1.2.0 se baja; se activa y empieza a cargar sin avisar «Listo»; se reintenta; en el cuarto arranque vuelve a 1.1.0 y queda como fallida |

**Cuándo una versión cuenta como fallida (P2, rollback por marca).** Al activar una versión, el contenedor nativo le pone la
marca «pendiente», que el contenido borra con `Listo(version)`. La marca sola no prueba que el contenido falló: la
persona pudo cerrar la app mientras cargaba. Por eso el contenedor nativo anota cada arranque en que el WebView **empezó a
cargar** la versión pendiente (pidió `_framework/dotnet.js`), y sólo cuando eso pasó
`Actualizador.CargasSinListoParaFallar` veces (2) sin `Listo`, el arranque siguiente vuelve a `previous` y anota la
versión como fallida. Un arranque cortado antes de cargar no cuenta. El 2 es criterio de la demo, no un valor de
producto del folio 036. Mientras una versión espera su `Listo`, lo que haya en `staging/` no se activa.

Al terminar: `scripts/guion.sh parar` y, si se quiere, `scripts/guion.sh limpiar` (borra `salida/`, `bin/`, `obj/`).

**Por qué hay una CA de demostración.** P2 pide «sólo HTTPS» y P11 excluye el túnel público. El receptor escucha en
HTTPS con un certificado firmado por una CA que genera `guion.sh tls` en la máquina de quien corre la demo. El APK de
**Debug** confía en esa CA porque va en los `debug-overrides` de la configuración de red de Android
(`src/UICascaron.Shell/Platforms/Android/Red/ConCaDeDemo/`). Un APK de Release ignora ese bloque, y sin
`claves/tls/` el APK sale con `Red/SinCa/` (sólo las autoridades del sistema).

`scripts/guion.sh humo` prueba las herramientas y el receptor sin dispositivo (47 comprobaciones, con claves propias
en `salida/humo/claves/`: no toca `claves/` ni `semilla/`), y
`src/UICascaron.Content/Testing/probar-en-navegador.sh` prueba el contenido en Chromium headless con el puente
simulado (181 llamadas a `comprobar(` en `Testing/recorrido.mjs`, contadas con
`grep -v '^function comprobar' src/UICascaron.Content/Testing/recorrido.mjs | grep -o 'comprobar(' | wc -l`; el total que imprime al final puede ser algo mayor por las que están en bucles).

## El contenedor nativo en iOS

El mismo contenedor nativo compila para el simulador de iOS (`net10.0-ios`) con el código de las mismas piezas que en Android.
En Android cambió una sola cosa: los eventos del puente salen por el mismo camino que en iOS (`Hosting/ScriptEnLaVista.cs`,
ver la tabla de abajo).

- **Verificado en el simulador (iOS 26, Face ID simulado):** arranque con TPR, contenido local, puente y eventos, login
  por formulario y por navegador (ASWebAuthenticationSession efímera, sin el diálogo «quiere utilizar … para iniciar
  sesión», contra el emisor de ensayo que la demo traía antes de la ADR-0002; es historia: hoy `Oidc` queda sin verificar), sellar en el Keychain, bloquear (botón y segundo
  plano pasado `BloqueoTrasSegundoPlano`), desbloquear (también al reabrir y sin red), cancelar el desbloqueo, cerrar
  sesión, el error del emisor en la vuelta del navegador, y Localidades y Encuesta con red y sin red.
- **NO VERIFICADO:** cerrar la hoja del navegador con la X (la VM no deja tocarla) y todo lo que corre en un teléfono
  (el cofre con Secure Enclave, Face ID y Touch ID reales, firma con perfil). El simulador no tiene Secure Enclave: cómo contesta el Keychain de un
  teléfono a la consulta sin interfaz del cofre sólo se sabe corriéndolo ahí.

**Cómo se compila.** Sólo en una Mac con Xcode y el workload `ios` (no hay compilación de iOS fuera de macOS). Las versiones (Xcode, runtime del simulador, SDK y workloads) son las de la receta `ci/receta/ios/versiones.env`, que usan igual el workflow de entrega, la VM y el escenario; `ci/receta/ios/verificar.sh` compara lo instalado contra ella. Los workloads se fijan por archivo de reversión (manifiestos de la banda 10.0.100) porque ningún workload set de la banda 10.0.400 trae iOS 26.0: los sets traen un `ios` más nuevo, que exige otro Xcode. Con eso se compila con el destino de siempre:

```bash
dotnet build src/UICascaron.Shell -c Debug -f net10.0-ios -p:RuntimeIdentifier=iossimulator-arm64
xcrun simctl install booted src/UICascaron.Shell/bin/Debug/net10.0-ios/iossimulator-arm64/UICascaron.Shell.app
xcrun simctl launch booted com.uicascaron.demo
xcrun simctl spawn booted log show --last 2m --info --style compact \
  --predicate 'subsystem == "com.uicascaron.demo"'         # la bitácora «FC» (en Android, adb logcat -s FC)
```

**Para probar el ingreso con cuenta hace falta un receptor.** La pantalla de ingreso sólo se habilita con el servidor
en línea, y eso lo decide el chequeo de salud del contenedor nativo contra `GET /salud` de `FcReceptorUrl` (por defecto, la de
`FcCanalUrl`). Con la URL por defecto (`https://canal.invalid`) el contenedor nativo queda «sin acceso al servidor» y el botón
de ingresar, deshabilitado. Hay que levantar el receptor didáctico (`scripts/guion.sh servir`, con un certificado
cuyo nombre incluya la dirección con la que lo alcanza la Mac) y compilar con
`-p:FcCanalUrl=https://<receptor>:8099 -p:FcIngreso=Api` (el receptor con `--ingreso-api`). La semilla
(`semilla/`) ya trae el contenido con el formulario de ingreso: con `FcIngreso=Api`, el
primer arranque sin canal muestra el formulario, con «Ingresar» deshabilitado hasta que el receptor conteste.

El `.csproj` arma la lista de destinos según la máquina (`FcDestinos`): Linux y Windows compilan sólo Android; macOS
compila iOS, y además Android si el SDK tiene el workload `android`. La restauración abarca todos los destinos de la
lista, así que listar uno sin su workload rompe la compilación de los otros. En el simulador la firma es ad hoc; un
teléfono necesita perfil de aprovisionamiento.

**Qué cambia en iOS** (cada punto está explicado en el código que nombra):

| Tema | Android | iOS |
| --- | --- | --- |
| Origen local del contenido | `https://0.0.0.1/` | `app://0.0.0.1/`: WKWebView no deja atrapar http ni https y MAUI usa un esquema propio. Otros orígenes no pasan por el servidor; los corta la CSP del contenido (`Hosting/ServidorDeContenido.cs`) |
| Motor web | Android System WebView ≥ 94, se lee al arrancar | el WebKit del sistema; el piso es iOS 16.4 (`ParametrosDeProducto.IosMinimo`, SIMD de WebAssembly) y lo asegura `MinimumOSVersion` (`Hosting/MotorWeb.cs`) |
| Cofre de la sesión | clave AES del AndroidKeyStore + BiometricPrompt | clave AES en el Keychain con `.userPresence` y `WhenPasscodeSetThisDeviceOnly`, abierta tras LocalAuthentication (`Platforms/iOS/Auth/CofreDeSesion.cs`). **Con Secure Enclave** (un teléfono) la clave AES se guarda envuelta por ECIES con una clave P-256 generada dentro del enclave (`.privateKeyUsage` + `.userPresence`), que nunca sale del hardware: **equivalente en diseño** al Keystore, **NO VERIFICADO**. **Sin enclave** (el simulador) la clave queda en claro dentro del ítem y el Keychain la entrega a la memoria del proceso: no es equivalente. Una sesión sellada sin enclave se sigue abriendo |
| Vuelta del navegador (modo Navegador) | actividad `CallbackDeAutenticacion` | ASWebAuthenticationSession, sin registrar el esquema |
| Bitácora y TPR | logcat; `Process.StartElapsedRealtime` | os_log y salida estándar; inicio del proceso por `sysctl` (`Bitacora.cs`) |
| Lectura de la marca `primer-render` | `EvaluateJavaScriptAsync` | se evalúa en el WKWebView: la API de MAUI usa `eval`, que la CSP bloquea (`Pages/ContenidoPage.xaml.cs`) |
| Huella de la semilla | hora de instalación del paquete | fecha de creación del directorio del `.app` |
| Red y CA de demostración | configuración de red; la CA va en el APK de Debug | App Transport Security sin excepciones; la CA se instala en el simulador: `xcrun simctl keychain booted add-root-cert claves/tls/ca_demo_tls.crt` |
| Eventos del puente al contenido | `ScriptEnLaVista` evalúa `puenteRecibirEvento(…)` en la página (evaluateJavascript) | lo mismo, pero en el WKWebView: `HybridWebView.InvokeJavaScriptAsync` y `EvaluateJavaScriptAsync` de MAUI pasan por `eval`, que la CSP bloquea, y su tarea no terminaba nunca: no llegaba ningún evento y la pantalla no se bloqueaba al volver de segundo plano (`Hosting/ScriptEnLaVista.cs`, `Bridge/EmisorDeEventos.cs`) |
| Llamadas al puente desde otra ruta (`/localidades`) | sin cambios | MAUI 10 exige que el Referer sea exactamente el origen local y WebKit manda la URL completa: contestaba 400. Un script de usuario fija el Referer sólo en ese pedido (`Platforms/iOS/Hosting/RefererDelPuente.cs`) |
| Manifiesto | `AndroidManifest.xml` | `Platforms/iOS/Info.plist`: sólo `NSFaceIDUsageDescription` (la compuerta lo compara con el catálogo) |

**Cómo se prueba el cofre en el simulador.** El simulador acepta Face ID simulado, sin pantalla:
`xcrun simctl spawn booted notifyutil -s com.apple.BiometricKit.enrollmentChanged 1` y
`notifyutil -p com.apple.BiometricKit.enrollmentChanged` para enrolar; `notifyutil -p com.apple.BiometricKit_Sim.pearl.match`
cada vez que el sistema pide la cara. Sin enrolar, el sistema pide el código del dispositivo.

### La base del contenedor nativo sin código dinámico

iOS no deja generar código en ejecución, y el contenedor nativo se compila entero de antemano, sin intérprete. EF Core arma
el modelo de la base y traduce cada consulta LINQ al vuelo, así que en iOS no puede: el Release abortaba al abrir
(«Model building is not supported when publishing with NativeAOT»). El Debug no lo muestra porque corre con
intérprete. La solución es que EF no tenga nada que armar: el modelo y las consultas salen compilados de antemano
en `src/UICascaron.Shell/Data/Compilado/`, que se versiona, y `DbSqlite` los usa en las dos plataformas
(`UseModel`; los interceptores de las consultas los toma el compilador, `InterceptorsNamespaces` en el `.csproj`).
Crear la base tampoco puede pasar por `EnsureCreated`, que arma el SQL con el modelo de diseño («Design-time
DbContext operations are not supported when publishing with NativeAOT», visto en el Release del simulador): el
script de creación sale de `dotnet ef dbcontext script` a `Data/Compilado/SqlDeCreacion.cs` y `DbSqlite` lo ejecuta
tal cual. El modelo compilado, además, se arma en el mismo hilo (interruptor `Microsoft.EntityFrameworkCore.Issue31751`
en `MauiProgram.cs`): por defecto EF lo arma en un hilo aparte, y en Mono eso dejaba la app trabada en la presentación.

**Cuándo se regenera:** cada vez que cambian `Data/ContextoDelCascaron.cs`, `Data/Tablas.cs` o `Data/DbSqlite.cs`,
aunque sea un comentario de `DbSqlite.cs` (las consultas precompiladas apuntan a línea y columna de cada llamada; si
no se regenera, el contenedor nativo no compila, y una consulta nueva sin regenerar falla en iOS al ejecutarse):

```bash
scripts/modelo-compilado.sh
```

El script corre `dotnet ef dbcontext optimize --precompile-queries --nativeaot` en el contenedor, con `dotnet-ef`
como herramienta local (`.config/dotnet-tools.json`, misma versión que EF Core en `Directory.Build.props`). La
herramienta no puede cargar un proyecto MAUI, así que trabaja sobre `tools/UICascaron.Shell.Diseno`, un
proyecto `net10.0` que enlaza los archivos de datos del contenedor nativo (los mismos archivos, no copias).

La precompilación de consultas de EF 10 es experimental (EF9100), y en 10.0.11 tiene límites que condicionan el
código (cada uno está explicado en `DbSqlite.cs` o en el script):

- sólo precompila una consulta si todo lo que nombra son variables locales: un parámetro del método o de una lambda
  (el contexto, un valor, el `CancellationToken`) la hace fallar. Por eso cada método de `DbSqlite` abre el contexto
  en una local y copia antes los valores (`var (enColeccion, corte) = (coleccion, ct)`);
- escribe los `[InterceptsLocation]` con ruta absoluta, arma mal el nombre de una variable en las consultas sin
  seguimiento y convierte las filas (clases selladas) a una interfaz sin pasar por `object`. El script corrige las
  tres cosas sobre la salida y silencia los avisos del código generado.

Medido en el simulador (Release, sin intérprete, 2026-11-02): TPR 3,2 s el primer arranque y 1,6–1,7 s en frío (con intérprete era 4,4 s y 2,1–2,3 s).

## Qué hay en cada carpeta

| Carpeta | Qué es |
| --- | --- |
| `src/UICascaron.Core/` | Núcleo sin MAUI. `Domain/` y `Application/` portados del caso base (ver `MAPA-CASO-BASE.md`); `Contracts/` con los tipos del contrato; `Update/` con las interfaces del actualizador |
| `src/UICascaron.Shell/` | El contenedor nativo: app MAUI para Android con sus pantallas XAML, el actualizador, el servidor de contenido y el puente |
| `src/UICascaron.Content/` | El contenido: Blazor WebAssembly **sin AOT** |
| `tools/UICascaron.Tools/` | Herramientas: claves de demostración, empaquetar, firmar el índice, publicar una definición, retirar, regenerar `contrato.json` |
| `tools/UICascaron.Receptor/` | «Receptor didáctico»: un doble de prueba que sirve el canal y recibe las respuestas |
| `tools/UICascaron.Shell.Diseno/` | Proyecto de diseño de la base del contenedor nativo: sólo para regenerar `Data/Compilado/` (no viaja en la app) |
| `definiciones/poc-formulario/` | El formulario genérico de la PoC como datos: `v1.json` (un tipo de pregunta de cada clase), `v2.json` (evolución compatible) y su `esquema.json`. `trasladadas.json` declara lo que se fue con su producto (encuesta-movilidad, en el corte) |
| `versionado/` | Fuentes únicas de versión: contenedor nativo, puente, contenido, y la fase (`diseño`) |
| `semilla/` | Contenido y definición que el contenedor nativo trae embebidos (los genera el guion) |
| `claves/` | Sólo la clave **pública** de demostración; la privada no se versiona |
| `tests/` | `Core.Tests` (dominio y contrato), `Update.Tests` (actualizador), `Gate.Tests` (compuerta) |
| `scripts/` | `contenedor.sh` e `imagen.sh` (el contenedor de compilación), `guion.sh` (el guion único), `ci-local.sh` (la compuerta en local) y `modelo-compilado.sh` (regenera el modelo compilado de la base) |
| `contenedor/` | La receta del contenedor de compilación (`Dockerfile`) |
| `etapas/` | Los parches de rojo provocado de P8: M-validador-largo-minimo (reemplaza a M-13 desde el corte), un aviso promovido a error y un error de compilación del contenedor nativo |

## Dónde está cada decisión en el código

Las decisiones del dictamen (P1–P13) se marcan en el código con un comentario `// P<n>` donde no son obvias. Los
puntos de entrada:

| Decisión | Dónde mirar |
| --- | --- |
| P1 — pantallas sin AOT; encuestas como datos | `src/UICascaron.Content/UICascaron.Content.csproj`; `Contracts/Encuestas/DefinicionEncuesta.cs`; `definiciones/` |
| P2 — índice firmado por canal y mayor; expires; retiradas; claves | `Contracts/Canal/`; `Update/` |
| P3 — puente `Call(sobre)`; contrato = tabla + catálogo + transporte; rango con techo | `Contracts/Puente/`; `Contracts/RangoDeVersion.cs`; `Contracts/contrato.json` |
| P7 — líneas de versión | `versionado/`; `Contracts/VersionSemantica.cs` |
| P12 — capacidades | `Contracts/Puente/CatalogoDeCapacidades.cs`; `Contracts/Contenido/ManifiestoContenido.cs` |
| P13 — respuesta con su definición; evolución compatible | `Domain/Entities/RespuestaDeEncuesta.cs`; `Contracts/Encuestas/`; `definiciones/encuesta-movilidad/` |
| Valores de producto (folio 036) | `Contracts/ParametrosDeProducto.cs` |
| P4, borrador §6–§7 — red combinada, política de acciones y sesión (folio 038) | `DISENO-RED-Y-AUTENTICACION.md`; `Core/Red/`, `Core/Auth/`; `Shell/Red/`, `Shell/Auth/`; `Content/Red/`, `Content/Auth/` |

## Estado de construcción

### Tramo A1 — núcleo (2026-10-25)

**Hecho.**

- Layout completo: los ocho proyectos (`Core`, `Shell`, `Content`, `Tools`, `Receptor` y las tres suites),
  `UICascaron.Demo.sln` (formato `.sln`) y `UICascaron.Demo.SinMaui.slnf` (todo menos `Shell`),
  `global.json` (SDK 10.0.400, `rollForward: latestPatch`; sin `workloadVersion`, ver abajo),
  `Directory.Build.props` (`LangVersion`, `Nullable`, avisos como error con `CI=true`, `MauiVersion` 10.0.20,
  versiones de paquetes como propiedades `$(VersionXxx)`), `versionado/`, `.gitignore`.
- `Core/Domain` y `Core/Application` portados del caso base, archivo por archivo, en `MAPA-CASO-BASE.md`. Cuatro
  archivos adaptados por P13.2 o por comentarios; el resto, tal cual.
- `Core/Contracts`: sobre JSON-RPC 2.0 + `v`, tabla de métodos (11 métodos, 2 eventos), catálogo (`device.info`,
  `network.status`, con versión por entrada), transporte, instantánea `contrato.json` (generada con
  `UICascaron.Tools contrato`), índice del canal (`expires`, `retiradas`, `keyId`, entradas `contenido` y
  `definicion` con `size` y `sha256`, retiros de definiciones con su aviso), firma ES256 y claves, manifiesto del
  contenido (`compatibleConPuente`, `capabilities {requires, optional}` con rango, motor mínimo), definición de
  encuesta y envío de respuesta, `VersionSemantica` (SemVer 2.0.0) y `RangoDeVersion` (forma canónica con techo).
- `Core/Update`: sólo interfaces y resultados (`IActualizador`, `IAlmacenDeContenido`, `IReloj`, `IClienteDeCanal`,
  `IVerificadorDeFirma`, `IEntornoDelCascaron`, `IPredicadoDeCompatibilidad`, `IAlmacenDeDefiniciones`).
- `definiciones/encuesta-movilidad/`: `v1.json` (la encuesta del caso base), `v2.json` (corrige una etiqueta y suma
  una pregunta opcional) y `esquema.json` (JSON Schema 2020-12).
- `tests/UICascaron.Core.Tests`: 65 casos, adaptados del caso base y nuevos.
- `Shell`, `Content`, `Tools`, `Receptor`, `Update.Tests` y `Gate.Tests`: esqueletos que compilan, para que el tramo
  A2 los complete.
- `scripts/contenedor.sh`.

**Verificado** (en contenedor `lab-e2e-maui-dev:net10`, SDK 10.0.400, el 2026-10-25):

```text
$ scripts/contenedor.sh env CI=true dotnet build UICascaron.Demo.SinMaui.slnf -c Release
Compilación correcta.
    0 Advertencia(s)
    0 Errores

$ scripts/contenedor.sh dotnet test tests/UICascaron.Core.Tests -c Release
Correctas! - Con error: 0, Superado: 65, Omitido: 0, Total: 65, Duración: 364 ms - UICascaron.Core.Tests.dll (net10.0)

Rojo provocado: v1.json con "maximo": 111 en la edad
Con error! - Con error: 2, Superado: 63, Omitido: 0, Total: 65   (V1CoincideConElDominio, ElValidadorEquivaleAlCasoBase)

$ scripts/contenedor.sh dotnet build src/UICascaron.Shell -c Debug -p:RuntimeIdentifier=android-arm64 -p:AndroidPackageFormat=apk
Se ha restaurado /work/src/UICascaron.Shell/UICascaron.Shell.csproj (en 3,02 s).
Compilación correcta.  0 Advertencia(s)  0 Errores   → com.uicascaron.demo-Signed.apk
```

`v1.json` y `v2.json` validan contra `esquema.json` (jsonschema de Python, Draft 2020-12, en contenedor
`python:3.12-slim`), y el esquema rechaza cuatro rojos provocados: piso sin techo, tipo desconocido, opción sin
opciones y versión 0.

**NO VERIFICADO en A1.** El APK no se instaló en ningún dispositivo. El contenido no se publicó ni se empaquetó.
`workloadVersion` 10.0.400.1 en `global.json` se aceptó en el contenedor, pero en el runner (SDK 10.0.403) rompió la compuerta con MSB4242 «Workload version 10.0.400.1 … was not found» (A5, run 40432670449): se quitó del `global.json`. El contenedor sigue instalando ese workload set; MAUI lo fija `MauiVersion`.

**Pendiente para los tramos siguientes.**

- A2: actualizador, servidor de contenido, puente, catálogo, SQLite + outbox y las pantallas XAML del contenedor nativo;
  páginas Razor, renderizador de encuestas y cliente del puente del contenido; las herramientas (claves, empaquetar,
  firmar, publicar, retirar) y el receptor; las suites `Update.Tests` y `Gate.Tests` con sus rojos provocados;
  `claves/publica-demo.pem`.
- A3: `scripts/guion.sh`, `scripts/ci-local.sh`, el workflow y la corrida en el teléfono.
- ~~P11 pide una receta de contenedor versionada en `Demo/`.~~ Resuelto en las correcciones: `contenedor/Dockerfile`.
- Desvío de nombre: el dictamen (P7) ubica la fase en `versionado/rutas.json`; el layout de la demo la nombra
  `versionado/fase.json`.

### Tramo A2 — actualizador, contenedor nativo, contenido, herramientas y compuerta (2026-10-26)

**Hecho.** El actualizador (`Core/Update/`) con su suite; el contenedor nativo MAUI (`Shell/`); el contenido Blazor sin AOT
(`Content/`); las herramientas, el receptor y `scripts/guion.sh`; la compuerta (`Gate.Tests`, `ci-local.sh` y el
workflow). Los detalles y sus rojos provocados están en el expediente (E02-Demo-Integracion).

### Tramo A3 — integración (2026-10-26)

**Hecho.**

- Solución completa (`UICascaron.Demo.sln`, Debug, `CI=true`): 0 avisos, 0 errores.
- `scripts/ci-local.sh` en verde: Core.Tests 65/65, Update.Tests 96/96, Gate.Tests 46/46, contenido empaquetado,
  APK arm64 con 0 avisos.
- `scripts/guion.sh humo`: 46 OK, 0 MAL. Contenido en Chromium headless con el puente simulado: 40 de 40.
- Recorrido completo en un emulador Android 13 x86_64 con WebView 155, que llega al receptor por la IP de Tailscale
  de la máquina del receptor y en HTTPS: semilla v1, encuesta sin red en el outbox, v2 al reabrir en frío, la
  respuesta v1 aceptada con `versionDefinicion: 1` al volver el receptor, índice con firma inválida rechazado y
  contenido sin «Listo» que vuelve a `previous`.

**Arreglos de integración.**

- El puente manda el sobre en ASCII, con los caracteres no ASCII escapados como `\uXXXX` en JSON. En Android,
  `hybridwebview.js` lleva el cuerpo en un encabezado HTTP, que no admite UTF-8, y en el moto g42 «¿Qué» llegaba
  como «�Qu�» (`Content/wwwroot/js/puente.js`).
- Variante defectuosa `-p:ContenidoSinListo=true` del contenido y `guion.sh publicar sin-listo`, para la demo del
  rollback por marca.
- HTTPS sin túnel: `guion.sh tls`, el receptor en HTTPS (Kestrel lee el PEM por configuración), la configuración de
  red de Android con la CA de demostración sólo en Debug, `guion.sh respuestas`, y la prueba de humo aislada del
  certificado.
- `guion.sh demo` rehecho como recorrido completo y sin túnel por defecto. El logcat de `arrancar` ahora filtra la
  etiqueta `FC`, que antes no capturaba.

**NO VERIFICADO.**

- La corrida en el moto g42 (el teléfono de medida de P1) y, por eso, el umbral de primer render (TPR ≤ 5 000 ms)
  en la condición declarada. Las cifras del emulador no sirven para el umbral. Un intento anterior en el g42 midió
  unos 8,2 s de TPR en arranques en frío con la semilla (ver «Correcciones»: la semilla salió del camino crítico).
- `guion.sh demo` corrido de punta a punta como un solo comando. Sus pasos se corrieron uno por uno.
- La corrida del workflow en el runner.
- Un sobre con caracteres no ASCII en el dispositivo después del arreglo del puente.

### Correcciones de la revisión adversarial (2026-10-26)

**Hecho.**

- Receta del contenedor versionada: `contenedor/Dockerfile` (base `mcr.microsoft.com/dotnet/sdk:10.0.400-noble`
  fijada por digest, workload set 10.0.400.1). `scripts/contenedor.sh` y `guion.sh` ya no dependen de una imagen
  local: `scripts/imagen.sh` la construye si falta.
- La semilla salió del camino crítico del arranque (P1): se lee y se verifica sólo en el primer arranque o cuando
  cambia la instalación del APK (`IFuenteDeSemilla`, `PunteroDeContenido.SemillaRevisada`).
- Rollback por marca con evidencia de carga (P2): ver «Cuándo una versión cuenta como fallida».
- Claves: `claves` no pisa una pública existente sin `--forzar`; `humo` usa sus propias claves; `Gate.Tests`
  verifica la semilla contra la pública versionada.
- Rojos provocados de P8 versionados en `etapas/` (M-13 hasta el corte, hoy M-validador-largo-minimo; aviso promovido a error; error de compilación del contenedor nativo).
- Plantilla de PR del repositorio (`.github/pull_request_template.md`) con los dos campos obligatorios de P6.6.
- `guion.sh tunel` habla HTTPS con el receptor cuando hay `claves/tls/`; el desvío de P11 con el g42 queda declarado.

**Verificado** (contenedor de la receta, 2026-10-26): `ci-local.sh` en verde (0/0, Core.Tests 65/65, Update.Tests
102/102, Gate.Tests 47/47, contenido empaquetado, APK arm64 0/0); `guion.sh humo` 47 OK sin tocar
`claves/publica-demo.pem`; los rojos de `etapas/` (M-13: 6 pruebas de `Core.Tests` en rojo y `ci-local.sh` con
rc 1; aviso: 1 error con `CI=true`, 1 aviso sin `CI`; contenedor nativo: CS0029). En el emulador `fc-android-emu-hpdev`: la
semilla ya no se carga después del primer arranque; dos arranques cortados antes de cargar no cuentan; dos cargas
sin «Listo» llevan a `previous`. Los detalles, en el expediente (E02-Demo-Integracion, `correcciones.md`).

**NO CUMPLE.** El TPR en el g42 después de la corrección: de 6,9 a 7,3 s en régimen y 9,2 s en el primer arranque,
con el APK Release (ver «Medición del TPR», abajo). Sacar la semilla del camino crítico ahorró cerca de 1 s, pero el
umbral de 5 s sigue roto. El PR en rojo con
M-13 en el runner (tramo A5).

### Incremento A4 — red y autenticación con el sistema operativo (folio 038)

Diseño completo en `DISENO-RED-Y-AUTENTICACION.md`:

- estado de red combinado, con chequeo de salud propio y reconexión automática;
- política de acciones evaluada por el contenedor nativo (`SoloLocal`, `Encolable`, `SoloEnLinea`);
- sesión con cuenta y desbloqueo por la seguridad del teléfono;
- outbox con dueño;
- el ingreso con cuenta por piezas ([ADR-0002](../Decisiones/ADR-0002-Autenticacion-Por-Piezas.md)): `Api` contra la API del
  producto, que en la demo es el receptor, y `Oidc` como teoría.

Contrato del puente **1.1.0**. Todo el cambio es MENOR:

- métodos nuevos: `actions.policy`, `actions.check`, `outbox.sendNow` y `auth.*`;
- eventos nuevos: `actions.changed` y `auth.changed`;
- campos opcionales `estado` y `motivo` en `network.status` y `network.changed`.

Catálogo: `network.status` 1.1.0 y `auth.session` 1.0.0, nueva. El manifiesto declara `USE_BIOMETRIC` y `<queries>`.

Desde el login tradicional el contrato es **1.2.0** (`auth.signInWithPassword`, `auth.lock`; `auth.session` 1.1.0).
Con la ADR-0002 el contrato es **2.0.0**: `auth.session` 2.0.0 (MAYOR), `SesionInformada.modo` admite `"api"` y, con
`Api`, el contenido tiene que declarar `auth.session >=2.0.0`. El modo de ingreso sale de `FcIngreso`: `Api` es el
formulario propio y `Oidc` es code + PKCE en la Custom Tab.

#### Cómo se levanta con cuenta (ingreso Api)

Desde esta carpeta, después de `guion.sh tls`. El receptor hace de API del producto: no es una referencia para
producción.

```bash
scripts/guion.sh cuenta-nueva encuestador "Encuestador"   # genera la clave y la muestra una sola vez
FC_CLAVE=1234 scripts/guion.sh cuenta-nueva prueba        # cuenta de prueba con clave elegida (sólo desarrollo)
FC_INGRESO=Api scripts/guion.sh servir                    # el receptor con --ingreso-api $FC_CUENTAS
FC_INGRESO=Api FC_RID=android-x64 FC_URL_CANAL=https://<receptor>:8099 scripts/guion.sh apk   # -p:FcIngreso=Api
```

La primera entrada sin clave provisoria (el PO, 20/12/2026): el receptor con `--formas-de-alta codigo` atiende
`GET /sesion/formas` y `POST /sesion/alta`. El panel son comandos del receptor (corren en otro proceso; el receptor en
marcha relee el archivo de cuentas):

```bash
R="dotnet run --project tools/UICascaron.Receptor --"
$R alta-nueva --cuentas salida/cuentas.json --usuario encuestadora [--nombre "Encuestadora"] [--vence-horas 72] [--esquema com.uicascaron.demo]
$R cuenta-reseteo --cuentas salida/cuentas.json --usuario encuestadora [--vence-horas 72]   # borra la clave, corta las sesiones, código nuevo
$R cuenta-equipos --cuentas salida/cuentas.json --usuario encuestadora                     # forma (clave o codigo), fecha y equipo
$R cuenta-revocar --cuentas salida/cuentas.json --usuario encuestadora --equipo <id>       # los tokens de ese equipo dejan de servir
adb shell am start -a android.intent.action.VIEW -d 'com.uicascaron.demo://alta?codigo=XXXX-XXXX-XXXX'   # el QR, sin cámara
```

`alta-nueva` y `cuenta-reseteo` imprimen el código y el enlace una sola vez; el archivo guarda sólo su hash. 72 h por
defecto: alcanza para entregarlo un viernes y canjearlo el lunes.


| Variable | Qué hace |
| --- | --- |
| `FC_INGRESO` | `Ninguno` (por defecto, sesión por dispositivo como en A3), `Api` u `Oidc` |
| `FC_DESBLOQUEO` | `Ninguno` (por defecto) o `Sistema` (`-p:FcDesbloqueo`). `Sistema` hace obligatorio el desbloqueo con la seguridad del teléfono, con cuenta o sin ella, y pide Android 11 o más con bloqueo de pantalla |
| `FC_CUENTAS` | Archivo de cuentas del receptor. Por defecto `salida/cuentas.json`; guarda sólo hashes y no se versiona |
| `FC_CLAVE` | Con `cuenta-nueva`, usa esa clave en vez de generar una (`--clave` del receptor) y no la muestra. Es para cuentas de prueba en desarrollo, por ejemplo `1234`; una clave corta no sirve fuera de ahí |
| `FC_API_URL` | Con `Api`, la raíz de la API si no es el receptor (`-p:FcApiUrl`) |
| `FC_OIDC_AUTORIDAD` | Con `Oidc`, la autoridad del emisor (`-p:FcOidcAutoridad`). Queda sin verificar: la demo no trae emisor |

`FC_OIDC_EMISOR` ya no existe: el guion corta y dice el reemplazo. Sin `FC_INGRESO` el APK queda sin cuenta y el
receptor no pide token. `guion.sh cuenta-nueva` con un usuario que ya existe le da una clave nueva (la elegida, con
`FC_CLAVE`) y conserva su id.

El receptor didáctico guarda las claves con PBKDF2-HMAC-SHA256 (600 000 iteraciones, sal de 16 bytes). Emite tokens
opacos: el de acceso dura 5 min y la renovación 8 h, con rotación. Si vuelve una renovación ya rotada, revoca toda la
sesión. Cinco claves mal dan 429 durante 30 s. Detalle en `DISENO-RED-Y-AUTENTICACION.md` §9.

#### Preparar el dispositivo

- **Bloqueo de pantalla.** Con `FC_DESBLOQUEO=Sistema`, sin bloqueo y sin ingreso con cuenta, la app no abre: muestra una
  pantalla terminal con el motivo (D-03 = T1). Con ingreso, se ingresa con la cuenta en cada apertura (ADR-0002, enmienda 1). En un emulador: `adb shell locksettings set-pin 1111`. Después se enrola una huella en Ajustes,
  apoyando el dedo simulado con `adb emu finger touch 1` cuando lo pide.
- **Con `Oidc`**, el navegador del sistema no lee la configuración de red del APK: la CA del emisor tiene que ser de
  confianza para el teléfono.
- **Teléfono conectado por USB y receptor en la propia máquina.** El teléfono no ve el `localhost` de la máquina:
  `adb reverse` reenvía su puerto al de la máquina por el cable, y el APK se compila con la URL del canal en
  `https://localhost:<puerto>` (el certificado de `guion.sh tls` ya incluye `localhost`). Con el puerto por defecto:

  ```bash
  adb reverse tcp:8099 tcp:8099                  # el mismo puerto que FC_PUERTO (8099 si no lo cambiaste)
  FC_INGRESO=Api FC_URL_CANAL=https://localhost:8099 bash scripts/guion.sh apk
  ```

  El reenvío se borra al desconectar el cable o reiniciar adb (`adb kill-server`): hay que volver a correr
  `adb reverse`. `adb reverse --list` muestra los vigentes.

#### Ingreso Api

La app arranca con «Cargando…» y muestra su propio formulario: el usuario y la clave que dio `cuenta-nueva`,
«Ingresar». Con una clave mal la app lo dice; con cinco seguidas el receptor responde 429 y hay que esperar 30 s. Después:

1. Con `FC_DESBLOQUEO=Sistema`, el primer ingreso abre el diálogo del sistema para configurar el cofre; no hay
   pregunta. Si lo cancelás, la sesión queda sólo en memoria hasta el próximo arranque.
2. «Bloquear», junto a «Cerrar sesión», bloquea la app ya, igual que al volver de segundo plano. Con `Ninguno` no hay
   desbloqueo: `auth.lock` responde -32002.
3. «Desbloquear» abre el diálogo del sistema.

Con `-p:FcPantallasDeSesion=Cascaron` el formulario es la pantalla XAML del cascarón. `guion.sh apk` no pasa
`FcPantallasDeSesion`; para eso, el `dotnet build` completo con `-p:FcIngreso=Api -p:FcPantallasDeSesion=Cascaron`.

#### Cómo se prueba el desbloqueo

Con `FC_DESBLOQUEO=Sistema`, sin cuenta o con `FC_INGRESO=Api`. Antes de instalar, el PIN:
`adb shell locksettings set-pin 1111`.

```bash
FC_DESBLOQUEO=Sistema FC_RID=android-x64 FC_URL_CANAL=https://<receptor>:8099 scripts/guion.sh apk
FC_DESBLOQUEO=Sistema FC_INGRESO=Api FC_RID=android-x64 FC_URL_CANAL=https://<receptor>:8099 scripts/guion.sh apk
```

1. **Primer arranque.**
   - Sin cuenta: la app arranca bloqueada y el cascarón tapa el contenido. «Desbloquear» abre el diálogo del sistema
     y ese primer desbloqueo configura el cofre.
   - Con `Api`: el formulario; al ingresar, el diálogo del sistema configura el cofre.
   - En los dos casos la sesión informa `activado` desde el arranque.
2. **Arranque en frío.** `adb shell am force-stop com.uicascaron.demo` y abrir: queda «Bloqueada», también sin cuenta.
   Lo mismo después de 5 min en segundo plano.
   - Con PIN: «Use PIN» y `adb shell input text 1111` + Enter.
   - Con huella (enrolada en Ajustes): `adb emu finger touch 1`. Ese comando va a la consola del emulador; si el
     servidor adb es remoto, se corre en la máquina del emulador.
   - Con `Api`, esperar más de 5 min antes de cerrar la app: la API ya rotó la renovación y, al desbloquear, la sesión
     sigue activa. El cofre vuelve a cifrar cada rotación sin diálogo.
   - Mientras está bloqueada, el contenido recibe -32005 en todo lo que no sea `auth.*`, `bridge.handshake`,
     `bridge.ready`, `device.info` o `network.status`. Sin cuenta, lo pendiente sigue saliendo.
3. «Cerrar sesión» (con `Api`) pide confirmación y avisa que lo pendiente se conserva. Después, la app vuelve a pedir
   cuenta.
4. **Clave invalidada.** Quitar el bloqueo (`adb shell locksettings clear --old 1111`) y abrir: sin cuenta, la app no abre
   y dice por qué; con `Api`, se ingresa con la cuenta (ADR-0002, enmienda 1). Poner el PIN otra vez (`adb shell locksettings set-pin 1111`) y abrir:
   - sin cuenta, el diálogo del sistema vuelve a configurar el cofre y lo pendiente no se toca;
   - con `Api`, el cofre se borra y hay que ingresar con cuenta. Lo pendiente no se pierde.
5. La renovación del receptor vence a las 8 h: la app abre «Vencida», con la banda de reingreso. Se sigue trabajando
   local.

#### Cómo se prueba la red

| Acción | Qué se ve |
| --- | --- |
| `adb shell cmd connectivity airplane-mode enable` | Banda «Sin conexión». Una encuesta registrada queda pendiente («Por enviar: 1»). «Enviar ahora» se deshabilita con su motivo |
| `scripts/guion.sh parar` (o `docker stop fc-demo-receptor`; con `FC_PREFIJO`, `<prefijo>-receptor`) y `airplane-mode disable` | «Sin acceso al servidor. Hay red pero el servidor no responde. Reintentando…» |
| `FC_INGRESO=Api scripts/guion.sh servir`, sin tocar la app | Vuelve sola a «En línea» y el outbox se vacía. `scripts/guion.sh respuestas` muestra cada respuesta con su `dueno` |

#### Estado

**Verificado** (2026-10-26, ensayo E03 en `Lab-Documentos.Documentacion/.../OUTPUTs/Ensayos/E03-Red-Y-Autenticacion/`):

- `ci-local.sh` en verde con `rc=0`: Core 202, Update 102, Gate 52 y el APK;
- el contenido headless, 76/76;
- el recorrido completo en el emulador `fc-android-emu-hpdev`: primer ingreso, huella, PIN, sin conexión, sin
  servidor, reconexión automática con el dueño registrado, cierre de sesión que conserva pendientes, y clave
  invalidada al quitar el bloqueo.

**Hallazgos abiertos para la mesa** (detalle en el INFORME de E03):

- con `BIOMETRIC_STRONG | DEVICE_CREDENTIAL`, una huella nueva no invalida la clave (A10, decisión de diseño);
- cerrar sesión sin red deja viva la sesión SSO del emisor, y el reingreso no pide clave;
- un ANR al volver del navegador, visto una vez;
- el ingreso queda colgado en «Ingresando» si la red se cae mientras se descubre el emisor (`WebException` fuera del
  `catch` de `SesionDelUsuario.IngresarAsync`).

**NO VERIFICADO:** `EnLineaMedida` en un dispositivo (el emulador no tiene datos móviles), la regresión R0 sin cuenta
en el emulador, y todo en un teléfono físico.

### Medición del TPR (folio 042, 2026-10-27)

**Hecho.** En el cierre del expediente 0001 la marca `primer-render` no llegó en 5 arranques en frío del emulador. La
causa no estaba en el contenido: **la pantalla estaba apagada**. `am start -W` devolvía `LaunchState: UNKNOWN` y
«Activity pause timeout», la actividad no pasaba al frente y el WebView no pedía ni el `index.html`. Se reprodujo a
propósito: con `input keyevent KEYCODE_SLEEP` antes de arrancar, el registro es idéntico al del cierre; al encender la
pantalla, el WebView carga y la marca aparece.

Qué cambió:

- `scripts/guion.sh tpr` despierta la pantalla antes de cada arranque, no mide si el dispositivo está bloqueado, deja
  `LaunchState` de cada corrida en `salida/evidencia/tpr-am-start.txt` y calcula el TPR con
  `UICascaron.Tools tpr`.
- `UICascaron.Tools tpr --logcat <archivo>` calcula el TPR por proceso: de la hora de la primera línea `FC` menos
  su `t=`, que es el inicio del proceso, a la línea de consola `FC-MARCA primer-render`. Una corrida sin marca dice si
  el WebView llegó a pedir el contenido.
- El contenedor nativo deja escrito a los 10 s si el WebView no pidió el contenido (`ContenidoPage`).
- `Gate.Tests/Medicion/LectorDeTprTests.cs` fija el cálculo, el diagnóstico de la corrida sin marca y que los textos
  buscados sigan siendo los que escriben `puente.js` y el contenedor nativo.

**Verificado** (2026-10-27): `ci-local.sh` en verde con `rc=0`: Core 211, Update 102, Gate 56 y el APK. En el emulador
`fc-android-emu-hpdev`, con el APK Release x64 sin depuración: 5 de 5 arranques `COLD` con marca y TPR de 9 641 a
12 451 ms. Las cifras del emulador no juzgan el umbral de P1.


**Marca leída por el contenedor nativo** (folio 049). En un teléfono, con el APK Release, el WebView no pasa la consola al
logcat y la línea de `puente.js` no aparece (folio 047; con el APK Debug sí aparece). Por eso, al llegar «Listo»,
`ContenidoPage` le pide al WebView la hora de la marca (`performance.timeOrigin` + `startTime`) y escribe
`FC-MARCA primer-render … tpr=Nms (leída por el cascarón)` con la etiqueta `FC`, contado desde el inicio del proceso.
`LectorDeTpr` usa ese `tpr=` cuando está y, si no, la línea de consola. Con el APK Debug las dos lecturas difieren en
unos 10 ms.

**NO CUMPLE.** El TPR en el moto g42 (2026-10-29, folio 049), APK Release: 5 de 5 arranques `COLD` con marca; 9 152,
7 309, 6 940, 6 928 y 6 874 ms. El máximo (9 152 ms, el primer arranque después de instalar) supera el umbral de
5 000 ms: se abre la condición de revisión (2) de P1. Con el APK Debug que arma la CI, el TPR fue de 8,1 a 14,1 s.

El PO aprobó el dictamen 050: C-min no se adopta y se ensaya el arranque superpuesto. E04 (V1 dejó el régimen en ~4,8–5,2 s, pero el primer arranque siguió en 9,6 s) y V1S (V1 más la semilla firmada servida desde el APK: primer arranque recién instalado de 7,9 a 8,8 s) se midieron en ramas descartables que no se fusionaron (folios 052 y 053); `main` no contiene ninguno. Quedan abiertas para el PO: si la corrida recién instalada cuenta para el umbral, si V1 pasa a `main` y si se revisa el umbral o se mide C-min.

### Incremento — foto con la cámara (`camera.capture`)

El formulario suma «Agregar foto»: hasta 3 fotos por respuesta, cada una con su miniatura y «Quitar». La foto la saca
el cascarón con la cámara del sistema; al contenido sólo le llega la miniatura (data URL de 32 KB como mucho), nunca
la foto completa. Salir sin registrar descarta las fotos. Si se niega el permiso, aparece una banda con el mensaje y la
respuesta se registra igual, sin foto. La CSP del contenido suma `img-src 'self' data:` para mostrar la miniatura.

Puente 2.2.0, `camera.capture` 1.0.0, paquetes 0.4.0, contenedor 2.2.0. El contrato está en
[FC-TEM-02 §2.9](../02-Cascaron-Puente-Y-Capacidades.md#29-fotos) y el envío, en
[FC-TEM-07 §2.7](../07-Red-Y-Autenticacion.md#27-fotos-en-el-envío).

#### Cómo se prueba la foto

| Acción | Qué se ve |
| --- | --- |
| Instalar y abrir | Android no pide la cámara al instalar ni al arrancar |
| «Agregar foto» la primera vez | El diálogo de Android, directo. En Android 12 o menos, también el de almacenamiento |
| «Agregar foto» después de negar una vez | «Permiso para la cámara» del cascarón con «Continuar / Ahora no»; con «Continuar», otra vez el diálogo de Android |
| «Ahora no», o «No permitir» | Banda «Sin permiso para usar la cámara… Podés volver a intentarlo.» La respuesta se registra igual |
| Negar dos veces («no volver a preguntar») | La banda manda a Ajustes > Apps > esta app > Permisos > Cámara |
| Abrir la cámara y volver sin sacar | Nada: sin foto y sin error |
| Sacar la foto | Aparece la miniatura con «Quitar». Con 3, el botón deja lugar a «Llegaste a 3 fotos, el máximo por formulario.» |
| Registrar en modo avión | «Por enviar: 1». La foto queda en `fotos/envios/{clave}` hasta que vuelve la red |
| Volver la red | Sale la respuesta y después cada foto; la fila pasa a «Enviado» sólo con todas |
| Reintento parcial: `scripts/guion.sh parar` después de la primera foto, y `servir` | El reintento sube sólo las fotos que faltan; ninguna llega dos veces |
| `scripts/guion.sh respuestas` | Cada respuesta y, debajo, sus fotos en `salida/receptor/fotos/{clave}/{id}.jpg` |

El receptor guarda cada foto en `{datos}/fotos/{clave}/{id}.jpg` y rechaza la que trae ubicación (422), la que pasa de
10 MB (413) y la que llega antes que su respuesta (404). Con `--ingreso-api` exige token. La tabla completa está en
[DISENO §3.5](DISENO-RED-Y-AUTENTICACION.md#35-outbox-con-dueño-p4-p5).

**En el navegador, con el puente simulado.** Por defecto el catálogo simulado no trae la cámara y el formulario
muestra el texto de «versión próxima», como un cascarón 2.1.0. Con `?camara=1` la suma y saca una foto simulada. `?camaraFalla=` elige la respuesta:

| Valor | Respuesta |
| --- | --- |
| `cancelar` | `{foto: null}`, sin error |
| `negar` | -32003, con «Podés volver a intentarlo» |
| `negarSiempre` | -32003, con el camino a Ajustes |
| `sincamara` | -32002 |
| `bloqueada` | -32005 |
