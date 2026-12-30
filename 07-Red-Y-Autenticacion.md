---
doc_id: FC-TEM-07
doc_type: tema
title: Red y autenticación con el sistema operativo — estado de red, política de acciones y sesión
status: borrador
origin: ia-generated
confidence: media
owner: UICascaron
last_review: 2026-12-15
audience: [humano, agente]
traces: [FC-MARCO-REFERENCIA, FC-TEM-02, FC-TEM-04, FC-TEM-06, FC-TEM-08, FC-ANEXO-99]
---

# Red y autenticación con el sistema operativo — estado de red, política de acciones y sesión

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

Viene de: [`FC-TEM-06`](06-Procedimientos-PR-Integracion-Versionado.md) ·
Sigue en: [`FC-TEM-08`](08-Cohesion-Global.md)

## 1. Resumen ejecutivo

Una app de campo trabaja con red intermitente. El cascarón combina lo que dice el sistema operativo con un chequeo de
salud propio y llega a cuatro estados (`EnLinea`, `EnLineaMedida`, `RedSinServidor`, `SinRed`), que muestra en una banda
permanente mientras dure el problema y que usa para reconectar solo. Cada acción del usuario está declarada como
`SoloLocal`, `Encolable` o `SoloEnLinea`; el cascarón decide si se permite, si queda pendiente o si se bloquea, y el
botón dice por qué. La autenticación se arma con piezas que se eligen al compilar
([ADR-0002](Decisiones/ADR-0002-Autenticacion-Por-Piezas.md)). Por defecto no hay cuenta: la sesión es del dispositivo.
Con `-p:FcIngreso=Api` la identidad entra una vez por un formulario propio: el contenido manda usuario y clave con
`auth.signInWithPassword`, el cascarón habla con la API del producto y el contenido nunca ve tokens. `Oidc` (code +
PKCE en el navegador del sistema, RFC 8252) queda como teoría: compila, pero la demo no trae emisor. No hay canje de
clave contra un emisor OIDC (RFC 9700 §2.4). Con `-p:FcDesbloqueo=Sistema`, el desbloqueo con la seguridad del teléfono (huella, rostro, PIN o
patrón) es obligatorio, con cuenta o sin ella, y la renovación queda cifrada con una clave sellada en el Keystore. Cerrar o vencer la sesión nunca borra lo pendiente. La primera versión entró en
la demo por pedido del PO (folio 038) y se ensayó en el emulador (E03).

## 2. Definición

### 2.1 Qué es

**Estado de red combinado.** La conclusión del cascarón sobre si puede hablar con su servidor, a partir de
`Connectivity` del sistema y de `GET /salud` con timeout de 3 s y caché de 10 s
([DISENO §2](Demo/DISENO-RED-Y-AUTENTICACION.md#2-red-combinada)).

**Cómo se aplica.** Tu página no consulta la red: escucha `network.changed` y muestra lo que llega.

**Un caso.** E03 paso `e`: con red y el receptor caído, banda «Sin acceso al servidor. Hay red pero el servidor no
responde. Reintentando…»; la salud se reintenta a +0,1 s, +15 s, +35 s.

**Política de acciones.** Una constante del cascarón que declara la clase de cada acción y los métodos del puente que
la ejecutan; un evaluador puro decide con el estado de red y de sesión del momento.

**Cómo se aplica.** Usás `BotonDeAccion` en lugar de `<button>`: se deshabilita y muestra el motivo debajo.

**Un caso.** En modo avión, «Enviar ahora» (`SoloEnLinea`) queda deshabilitado con «Sin conexión», y «Registrar» la
encuesta (`Encolable`) se ejecuta y queda pendiente (E03 paso `d`).

**Desbloqueo local** (*local authentication* / *app lock* en la industria). La entrada a la app con la seguridad del
teléfono, separada de la sesión con el servidor. Es la pieza A: `-p:FcDesbloqueo=Ninguno` (por defecto) no la trae;
`Sistema` la hace obligatoria, con cuenta o sin ella. El cofre tiene dos claves: una clave de datos de 32 bytes, sellada
por una clave del `AndroidKeyStore` (o del Keychain) atada a la autenticación, y la renovación cifrada con AES-256-GCM
con esa clave de datos (DISENO §3.4).

**Cómo se aplica.** Con `Sistema` no hay pregunta. Sin cuenta, la app arranca bloqueada y el primer desbloqueo configura
el cofre. Con cuenta, el cofre se configura al primer ingreso con un diálogo del sistema, sin preguntarle al contenido;
si lo cancelás, la sesión queda sólo en memoria hasta el próximo arranque. La sesión informa `activado` desde el
arranque, nunca `disponible`. Si el teléfono no tiene Android 11 o más y bloqueo de pantalla, sin ingreso con cuenta la
app no abre y muestra una pantalla terminal con el motivo; con ingreso (`Api` u `Oidc`), se ingresa con la cuenta en cada
apertura y no se guarda la renovación (ADR-0002, enmienda 1). Cuándo conviene encenderlo: ADR-0002 §4 y el README de la
plantilla, «Conservar la sesión cuando el sistema cierra la app». Con `Ninguno`, `desbloqueoLocal` es `noDisponible` sin motivo, y
`auth.enableUnlock` y `auth.lock` responden -32002.

**Un caso.** E03 paso `b`: `am force-stop`, abrir, `Bloqueada`; huella simulada; entra como `encuestador` sin cuenta ni
navegador.

**Bloquear.** El botón «Bloquear» (`auth.lock`) lleva la sesión de `Activa` a `Bloqueada`, igual que el bloqueo de
segundo plano. Mientras está bloqueada, el cascarón tapa el contenido con su propia pantalla y el despachador responde
-32005 a todo lo que no sea `auth.*`, `bridge.handshake`, `bridge.ready`, `device.info` o `network.status`. Bloquear
suelta de memoria el access token y la renovación, y pone en cero la clave de datos. No protege contra quien ya controle
el proceso. Lo pendiente sin cuenta sigue saliendo; con cuenta, sale sólo con la sesión activa. La app se bloquea en
frío y al volver de segundo plano después de 5 min, también sin cuenta (`ParametrosDeSesion.BloqueoTrasSegundoPlano`,
`Oidc.cs` L228). Con `Sistema`, la pantalla de desbloqueo del cascarón tapa el contenido siempre; con
`-p:FcPantallasDeSesion=Cascaron`, también la de ingreso es XAML del cascarón (DISENO §3.7).

**Clave invalidada y copia.** Sin cuenta, el cofre se vuelve a configurar con un diálogo y lo pendiente no se toca. Con
cuenta, se borra el cofre y se pide la cuenta otra vez (§4.3). El formato viejo (`sesion.refreshSellado`) se borra al
arrancar y también pide la cuenta. Con `Sistema`, el manifiesto lleva `allowBackup="false"` y reglas de extracción que
dejan la base y la carpeta de fotos fuera de la copia en la nube y de la transferencia entre teléfonos (DISENO §7).

### 2.2 Qué problema resuelve

El PO lo pidió así: «manejo de autentificación usando los mecanismos configurados en el sistema operativo, manejo de red
(detección de corte de internet, notificación al usuario que no hay red, y reconexión automatica) con bloqueo de
acciones que requieren internet» ([folio 038](https://github.com/hdcm-dev/Lab-Documentos.Documentacion/blob/7803109ae7fe9bc309de652139d5528252aff931/PROMPTs/Concepts/01-Framework-Concept/OUTPUTs/Expedientes/0001-Framework-Concept-Maui-Autoactualizable/actuaciones/038-providencia-autenticacion-del-so-y-manejo-de-red-en-la-demo.md),
testimonio literal).

### 2.3 Qué NO es

| Se confunde con | Por qué no |
| --- | --- |
| La biometría como login | La biometría es la llave de la renovación guardada; la identidad la da la API del producto o el emisor (DISENO §3.1) |
| Un login en el WebView sin control | Con `FcIngreso=Api` la clave se escribe en el contenido (WebView), viaja una sola vez por el puente, se borra del componente y no se registra; el contenido llega por OTA firmado. Es un apartamiento declarado de RFC 8252 §5 que pidió el PO; el modo Navegador sí lo cumple |
| Un canje de clave contra un emisor OIDC (ROPC) | No: el RFC 9700 §2.4 lo prohíbe. El formulario habla con la API del producto (§2.4.1) |
| Un toast de «sin red» | Es una banda permanente mientras dure, que desaparece sola (DISENO §2.6) |
| Un período de gracia local | No existe: sin red se opera sin límite; al vencer la sesión se reingresa con red antes de sincronizar (P4). El trabajo local no depende de que el refresh siga vigente: al reconectar, si el emisor lo rechaza, la sesión pasa a `Vencida`/`Revocada` y se reingresa sin perder el outbox. Con alcances `openid profile` el refresh vence según la sesión SSO; en producción se evalúa `offline_access` (*offline tokens*) |
| El contenido decide qué se bloquea | Decide el cascarón; el despachador del puente rechaza con `AccionBloqueada` (-32005) aunque el contenido se equivoque |

### 2.4 Las piezas de la autenticación

La [ADR-0002](Decisiones/ADR-0002-Autenticacion-Por-Piezas.md) separa la autenticación en piezas independientes:

| Pieza | Valores | Estado |
| --- | --- | --- |
| A. Desbloqueo con la seguridad del sistema | `Ninguno` (por defecto) · `Sistema` | Se implementa |
| B. Ingreso con cuenta | `Ninguno` (por defecto) · `Api` · `Oidc` | `Ninguno` y `Api` se implementan; `Oidc` compila y queda sin verificar |
| C. Manejador de cuentas del sistema | — | Idea (§2.4.4) |
| D. Doble autenticación | — | Propuesta teórica (§2.4.5) |

**No hay canje de clave contra un emisor OIDC.** RFC 9700 (*Best Current Practice for OAuth 2.0 Security*), §2.4:

> «The resource owner password credentials grant [RFC6749] MUST NOT be used.»

El formulario propio no le habla a un emisor OIDC: le habla a la API del producto, que es la dueña de sus cuentas.

### 2.4.1 El ingreso `Api`

Un formulario propio con usuario y clave contra la API del producto. La API devuelve su propio token, con vencimiento y
renovación, y un identificador estable del usuario. El contrato del lado del teléfono:

| Pedido | Cuerpo | Respuestas |
| --- | --- | --- |
| `POST {api}/sesion/ingreso` | `{"usuario","clave"}` | 200 con la sesión · 401 `{"error":"credenciales"}` · 429 `{"error":"demasiados-intentos"}` con `Retry-After` |
| `POST {api}/sesion/renovacion` | `{"renovacion"}` | 200 con la sesión, y la renovación rota · 401 `{"error":"renovacion"}` |
| `POST {api}/sesion/cierre` | `{"renovacion"}` | 204, de mejor esfuerzo |

La sesión es `{"accessToken","expiraEn","renovacion","renovacionExpiraEn","usuario":{"id","nombre"}}`.

*Fuente: [`Demo/src/UICascaron.Core/Auth/IngresoApi.cs`](Demo/src/UICascaron.Core/Auth/IngresoApi.cs) L14–L18.*

**Reglas del token.**

- Los pedidos de datos llevan `Authorization: Bearer {accessToken}`.
- El token y la renovación viven en memoria y **no cruzan el puente**. La clave cruza una sola vez, en
  `auth.signInWithPassword`, y no se guarda.
- Cada renovación devuelve una renovación nueva. El cascarón guarda la última y descarta la anterior.
- El dueño de lo pendiente es `api:{id}`, con el `id` que devuelve la API. Cerrar o vencer la sesión no lo borra.
- Sin la pieza A, después de un arranque en frío hace falta red para volver a entrar.

**Errores.**

| Respuesta | Qué hace el cascarón |
| --- | --- |
| 401 en el ingreso | Usuario o clave incorrectos. La sesión sigue sin cuenta |
| 429 en el ingreso | Demasiados intentos (RFC 6585 §4). Dice cuánto esperar si vino `Retry-After` |
| 401 en la renovación | La sesión pasa a Revocada y hay que volver a ingresar. Lo pendiente queda |
| Sin red o sin servidor | Ingresar es `SoloEnLinea`: el botón dice por qué |
| `auth.signInWithPassword` sin `Api` | El puente responde -32002 |

**Lo que el framework no asegura.** La API del producto emite el token, lo vence, lo revoca y limita los intentos de
clave. Las razones del RFC 9700 §2.4 también valen para este formulario: la clave pasa por el cliente y no admite doble
factor. Para producción conviene el borrador *OAuth 2.0 for First-Party Applications* o `Oidc` con doble factor.
Referencia para el servidor: OWASP ASVS 5.0.0, el capítulo de gestión de sesión.

### 2.4.1.1 La primera entrada, el reseteo y la revocación

El PO, 20/12/2026: «No hay clave provisoria». El administrador habilita una o las dos formas de entrar la primera vez,
y el servidor las decide y las hace cumplir (`GET /sesion/formas` → `{codigo, cuentaDelTelefono}`, público; el
receptor de la demo, con `--formas-de-alta codigo`).

- **A. Código de alta de un solo uso.** 12 caracteres en base 32 de Crockford (sin I, L, O ni U), de a 4:
  `XXXX-XXXX-XXXX`, de un generador criptográfico (60 bits). Al leerlo se ignoran mayúsculas, guiones y espacios; O es
  0, e I y L son 1. El servidor guarda sólo su hash, el vencimiento (configurable; 72 h por defecto en la demo) y si se
  usó; un código nuevo anula el anterior. `POST /sesion/alta {codigo, clave, equipo}` fija la clave que elige la
  persona (el administrador nunca la conoce) y devuelve lo mismo que `/sesion/ingreso`. Vencido, usado, reemplazado o
  inexistente: el mismo `400 {"error":"codigo"}`. El freno
  es el de la clave (5 fallas seguidas, 30 s, 429 con Retry-After), contado por equipo y por código.
- **El largo mínimo de la clave** lo decide el receptor con `--clave-minima` (15 por defecto,
  `CodigoDeAlta.ClaveMinimaPorDefecto`, de 8 a 64). Es NIST SP 800-63B-4 §3.1.1.2: una clave que es el único factor
  tiene al menos 15 caracteres, y 8 si sólo se usa junto con otro factor. El teléfono no lo sabe de antemano: el canje
  con una clave corta vuelve con `400 {"error":"clave-corta","minimo":N}` y la persona lee «La clave tiene que tener al
  menos N caracteres.».
- **El QR** lleva el enlace `<esquema>://alta?codigo=XXXX-XXXX-XXXX`; lo arma el panel del producto, no el framework.
  El esquema sale de `-p:FcEsquemaDeAlta` (por defecto, el `ApplicationId`: el mismo esquema privado del retorno de
  OIDC, con otro host). El receptor de la demo lo imprime con `--esquema`. Siempre se puede escribir el código a mano. Riesgo: con un esquema propio, otra app puede
  registrar el mismo esquema y recibir el enlace (RFC 8252 §8.8); lo acota que el código sirve una vez y vence. En
  producción conviene un App Link verificado (https con `assetlinks.json`).
- **En el teléfono.** El enlace lo recibe una actividad de paso (`AperturaDelEnlaceDeAlta`, con un filtro `VIEW` +
  `BROWSABLE`, el esquema y el host `alta`), que trae al frente la app ya abierta y deja el código cargado en la
  pantalla de ingreso. Un enlace con otro host o sin `codigo` se ignora, y lo dice la bitácora. La pantalla de ingreso
  muestra «Tengo un código de alta» sólo si `/sesion/formas` anuncia `codigo` (sin red, lo muestra), y pide el código,
  que se normaliza al pegarlo, y la clave nueva dos veces. Si el contenido tiene su propio formulario, usa
  `auth.signInWithCode {codigo, clave}` (puente 2.8.0), con la misma regla que `auth.signInWithPassword`: la clave
  cruza el puente una sola vez y el contenido nunca ve tokens.
  Cuando la puerta es del contenido (HTML), el código del enlace llega por el puente: el cascarón emite
  `auth.signupLink` (sin el código) al recibir el enlace, y el contenido lo pide con `auth.takeSignupCode` (puente
  2.8.0), que lo entrega una sola vez. El contenido lo pide también al montar la puerta, porque el enlace pudo llegar
  antes de que el contenido existiera (arranque en frío). La puerta abre el alta con el código cargado y el foco en
  «Clave nueva», sólo si no hay cuenta o el ingreso está en curso.
- **B. La cuenta del teléfono (pieza C de la ADR-0002): pendiente.** `/sesion/formas` la anuncia siempre como no
  disponible. Falta: la dependencia de Credential Manager / Sign in with Google, un cliente de Google por organización
  y la validación del token de identidad en la API del producto. Lo decide el PO.
- **Reseteo.** El administrador genera un código nuevo: la clave se borra y la generación de la cuenta sube, así que
  la clave y todas las sesiones anteriores dejan de servir. El 401 en la renovación cierra la sesión del teléfono con
  el aviso «Tu cuenta fue reseteada o este equipo fue revocado. Pedile un código al administrador.» Lo pendiente no se
  borra: su dueño es `api:{id}` y el id no cambia; sale al volver a entrar con el código en el mismo teléfono.
- **Traza y revocación.** El teléfono manda el id estable de su instalación como `equipo` en `/sesion/ingreso` y en
  `/sesion/alta`; el servidor anota la forma (clave o código), la fecha y el equipo, y puede revocar un equipo: sus
  tokens dan 401 en la renovación y en los pedidos de datos.

En la demo, el panel son comandos del receptor (`alta-nueva`, `cuenta-reseteo`, `cuenta-equipos`, `cuenta-revocar`,
ver `Demo/README.md`); el receptor en marcha relee el archivo de cuentas cuando cambia.

#### La credencial del teléfono y su alcance (el PO, 21/12/2026, K3 1)

Para que lo pendiente salga con la app cerrada, el teléfono tiene una credencial propia, distinta de la sesión:

- **Quién la emite.** La API, a una sesión con cuenta: `POST /sesion/credencial-de-equipo` con `Authorization: Bearer`
  y `{"equipo":"<id de la instalación>"}` devuelve `{"credencial":"…"}`. Si la sesión trae equipo, tiene que ser el
  mismo. Pedirla otra vez reemplaza la anterior.
- **Qué es.** Un secreto opaco de 256 bits aleatorios (base64url). El servidor guarda sólo su SHA-256, junto a la
  cuenta, con la generación, la cuenta de revocaciones del equipo y el último uso: las mismas ataduras que una sesión.
- **Para qué sirve.** Sólo para subir: va como `Authorization: Equipo <credencial>` en `POST /respuestas`, el PUT de
  fotos y adjuntos, la subida por partes (`HEAD`, `PUT` y `DELETE` de `…/subida`), `POST /respuestas/{clave}/cierre` y
  `POST /respuestas/{clave}/anulacion` (§2.9: la anulación es una fila del outbox más, con la autenticación del cierre).
  En cualquier otro punto (leer respuestas, bajar referencias o configuración, pedir otra credencial) el servidor
  contesta 403. Con un token de sesión, los puntos de subida funcionan igual que antes.
- **Cuándo deja de servir.** Con el reseteo de la cuenta, con la revocación de su equipo y después de N días sin uso
  (en la demo, `--credencial-dias`, 180 por defecto: los mismos de la vida de la sesión). Cada uso válido corre el
  último uso. Después, 401: el teléfono avisa y espera a que la persona vuelva a entrar.
- **Dónde vive en el teléfono.** En `SecureStorage` (en Android, cifrada con una clave de la Keystore), una por dueño
  (`api:{id}`). La sesión la pide después de cada ingreso, alta o renovación con cuenta si ese dueño no la tiene.
  Al cerrar sesión se olvida si ese dueño ya no tiene pendientes; si le quedan, se guarda hasta que salgan.
- **Cuándo se usa.** Sólo en el envío con la app cerrada, y sólo si `sync.segundoPlano` no está en `apagado`. Con la
  app abierta, el envío sigue usando el token de la sesión.

`cuenta-equipos` muestra qué equipos tienen credencial y cuándo la usaron por última vez.

### 2.4.2 Ensayo y producción

| Tema | Ensayo (receptor didáctico) | Producción |
| --- | --- | --- |
| Quién emite el token | El receptor, con `--ingreso-api <cuentas.json>` | La API del producto |
| Cuentas | `uicascaron-receptor cuenta-nueva`: genera la clave y la muestra una sola vez | Las del producto |
| Claves guardadas | PBKDF2-HMAC-SHA256, 600 000 iteraciones, sal de 16 bytes | Política del producto (OWASP ASVS 5.0.0) |
| Tokens | Opacos. Acceso de 5 min, renovación de 8 h con rotación | Política del producto |
| Renovación reusada | Revoca toda la sesión (RFC 9700 §4.14.2) | Lo mismo |
| Intentos | 5 claves mal dan 429 durante 30 s | Política del producto |
| Caché | Las respuestas con tokens llevan `Cache-Control: no-store` | Lo mismo |
| `Oidc` | `--oidc-emisor` queda, sin verificar. La demo no trae emisor | Emisor real con certificado público |

El receptor didáctico no es una referencia para producción. Los tiempos de la política (5 min de segundo plano,
backoff, caché) también son criterio de la demo.

*Fuente: [`Demo/tools/UICascaron.Receptor/IngresoApi/`](Demo/tools/UICascaron.Receptor/IngresoApi/).*

### 2.4.3 Propiedades de compilación y modo de ingreso

| Propiedad | Valores | Qué cambia |
| --- | --- | --- |
| `FcIngreso` | `Ninguno` (por defecto) · `Api` · `Oidc`, sin distinguir mayúsculas | La pieza B. El modo de ingreso sale de acá: `Api` es formulario (`auth.signInWithPassword`); `Oidc` es navegador (`auth.signIn`) |
| `FcApiUrl` | URL | Con `Api`, la raíz de la API del producto. Por defecto, `FcReceptorUrl` |
| `FcOidcAutoridad` · `FcOidcClienteId` | URL · texto | Con `Oidc`. La autoridad es obligatoria |
| `FcDesbloqueo` | `Ninguno` (por defecto) · `Sistema` | La pieza A. `Sistema` hace obligatorio el desbloqueo con la seguridad del teléfono, con cuenta o sin ella. En `guion.sh`, `FC_DESBLOQUEO` |
| `FcPantallasDeSesion` | `Contenido` (por defecto) · `Cascaron` | Quién dibuja el ingreso y el desbloqueo: la puerta del contenido o las pantallas XAML del cascarón |

La compilación falla y dice el motivo si llega `FcModoDeIngreso` (ya no existe), si llega `FcOidcAutoridad` sin
`FcIngreso` o con `Api`, si el valor es desconocido, si `Oidc` no tiene autoridad o si `Api` no tiene URL.

*Fuente: [`Demo/src/UICascaron.Shell/IngresoDelCascaron.targets`](Demo/src/UICascaron.Shell/IngresoDelCascaron.targets) L42–L53.*

El puente 2.0.0 trajo `auth.session` 2.0.0: `SesionInformada.modo` admite `"api"`. El puente 2.1.0 trae `auth.session`
2.1.0: con `Sistema`, la sesión `"dispositivo"` también puede estar `bloqueada`; es semántica nueva, sin valores nuevos.
Con `Api` o con `Sistema`, el cascarón sólo activa un contenido que declare `auth.session >=2.0.0` en `requires` ([FC-TEM-02](02-Cascaron-Puente-Y-Capacidades.md)).
Detalle en [DISENO §3.7](Demo/DISENO-RED-Y-AUTENTICACION.md#37-contenido-la-puerta-de-la-sesión-p4-038) y
[DISENO §6](Demo/DISENO-RED-Y-AUTENTICACION.md#6-contrato-del-puente-110-120-desde-el-login-tradicional).

Con `Sistema`, el desbloqueo anda con `Api`: el cofre de dos claves vuelve a cifrar cada rotación sin diálogo (DISENO §3.4).

### 2.4.4 `Oidc`: la teoría

RFC 8252 (*OAuth 2.0 for Native Apps*, BCP 212, 2017), §5, en la síntesis del dossier N2:

> «native apps MUST use an external user-agent»

**Qué implica.** La app no ve la clave de la persona. El formulario del emisor corre en el navegador del sistema (Custom
Tab en Android) y vuelve a la app por un esquema propio con un `code` que sólo sirve junto al `code_verifier` de PKCE
(RFC 7636). El cascarón lo arma con `WebAuthenticator` de MAUI Essentials y pide `prompt=login` en cada ingreso
interactivo (OIDC Core §3.1.2.1), para que la sesión viva del emisor no entre sola después de un cierre.

*Fuente: [`Demo/src/UICascaron.Core/Auth/Oidc.cs`](Demo/src/UICascaron.Core/Auth/Oidc.cs) L74–L79.*

`Oidc` compila y queda sin verificar: la demo ya no trae emisor de ensayo. Sirve contra cualquier emisor que cumpla
OpenID Connect y deja el doble factor en manos del emisor.

**Pieza C — manejador de cuentas del sistema. Idea, no se implementa.** El teléfono ya guarda cuentas y llaves de
acceso (*passkeys*): Credential Manager en Android y AuthenticationServices en iOS. La idea es que el formulario ofrezca
esas cuentas en vez de pedir la clave, y que una llave de acceso reemplace la clave. Hace falta que la API del producto
acepte llaves de acceso. iOS no se puede probar en el entorno del proyecto.

### 2.4.5 Pieza D — doble autenticación. Propuesta teórica

El formulario de `Api` no admite un segundo factor. Tres caminos, sin implementar:

- **`Oidc` con un emisor que pida el segundo factor.** El teléfono no cambia: el emisor decide los pasos.
- **El borrador *OAuth 2.0 for First-Party Applications*.** El endpoint de autorización por desafío admite pasos extra,
  como un segundo factor, y devuelve un `code` que se canjea con PKCE.
- **Una llave de acceso con verificación del usuario** (pieza C). Une algo que se tiene, el teléfono, con algo que se
  sabe o se es, el PIN o la huella. Puede valer por dos factores si la política del producto lo acepta.

La pieza A no es un segundo factor del servidor: prueba que la persona tiene el teléfono desbloqueado, no quién es para
la API.

### 2.5 Las dos máquinas de estado

```mermaid
stateDiagram-v2
    direction LR
    state Red {
        SinRed --> RedSinServidor: SistemaConRed
        RedSinServidor --> EnLinea: SaludOk
        EnLinea --> RedSinServidor: SaludFalla / LlamadaFallida
        EnLinea --> EnLineaMedida: PerfilMedido
        EnLineaMedida --> EnLinea: PerfilNoMedido
        EnLineaMedida --> RedSinServidor: SaludFalla
        RedSinServidor --> SinRed: SistemaSinRed
        EnLinea --> SinRed: SistemaSinRed
    }
```

```mermaid
stateDiagram-v2
    [*] --> SinCuenta
    SinCuenta --> Ingresando: IngresoIniciado
    Ingresando --> Activa: IngresoExitoso
    Ingresando --> SinCuenta: IngresoFallido (vuelve al previo)
    Activa --> Bloqueada: Bloquear
    Bloqueada --> Activa: DesbloqueoExitoso
    Bloqueada --> SinCuenta: ClaveInvalidada
    Activa --> Vencida: SesionVencida
    Activa --> Revocada: RenovacionRechazada / ClaveInvalidada
    Vencida --> Ingresando: reingreso
    Revocada --> Ingresando: reingreso
    Activa --> SinCuenta: Cierre
```

Sin cuenta y con `Sistema`, la máquina tiene sólo `Activa` y `Bloqueada` (`TransicionesDeSesion.SiguienteSinCuenta`):
arranca `Bloqueada` y la clave invalidada no la saca de ahí.

Las dos son funciones puras en `Core` (`TransicionesDeRed.Siguiente`, `TransicionesDeSesion.Siguiente`), probadas en
`tests/UICascaron.Core.Tests/Red/` y `Auth/`.

### 2.6 La política de la demo

```csharp
    public static IReadOnlyList<AccionDeclarada> Todas { get; } =
    [
        new(GuardarDocumentos, ClaseDeAccion.SoloLocal, ["documents.put", "documents.delete"],
            "Alta, modificación y baja de documentos del teléfono: no necesita red."),
        new(EnviarFormulario, ClaseDeAccion.Encolable, ["encuestas.enqueueRespuesta"],
            "Registrar un formulario: se guarda con su fila del outbox y sale cuando haya red y sesión (P5)."),
        new(EnviarAhora, ClaseDeAccion.SoloEnLinea, ["outbox.sendNow"],
            "«Enviar ahora»: fuerza una pasada del sincronizador. Sin servidor no tiene sentido: se bloquea con motivo."),
        new(Ingresar, ClaseDeAccion.SoloEnLinea, ["auth.signIn", "auth.signInWithPassword"],
            "Ingresar con la cuenta (formulario propio o navegador del sistema): necesita llegar al emisor."),
        new(ActualizarReferencias, ClaseDeAccion.SoloEnLinea, ["referencias.actualizar"],
            "Bajar un conjunto de datos de referencia (el plan del día, las zonas): necesita el servidor.")
    ];
```

*Fuente: [`Demo/src/UICascaron.Core/Red/PoliticaDeAcciones.cs`](Demo/src/UICascaron.Core/Red/PoliticaDeAcciones.cs) L90–L102 (Ingresar en L98–L99).*

| Clase | Permitida si | Queda pendiente si |
| --- | --- | --- |
| `SoloLocal` | Entrada abierta | Nunca |
| `Encolable` | Entrada abierta | No hay servidor o la sesión no es válida |
| `SoloEnLinea` | Entrada abierta, con servidor y sesión válida | Nunca |

**Cuánto tarda en salir lo pendiente** (el presupuesto de recuperación). La norma de red móvil deja a cada app decir
cuántos reintentos admite, qué aviso muestra y cuánto puede tardar en recuperarse (`Red-Movil-Problematica` §3.2). La
demo declara:

| Caso | Presupuesto | Qué se ve mientras tanto |
| --- | --- | --- |
| Vuelve la red con el servidor respondiendo | Lo pendiente **empieza a salir en 10 s o menos** desde que vuelve la red, sin esperar el backoff de cada fila | La línea de estado dice «Enviando N…» desde el primer envío hasta que termina la pasada |
| Se abre la app con red y con pendientes | La primera pasada **empieza en 10 s o menos** desde que se ve el contenido, también sin esperar el backoff | Lo mismo |
| Hasta 20 pendientes, con el servidor respondiendo | La salida queda vacía, o lo que no entra en carta muerta, **en 60 s o menos** | Cada registro pasa por «Enviando…» a «Enviado» o «No se envió» (`Conocimientos/Knowledge-Blazor-WebAssembly.md` §6.5) |
| Sin servidor | Sin presupuesto: reintenta con backoff de 5 s a 10 min por fila, sin límite de intentos | El aviso de red y «Por enviar: N». Nada dice «enviando» |

- **De dónde salen los números.** Al volver la red, el chequeo de salud sale enseguida y tarda 3 s como mucho
  ([`TransicionesDeRed.cs`](Demo/src/UICascaron.Core/Red/TransicionesDeRed.cs) L59). Al confirmar el servidor, la
  pasada salta el backoff
  ([`SincronizadorDelOutbox.cs`](Demo/src/UICascaron.Shell/Sync/SincronizadorDelOutbox.cs) L71–L85), y entre
  pasadas espera 30 s (L23).
- **Lo que falta verificar.** Que la primera pasada después de abrir salte el backoff: depende de que el monitor pase a
  «con servidor» después de que arranca el sincronizador. **NO VERIFICADO.**
- **Cómo se mide.** En el emulador, contando lo que llega al receptor, no la cuenta de «Por enviar»: un simulador puede
  vaciar la lista sin enviar nada. Hasta esa corrida, las tres cifras son **propuesta**.
- **«Enviando N…»** necesita el campo `enviando` del puente (`02-Cascaron-Puente-Y-Capacidades.md` §2.8).

### 2.7 Fotos en el envío

Una respuesta con fotos es una sola fila del outbox. Las fotos no tienen fila propia: viajan con la de su respuesta.

- **Cómo sale.** El sincronizador manda primero la respuesta y después cada foto con
  `PUT /respuestas/{clave}/fotos/{id}`. La fila pasa a `Enviada` sólo cuando el receptor aceptó todas.
- **Reintento parcial.** Cada foto aceptada deja una marca `.ok` y se borra su `.jpg`. Si la red se corta en el medio,
  el próximo intento sube sólo las que faltan. La respuesta repetida no se duplica: el receptor es idempotente.
- **Qué se borra y cuándo.** La carpeta `envios/{clave}` se borra después de guardar la fila como `Enviada`, nunca
  antes. Si la app se cierra en el medio, la limpieza del arranque la borra.
- **Una foto que falta.** Si el `.jpg` no está en el teléfono, la fila va a carta muerta (`Rechazada`) con su motivo.
  No se manda una respuesta que dice tener una foto que nunca va a llegar.
- **Copia de seguridad.** Con `Sistema`, las reglas de extracción dejan fuera la carpeta `fotos`, igual que la base: son
  datos de la persona y no viajan a la nube ni a otro teléfono (§2.1, «Clave invalidada y copia»).

**La regla del paquete completo** (ADR-0004, K2-1, K2-7 y K2-8). Un registro cuenta sólo cuando el servidor tiene sus
datos y todos sus adjuntos, cada uno con los bytes y la huella que declaró el teléfono. Lo completo lo deduce el
servidor, no una marca del teléfono.

- **Teléfono.** Al guardar la fila, el cascarón arma el `manifiesto`: por adjunto, `id`, `tipo` (MIME), `bytes` y
  `sha256` en hex minúsculas, calculados de los archivos ya adjuntados (`AlmacenDeFotos.ManifiestoAsync`). Lo arma el
  contenedor, no el contenido; `fotos` sigue como forma vieja. Si la respuesta trae `paquete`:
  - la fila pasa a `Enviada` sólo con `completo` o `cerradoSinAdjunto`;
  - con `faltan`, vuelve a subir sólo esos adjuntos, aunque tengan su marca `.ok`: el servidor manda;
  - `incompleto` no es una falla: la fila sigue pendiente, no cuenta un intento y nunca va a carta muerta (K2-7);
  - un adjunto que no coincide con el manifiesto (422, sigue en `faltan`) se reintenta con el backoff de siempre;
    `cartaMuerta` o `versionRetirada` rechazan la fila, como hoy;
  - lo aceptado deja su `.ok`, pero el archivo se guarda hasta el `completo` (K2-1). Después, la carpeta se guarda los
    días de `-p:FcDiasDeLoEnviado` (por defecto 7, valor inicial sin medir) y se borra (respuesta 9 del PO).
- **Receptor.** Contesta `"paquete":{"estado","faltan"}` al `POST /respuestas` y al PUT de cada adjunto
  (`/respuestas/{clave}/fotos/{id}` o `/respuestas/{clave}/adjuntos/{id}`). Verifica cada adjunto contra el manifiesto
  y da 422 con su motivo al que no coincide. El `estado` de siempre (`aceptada`, `cartaMuerta`) no cambia.

Las cuatro preguntas de la regla 10 del ADR-0004:

| Pregunta | Respuesta |
| --- | --- |
| Qué problema resuelve | Hoy el servidor da por recibida una respuesta antes que sus fotos y el teléfono borra cada foto al aceptarla: un adjunto que el servidor perdió no se repone |
| Cómo se activa | La enciende o la apaga el receptor (`--paquete-completo`). El teléfono no tiene interruptor propio: hace la regla nueva si la respuesta trae `paquete` |
| Qué cuesta | Espacio en el teléfono: los adjuntos se guardan hasta el `completo` y después sus días. Un hash SHA-256 por adjunto al guardar la fila. El aviso de espacio libre bajo un umbral (K2-1) todavía no está |
| Qué pasa apagada | Si la respuesta no trae `paquete`, el teléfono hace lo de antes: la fila pasa a `Enviada` cuando llegaron la respuesta y sus fotos, y cada foto se borra al aceptarla. El manifiesto viaja igual y el receptor apagado lo ignora |

Cómo se ve en la app: mientras el paquete está incompleto, la fila sigue contando en `outbox.status` y en «Pendientes de
envío» de Diagnóstico, y la bitácora repite `outbox: {clave} intento N → Pendiente (… paquete Incompleto, faltan …)`
con el mismo N, porque no suma intentos. Con el `completo`, la fila pasa a `Enviada`, la cuenta de pendientes baja y la
bitácora dice `→ Enviada (… paquete Completo)`.

El contrato de la foto y su almacenamiento están en
[FC-TEM-02 §2.9](02-Cascaron-Puente-Y-Capacidades.md#29-fotos); el PUT del receptor, en
[DISENO §3.5](Demo/DISENO-RED-Y-AUTENTICACION.md#35-outbox-con-dueño-p4-p5).

**Topes del adjunto, vigía y contador (K2-4, ADR-0004).** Cifras de la prueba medida de la bandeja (escenarios E5 y E6): con la subida de `edge` o `umts`, de unos 120 kbit/s, 20 s alcanzan para una foto de unos 300 KB; con un solo tope por pedido, una foto de 1 MB en red lenta no llega nunca. Por eso cada tramo tiene su tope (`Core/Outbox/TopesDelEnvio.cs`):

| Tope | Valor | Por qué |
|---|---|---|
| Conexión (DNS, TCP y TLS) | 10 s, aparte del pedido | En E3 un DNS de 5 s dejó la bandeja sin enviar con un tope de 3 s; 10 s lo pasan con margen. En Android, `AndroidMessageHandler.ConnectTimeout`; en iOS el manejador nativo no lo tiene y manda el tope del pedido |
| Fila (JSON) | 20 s fijo | La fila sin fotos es chica; en E1 y E5 todas llegaron con 20 s |
| Adjunto (PUT) | `min(300 s, 20 s + bytes / 15 000 B/s)` | Piso de 20 s (la foto de 300 KB de E5) más el tiempo a 120 kbit/s; techo de 300 s, donde entra la foto de 3 MB de E5 (unos 230 s). Más de unos 4,2 MB necesita la subida reanudable |
| Vigía de «sin avance» | 30 s sin un byte del cuerpo | Deja pasar los cortes de 5 s de E6 y el vaciado del búfer del socket (unos 450 KB a 120 kbit/s); corta una subida colgada mucho antes del techo |

- **El vigía** mira el cuerpo del PUT, en tramos de 16 KB: si en 30 s no pasa ninguno, corta el pedido aunque no se haya llegado al tope. Terminado el cuerpo, la respuesta la espera el tope del adjunto. Un corte del vigía o del tope es una falla de red: la fila se reintenta con el backoff de siempre (K2-7), nunca va a carta muerta.
- **El contador** suma un intento a la foto que no llegó, no a la fila ni a las otras fotos, y lo guarda junto a ella (`envios/{carpeta}/{id}.intentos`, con el último motivo y los bytes); se borra cuando el receptor la acepta. El paquete incompleto no suma. Diagnóstico muestra, en «Outbox», las fotos por subir y, por cada pendiente que ya falló, sus intentos, sus bytes y el último motivo.
- **El aviso** aparece desde el tercer intento fallido de una misma foto: «la foto X no termina de subir: probá con wifi», en el detalle de la fila y en Diagnóstico. Uno puede ser un corte de paso y dos, mala suerte; tres seguidos, cada uno con un tope ya calculado para 120 kbit/s, dicen que la red está por debajo de la mínima medida.
- **En la bitácora:** un corte se ve como `red: foto {id} cortada, vigía: sin avance en 30 s ({enviados} de {total} bytes)` (o `tope del adjunto: {s} s (…)`), y después `outbox: {clave} intento {n} → Pendiente (foto {id}: vigía: … (intento {k} de la foto))`, con `; la foto {id} no termina de subir: probá con wifi` desde el tercero.
- **Lo que falta medir:** el vigía de 30 s, el umbral de 3 intentos y el tope de conexión salen de E3, E5 y E6 y de un criterio; el tamaño real del búfer del socket en el teléfono no se midió. Se confirman con la prueba en el emulador.
- **Lo que se vio en el emulador:** con la subida frenada a ~117 kbit/s del lado del receptor, una foto de 1 MB llegó en 71,7 s, dentro de su tope de 90 s, y el receptor la tiene completa. El vigía no se pudo provocar: la red del emulador acepta el cuerpo entero enseguida, así que el teléfono nunca ve «sin avance», y un corte sólo del lado del receptor termina en el tope del adjunto, sin carta muerta. El vigía y el aviso «probá con wifi» se prueban con un freno del lado del teléfono o en un teléfono real.

**La versión retirada, en revisión** (ADR-0004, K3 3). Una respuesta tomada con una versión de la definición que ya se
retiró ya no va a carta muerta si sus valores cumplen esa versión: el receptor la guarda con el estado `versionRetirada`
y contesta **202, «recibida, en revisión»**. Con la pieza del paquete encendida, el cuerpo trae
`paquete: {estado: "versionRetirada", faltan: [...]}`; sus adjuntos se reciben y verifican como los de cualquier respuesta, y
cada PUT contesta `paquete` con `versionRetirada` y el `faltan` al día. Con la pieza apagada, el mismo 202 va sin `paquete`.
Si los valores no cumplen la versión, o la versión nunca se publicó, sigue siendo carta muerta con 422. No cuenta en
`completas`, ni en totales ni en exportes, y no está en `aceptadas` (K2-9): `GET /respuestas` la lista aparte en
`versionRetirada`. La decide el administrador con `POST /respuestas/{clave}/decision {decision: "aceptar" | "rechazar",
motivo, firma}`, con el patrón del cierre: `aceptar` la devuelve a la regla del paquete completo (`completo` o
`incompleto`), `rechazar` la pasa a carta muerta con el motivo; la decisión queda guardada con motivo, firma y hora, sin
motivo o firma es 400 y una segunda decisión es 409.

**La subida de adjuntos sin mínimo de tasa** (ADR-0004, K2-4). Kestrel corta con 408 un cuerpo que baja de 240 B/s
(`MinRequestBodyDataRate`). En los PUT de adjuntos (`/respuestas/{clave}/fotos/{id}` y `/adjuntos/{id}`) el receptor
apaga ese mínimo por pedido (`IHttpMinRequestBodyDataRateFeature` en `null`): con la red lenta, el corte por falta de
avance lo hace el vigía del teléfono (30 s). El resto de las rutas queda con el valor por defecto. Toda respuesta del
receptor lleva el encabezado `Date` de Kestrel, también los errores (K2-3).

**La subida reanudable, del lado del teléfono** (ADR-0004, K2-12; Propuesta §3.4). Un adjunto grande que se corta a
mitad no vuelve a empezar desde 0: va por partes, debajo de su PUT e invisible para el contenido.

- **Qué protocolo y por qué.** Un PUT por partes propio sobre un recurso aparte,
  `/respuestas/{clave}/adjuntos/{id}/subida`, con los nombres de encabezados del borrador del IETF
  (`Upload-Offset`, `Upload-Length`, `Upload-Complete: ?1`, `Upload-Limit`). No se usa el borrador entero porque
  todavía no es RFC y cambió varias veces en 2026, y porque su respuesta 104 rompe el cliente HTTP de Android (OkHttp
  no espera respuestas 1xx que no pidió). Tampoco tus, porque exige sumar paquetes y la regla es no sumar dependencias.
  Las partes no van sobre el PUT de siempre: un receptor viejo no mira `Content-Range` y guardaría la primera parte
  como el archivo entero (RFC 9110 §14.5); en el recurso aparte, el receptor viejo contesta 404 o, como ASP.NET ante un HEAD sin endpoint, 405 (medido en el emulador).
- **El contrato.** `HEAD` dice cuánto tiene el receptor (`Upload-Offset`). Cada parte va por `PUT` con
  `Content-Range: bytes a-b/L` y vuelve con 204; la última contesta lo mismo que el PUT entero (el 201 con el
  `paquete` de K2-8, y sigue la regla del paquete completo). Un 404, 405 o 501 en el HEAD quiere decir «usar el PUT entero»: el
  adjunto queda en modo `entero` y no se insiste. Un 409 se corrige con un HEAD (hasta tres veces por intento). Un 422
  (la huella del archivo no coincide con el manifiesto) vuelve a 0 y cuenta un intento. **La verdad es el HEAD:** al
  arrancar, después de un error o de un cambio de red (K2-5 recrea el cliente y cancela la parte en vuelo), el
  teléfono hace un HEAD y sigue desde su `Upload-Offset`, aunque lo guardado diga otra cosa. Si el HEAD dice que el
  adjunto ya está entero (se perdió la contestación de la última parte), se reenvía la última parte para recibir el
  paquete; si el receptor contesta 409, va el PUT entero, que la idempotencia iguala.
- **Qué guarda el teléfono.** Por adjunto, junto a sus marcas (`.ok`, `.completo` y `.intentos`), el archivo
  `{id}.subida` con `modo`, `confirmados`, `intentos` (los del contador de K2-4), `L` y `sha256`. Se actualiza
  después de cada 204 y se borra con la marca `.ok`.
- **Topes (K2-4).** Cada parte lleva el tope del adjunto calculado con los bytes de esa parte y el vigía de 30 s; el
  HEAD, el tope corto del JSON. Un intento es un ciclo de HEAD y partes hasta que algo corta: el aviso «probá con
  wifi» sigue contando intentos así. Un corte por cambio de red no suma.
- **El DELETE.** Cuando la fila pasa a carta muerta o a «recibida, en revisión» (versión retirada sin nada que
  falte) con lo parcial sin completar, el teléfono manda un DELETE, una vez; si falla, no se reintenta (lo limpia el
  vencimiento del receptor).
- **Cómo se activa.** `-p:FcReanudableTipos=video` (por defecto): lista separada por comas, compara por el prefijo
  del tipo MIME. Para apagarla, `-p:FcReanudableTipos=ninguno`: MSBuild no distingue una propiedad vacía de una sin
  dar. `-p:FcReanudableParteKiB=4096` (por defecto, 4 MiB): un adjunto va por partes si su tipo está en la lista y
  sus bytes superan una parte. La parte es un valor inicial sin medir: se fija con la regla
  parte ≤ (velocidad de subida p10 medida × tope del adjunto) / 2; con 256 kbit/s daría 1 MiB. Hoy el teléfono sólo
  adjunta fotos (`image/jpeg`, ≤10 MB), así que con el valor por defecto todo sigue por el PUT entero hasta que haya
  adjuntos de video.
- **Qué cuesta.** Un HEAD por intento y un pedido por parte (con 4 MiB, 25 pedidos para 100 MB); el SHA-256 del
  adjunto en el teléfono en cada intento; un archivo chico por adjunto. Una parte cortada se pierde entera.
- **Bitácora** (`adb logcat -s FC`): `red: adjunto {id} reanuda desde el HEAD: {N}/{L} confirmados`,
  `red: adjunto {id} parte {a}-{b}/{L} confirmada` (la última suma `; adjunto completo (HTTP {código})`),
  `red: adjunto {id} sin subida reanudable en el receptor (HEAD {código}): va por el PUT entero`,
  `red: adjunto {id} parte {a}-{b}/{L}: 409, el receptor tiene {N}; se corrige con un HEAD`,
  `red: adjunto {id} huella no coincide (422): vuelve a 0`,
  `red: adjunto {id} parte {a}-{b}/{L} cancelada por cambio de red ({x} de {n} bytes)` y
  `red: adjunto {id} subida parcial descartada (DELETE {código})`.
- **Si se descarta** (regla 10): se apaga con `ninguno` y todo vuelve al PUT entero de siempre, sin cambiar el
  contenido ni el puente (el campo `avance` deja de aparecer). Los `.subida` que queden en el teléfono no estorban y
  se borran con la carpeta del envío. **Reabrir si** sale el RFC del IETF y hay que hablar con un servidor ajeno.
- **Falta medir:** cortar la red a mitad de una parte en un teléfono real y ver que el HEAD devuelve el borde anterior
  y que el archivo final coincide con su SHA-256.

- **Lo que se vio en el emulador** (partes de 256 KiB y una foto de 1 MB): la subida de punta a punta, la reanudación desde el HEAD en un borde de parte después de un corte de 40 s con la red a ~120 kbit/s (entraron al receptor L más una parte, no 2L), después de cerrar la app y después de apagar el Wi-Fi, sin carta muerta, y el HEAD, el 409 y el DELETE con curl. El receptor de antes contesta 405 al HEAD, y por eso el teléfono también lo toma como «usar el PUT entero». Con la red del emulador, la parte abandonada siguió abierta un rato en el receptor y dio «409, hay otro PUT en curso», que costó un intento de más: el candado se libera cuando esa parte termina o vence.

**La subida reanudable, del lado del receptor** (ADR-0004, K2-12). Va debajo del PUT de cada adjunto y es invisible
para el contenido: la identidad sigue siendo `{clave, id}`, con su dueño y la huella del manifiesto (K2-8). El recurso es
aparte, `/respuestas/{clave}/adjuntos/{id}/subida`, porque el PUT de siempre no mira `Content-Range` y guardaría una parte
como si fuera el adjunto entero (RFC 9110 §14.5). Tiene la misma autorización que el PUT del adjunto y tampoco tiene
mínimo de tasa del cuerpo (K2-4). Los encabezados toman los nombres del borrador del IETF, pero el protocolo es propio:
no hay creación, ni PATCH, ni respuestas 1xx. `/fotos/{id}` no tiene `/subida`: las fotos van enteras.

- `HEAD …/subida` contesta 200 con `Upload-Offset` (los bytes confirmados), `Upload-Length` (los bytes del manifiesto),
  `Upload-Complete` (`?1` si el adjunto ya está entero, por cualquiera de los dos caminos) y
  `Upload-Limit: max-size=<tope del adjunto>, max-append-size=<bytes por parte>, max-age=<segundos que le quedan a lo parcial>` (los nombres y su sentido son los del borrador del IETF -16, §5.1), sin caché. Da 404 si la
  respuesta no está, si es ajena, si su manifiesto no declara ese id o si la pieza del paquete completo está apagada; el
  teléfono lo lee como «usar el PUT entero».
- `PUT …/subida` con `Content-Range: bytes a-b/L` y `Content-Length: b-a+1` agrega la parte si `a` es lo confirmado y
  contesta 204 con el nuevo `Upload-Offset`. La última parte da lo mismo que el PUT entero (201 con `paquete`) más
  `Upload-Complete: ?1`: el receptor calcula el SHA-256 de todo leyendo el `.part` como flujo, lo compara con el
  manifiesto y pasa el archivo (no un `byte[]`) por la misma regla que el PUT entero (dueño, idempotencia con la huella,
  estructura si es un JPEG y paquete completo); si se acepta, el `.part` se mueve al lugar del adjunto, sin copiarlo
  en memoria. Una huella que no coincide da 422
  «huella no coincide» con `Upload-Offset: 0`, y lo parcial se borra. Un `a` que no coincide, una parte repetida, una
  subida vencida u otro PUT del mismo adjunto en curso (hay un candado por `{clave, id}`) dan 409 con el `Upload-Offset`
  real. Un rango mal formado, un `L` distinto del manifiesto o un `Content-Length` que no es `b-a+1` dan 400; una parte
  más grande que `max-append-size`, 413; un `L` más grande que el tope del adjunto (abajo), 413 en el HEAD y en cada parte. El adjunto ya completo con la misma huella da 200 «repetida».
- `DELETE …/subida` borra lo parcial y contesta 204, también si no había nada.

Cada parte es atómica: se escribe en un temporal y se agrega sólo si llegó entera. Un cuerpo cortado o una conexión
abortada (K2-5) la descartan entera, así que `Upload-Offset` siempre cae en el borde de una parte y una respuesta perdida
se arregla con un HEAD. Lo parcial vive en `{datos}/parciales/{clave}/{id}.part`, con `{id}.json` al lado (largo, huella,
dueño, creación, último avance y bytes confirmados). Se borra al completar, ante una huella que no coincide, con un DELETE,
cuando la respuesta pasa a `VersionRetirada` o a carta muerta, y a los 7 días sin avance: el vencimiento se barre al
arrancar y en cada HEAD o PUT de esa clave. Lo parcial no cuenta en `faltan` ni en las aceptadas (K2-8, K2-9), y cada
HEAD o parte del dueño cuenta como contacto del teléfono (respuesta 13 del PO). El tamaño máximo de una parte es la
opción `--parte-max-kib` (5120 por defecto: la parte de 4 MiB de la app más un margen); el receptor fija el
`MaxRequestBodySize` de Kestrel de esa ruta en ese valor. El PUT entero sigue con el tope de 10 MB
(`FotosRecibidas.LimiteDeBytes`): un adjunto más grande, como un video (K3 8), sólo entra por partes. La subida por
partes tiene su propio tope por adjunto, la opción `--reanudable-max-mib` (2048 por defecto, un valor inicial sin medir):
un `Upload-Length` más grande da 413 en el HEAD y en la primera parte. Se anuncia en `Upload-Limit` como `max-size`, el
tamaño total de la subida en el borrador del IETF. La comprobación de estructura sigue sólo para JPEG: una foto se lee entera y por
eso sigue con los 10 MB; un video no se abre. Como el paquete completo, está pensado
para una sola instancia del receptor: lo parcial en el disco local no se comparte.

### 2.8 La hora del servidor, la automática y la bajada (ADR-0004)

**La hora del servidor (regla 5, K2-3).** En las dos cadenas de `FabricaHttp`, la del receptor y la del canal, el primer eslabón es `ManejadorDeHoraDelServidor`. Lee el encabezado `Date` de cada respuesta y guarda el desfase, que es la hora del servidor menos la del teléfono al recibirla, junto con la hora de la última respuesta. Los dos datos se conservan entre arranques. `RelojDelServidor` (Core) da la hora del teléfono más ese desfase; si todavía no hay desfase, da la del teléfono. Con esa hora se calculan el `fin` del comprobante y el vencimiento de la sesión, que antes se calculaba y se comparaba con la hora del teléfono, tanto con Oidc como con Api. Así, si la persona corrige el reloj entre el ingreso y la renovación, la sesión ya no vence antes ni después de lo que dijo el servidor. Cuando el desfase pasa `-p:FcUmbralDeDesfaseSeg`, la persona ve «Revisá la hora del teléfono» y la bitácora lo anota. El umbral es de 300 s, un valor inicial sin medir. La captura nunca se bloquea por el reloj. `Date` tiene resolución de un segundo y llega con la demora de la red, así que el desfase arrastra ese error, muy por debajo del umbral.

**La automática (K3 2).** `-p:FcSincronizacionAutomatica` admite `apagada`, `wifi` o `wifiYDatos`, y por defecto vale `wifiYDatos`, que es lo que la bandeja hacía antes. La red decide si la bandeja envía sola. Con `wifi` envía sólo en línea por Wi-Fi o Ethernet (el estado `EnLinea` del monitor, que sale de `ConnectionProfiles`), nunca por datos móviles. Con `apagada` no envía sola. Lo que la persona elige con `sync.setAutomatic` se guarda y manda sobre el valor de la app. El botón, `sync.run` u `outbox.sendNow`, siempre funciona.

**La bajada (K3 10).** `-p:FcBajada` admite `automatica` o `manual`, y por defecto vale `manual`. Con `automatica`, cada sincronización automática que envió baja también las referencias, como mucho una vez cada 15 minutos (un valor inicial sin medir), y deja su comprobante: el plan se iguala solo. Con `manual`, sólo baja con `sync.run`. En ese caso, con la misma frecuencia, el cascarón pregunta qué versión tiene el servidor y, si es más nueva, lo avisa en `sync.status.novedades` y en `sync.changed`. Esa pregunta usa `GET referencias/{conjunto}`, la única consulta que hay: el receptor no tiene una consulta sólo por versión ni ETag en referencias, así que cuesta lo que pesa el conjunto.

**Los valores de cada app de ejemplo.** RelevamientoVial: `-p:FcSincronizacionAutomatica=wifiYDatos -p:FcBajada=automatica`. Trayecto: `-p:FcSincronizacionAutomatica=wifi -p:FcBajada=manual`. Hoy se fijan al compilar; cuando entre la configuración remota, serán ajustes del administrador por app.

**Qué pasa si se descartan (regla 10).** La sincronización no se descarta, porque es el camino por el que el contenido sube lo pendiente (K2-11). Si se apaga la automática, sólo se sincroniza con el botón. Con la bajada manual, la app sigue con lo que tiene hasta que la persona toque «Sincronizar». Sin el comprobante, la persona no sabe qué subió ni qué quedó. Sin la hora del servidor, la sesión y el comprobante vuelven a depender del reloj del teléfono.

**Recibida, en revisión (K3 3).** Si el receptor contesta HTTP 202 a una fila tomada con una versión retirada, con la pieza del paquete encendida (`paquete: {estado: "versionRetirada", faltan: [...]}`), el teléfono sube los adjuntos de `faltan`, como siempre. Cuando `faltan` queda vacío, o si el 202 llega sin `paquete`, la fila pasa al estado final `EnRevision`. No se reintenta, no es carta muerta y no suma a pendientes. Sus archivos se guardan como los de una enviada, durante `FcDiasDeLoEnviado` días (K2-1), y la fila cuenta en `enRevision` del comprobante. Antes, una fila así iba a rechazada.

**El aviso de espacio (K2-1, respuesta 7 del PO).** Diagnóstico muestra el espacio libre del teléfono, lo que ocupan las
fotos pendientes y las enviadas que todavía se guardan, el desfase con el servidor y la hora de su última respuesta.
Con menos MB libres que `-p:FcUmbralDeEspacioMb` (500, valor inicial sin medir), la pantalla del contenido muestra un
aviso fijo: «Queda poco espacio en el teléfono: enviá lo pendiente». Sólo avisa: **nunca se borra lo pendiente**.
Pendiente: frenar las capturas periódicas con el teléfono lleno no entra en esta versión.

**Clientes al cambiar de red (K2-5, B2; ADR-0004).** Regla: cuando el monitor de red ve un cambio de red (otro perfil, como de WiFi a datos, o la vuelta de «sin red» a «con red»; un evento repetido con la misma huella no cuenta), se recrean los `HttpClient` del receptor y del canal y se cancela el PUT en vuelo (`Core/Red/RenovadorDeClientes.cs`).

- Quien usa un cliente guarda un `ClienteRenovable` y pide `.Actual` en cada uso: el próximo pedido abre una conexión nueva y resuelve el nombre otra vez, con el mismo manejador de la plataforma (en Android, `AndroidMessageHandler`).
- El PUT cortado es falla de red: la fila se reintenta y nunca va a carta muerta (K2-7), y no suma al contador de la foto (K2-4), porque el corte no es culpa del adjunto. El doble envío lo absorbe la idempotencia por clave y por `{clave, id}`.
- La persona ve «Reconectando…» en `motivo`, con el estado `RedSinServidor` de siempre, hasta el próximo chequeo de salud bueno. El puente no suma valores.
- En la bitácora (logcat): `red: clientes recreados (WiFi → Cellular)` por cada recreación y `red: foto {id} cancelada por cambio de red ({enviados} de {total} bytes)` por cada PUT cortado.
- Lo que se vio en el emulador: la recreación al volver el Wi-Fi (`red: clientes recreados (sin red → WiFi)`) y la fila siguiente aceptada. La cancelación del PUT no se pudo provocar: apagar el Wi-Fi del emulador aborta el socket antes de que la app cancele, y la fila se reintenta igual, sin carta muerta y sin duplicarse en el receptor. La cancelación sirve para el caso en que el socket viejo queda colgado, como al pasar de Wi-Fi a datos en un teléfono; se mide en un teléfono real, junto con la B4.

**Pendiente: el reintento corto de DNS (K2-5, B4).** No se hace todavía. La K2-5 lo condiciona a que la prueba E3, con un DNS de hasta 30 s, muestre en un **teléfono real** que el chequeo de salud corta a tiempo, y la E3 se midió en el emulador (`Expedientes/0003-Sincronizacion-Resiliente/Prueba-F2.md` §4 y §6). Además, con un DNS de 5 s o más, lo que deja la bandeja sin enviar con la red sana es el tope de 3 s del chequeo de salud, y un reintento corto no cambia eso; la prueba propone separar el tope de la resolución del tope del pedido. Queda pendiente de esa medida en un teléfono real; el chequeo de salud no cambia.

### 2.9 La anulación en el receptor (el PO, 20/12/2026)
`POST /respuestas/{clave}/anulacion {codigo, texto?, el, reemplazadaPor?, firma}`, con la misma autenticación que `/respuestas/{clave}/cierre` (ajena = 404). Se guarda junto a la respuesta, sin borrar nada, y el `GET /respuestas/{clave}` la muestra en `anulacion`. 200 «anulada»; la misma, 200 «repetida»; con `reemplazadaPor` nuevo, 200 «completada»; otro motivo, 409; sin respuesta todavía, 404, y el teléfono reintenta como cualquier fila; sin firma o código inválido, 400.

## 3. Aplicación por escenario

| Escenario | Qué aporta | Según el contexto |
| --- | --- | --- |
| `ESC-1` | Sin cuenta todavía: `SinCuenta`, o `FcIngreso=Ninguno` (sesión por dispositivo) | `CTX-4`: no hay ingreso; `CTX-5`: «Ingresar con tu cuenta» |
| `ESC-2` | No aplica: la activación del contenido no depende de la sesión | — |
| `ESC-3` | `auth.session` es una capacidad del catálogo; un contenido que la pide como `requires` no se activa sin ella | — |
| `ESC-4` | Banda permanente, `Encolable` pendiente, reconexión automática que vacía el outbox | `CTX-6`: `EnLineaMedida` no verificado en dispositivo |
| `ESC-5` | `SinTokensEnElPuenteTests` en la compuerta: ni el token ni la renovación cruzan el puente | — |
| `ESC-6` | El ingreso con cuenta es disparador de la consulta del canal (P2) | No observado en la demo |
| `ESC-7` | La versión mínima del cascarón se evalúa también al ingresar (P4) | Diseño, no ejecutado |

## 4. Ejemplos concretos

### 4.1 Encuesta sin red y reconexión sola (corrida real, E03)

**Qué demuestra.** Que lo encolado sale solo cuando vuelve el servidor, con el dueño correcto.
**Precondición.** APK en modo con cuenta; `encuestador` ingresado; modo avión.
**Resultado.** Encuesta registrada a las 23:31:24Z sin red; receptor levantado a las 23:33:15; la app pasó sola a
`EnLinea` en 6,4 s y la fila se envió a +0,57 s, con dueño `encuestador` (E03 §4.3).

### 4.2 Cerrar sesión conserva lo pendiente (corrida real, E03)

**Qué demuestra.** P4: «retener es reversible, borrar no».
**Precondición.** Una encuesta pendiente; «Cerrar sesión».
**Resultado.** La confirmación avisa que lo pendiente se conserva; queda `SinCuenta` con «pendientes conservados 1»;
con red, el outbox **no** envía sin sesión; al reingresar como `encuestador`, la fila sale en 0,7 s (E03 paso `g`).

### 4.3 Quitar el bloqueo de pantalla (corrida real, E03 y correcciones)

**Qué demuestra.** Que la clave del Keystore se invalida al quitar el bloqueo y la app no deja entrar sin volver a
ingresar.
**Precondición.** Desbloqueo activado; `adb shell locksettings clear --old 1234`.
**Resultado.** En E03 la sesión quedó `Revocada`; después de las correcciones, desde `Bloqueada` pasa a `SinCuenta`
(DISENO §3.2, «corrector E03»). En E03 el desbloqueo todavía se ofrecía como opción. Hoy, con `Sistema`, sin bloqueo
de pantalla y sin ingreso con cuenta, la app no abre y muestra el motivo (D-03 = T1). Con ingreso (`Api` u `Oidc`), se
ingresa con la cuenta en cada apertura y no se guarda la renovación (ADR-0002, enmienda 1). Sin cuenta, la clave invalidada no pide cuenta: el cofre se
vuelve a configurar con un diálogo y lo pendiente no se toca.

Desde la 0.6.0 (cascarón 2.5.0), la pantalla de ingreso deja «Ingresar» por encima del pie y del teclado, y el campo
Usuario queda fuera del autocompletado del sistema. La sesión con ingreso `Api` se restaura después de un arranque en
frío, también cuando el sistema mató el proceso con la cámara abierta ([FC-TEM-04 §4.3](04-Estrategia-De-Pruebas.md#43-la-muerte-forzada-con-la-cámara-abierta)).

### 4.4 El diálogo de PIN de Android 13

**Qué se vio.** En un teléfono con Android 13 y bloqueo por PIN, el diálogo del sistema que pide el PIN para desbloquear
la app ocupa la pantalla entera, no trae un botón «Cancelar» y no se cierra tocando afuera. Quien lo ve por primera vez
puede creer que la app quedó trabada.
**Qué hace el cascarón.** Si la persona cancela, la pantalla de desbloqueo del cascarón sigue al frente con su botón
«Desbloquear», y lo pendiente sigue saliendo. Que el diálogo se cierre con el botón Atrás del sistema queda
[SIN VERIFICAR].
**Sin bloqueo de pantalla.** Ver el §4.3: con ingreso, la app pide la cuenta en cada apertura.

## 5. Preguntas guía

1. ¿Qué clase tiene la acción que agrego? ¿Qué ve la persona sin red, sin servidor y sin sesión?
2. ¿Mi página muestra el motivo que manda el cascarón o inventa uno?
3. ¿Algo de lo que hago con el token podría cruzar el puente?
4. ¿Qué pasa con lo pendiente si la persona cierra sesión? ¿Y si otra persona ingresa en el mismo teléfono?
5. ¿El teléfono tiene bloqueo de pantalla y Android 11 o más? Si no, ¿qué ve la persona?

## 6. Criterios de calidad

**Criterio de esta guía.** La tabla es criterio propio del autor de la guía, derivado de las decisiones de la mesa que
cita el tema; no es una decisión de la mesa. Donde una fila repite una decisión, la decisión es la que rige (ver
«Referencias»).

| Bueno | Pobre |
| --- | --- |
| Distingue «sin red» de «hay red pero el servidor no responde» | Sólo mira `Connectivity` |
| La política la evalúa el cascarón y el puente la hace cumplir | El contenido decide y nadie lo controla |
| El botón bloqueado dice por qué | Un botón gris sin explicación |
| La renovación vive sellada en el Keystore o en memoria | El token en texto plano en la base o en el puente |
| Cerrar sesión borra tokens y clave, conserva pendientes con su dueño | Borrar la base al cerrar sesión |

## 7. Anexo — Plantilla comentada

Declaración de una acción nueva (formato de `PoliticaDeAcciones.Acciones`):

```csharp
new("<area>.<accion>",                 // ¿El id es estable y en el formato de las demás?
    ClaseDeAccion.Encolable,           // ¿Qué pasa sin servidor? SoloLocal / Encolable / SoloEnLinea
    ["<metodo.del.puente>"],           // ¿Todos los métodos que la ejecutan están listados? Si no, el puente no la bloquea
    "<qué hace y por qué esa clase>")  // ¿Un lector entiende el motivo sin abrir otro archivo?
```

## 8. Observaciones

- **Hecho — apartamiento H-1.** Con `BIOMETRIC_STRONG | DEVICE_CREDENTIAL`, enrolar una huella nueva **no** invalida la
  clave: Android sólo invalida por enrolamiento las claves exclusivamente biométricas. La mesa mantuvo P4 (huella,
  rostro, PIN o patrón) y lo dejó como **apartamiento declarado del borrador §4**, avisado al PO (E03 §5 H-1; DISENO
  §3.4 y §12). Se conserva la invalidación al quitar el bloqueo de pantalla.
- **Hecho.** El comentario de
  [`Shell/Auth/CofreDeSesion.cs`](Demo/src/UICascaron.Shell/Auth/CofreDeSesion.cs)
  L128 dice «Una huella nueva invalida la clave (borrador §4)», y la línea siguiente llama a
  `SetInvalidatedByBiometricEnrollment(true)`; según H-1, con `DeviceCredential` esa llamada no produce ese efecto. El
  comentario contradice lo medido.
- **Hecho.** `EnLineaMedida` en un dispositivo, la regresión sin cuenta (R0) en el emulador y todo en un teléfono
  físico: NO VERIFICADOS (E03 §7).
- **Hecho.** La carrera dueño/token se corrigió (token por fila bajo el cerrojo de la identidad) y se ensayó sólo el
  envío normal (E03 §9, «Carrera dueño/token»).
- **Hecho.** El ANR al volver del navegador (H-3) no se repitió en 7 reingresos después de la corrección; su causa no se
  demostró (E03 §9).
- **Interpretación.** Todos los tiempos de la política (5 → 60 s de backoff, 10 s de caché, 5 min para bloquear tras
  segundo plano) son criterio de la demo, no valores de producto (DISENO §2.3).
- **Pendiente.** Dictamen UX 054: propuesta, no implementada en `main`.

## 9. Referencias

- Denniss y Bradley (2017), *RFC 8252: OAuth 2.0 for Native Apps*: https://www.rfc-editor.org/rfc/rfc8252 (consultada el 2026-10-25, N2).
- Sakimura y otros (2015), *RFC 7636: PKCE*: https://www.rfc-editor.org/rfc/rfc7636 (citada a través de N2; el texto propio no se leyó).
- Lodderstedt y otros (2025), *RFC 9700: Best Current Practice for OAuth 2.0 Security*: https://www.rfc-editor.org/rfc/rfc9700.html (§2.4, el *password grant*; §4.14.2, la rotación de la renovación).
- Nottingham y Fielding (2012), *RFC 6585: Additional HTTP Status Codes*, §4 (429): https://www.rfc-editor.org/rfc/rfc6585.html.
- Borrador *OAuth 2.0 for First-Party Applications*: https://datatracker.ietf.org/doc/draft-ietf-oauth-first-party-apps/.
- OWASP, *Application Security Verification Standard 5.0.0*, el capítulo de gestión de sesión: https://asvs.owasp.org/.
- [ADR-0002 — Autenticación por piezas opcionales](Decisiones/ADR-0002-Autenticacion-Por-Piezas.md).
- [DISENO-RED-Y-AUTENTICACION](Demo/DISENO-RED-Y-AUTENTICACION.md); ensayo [E03](https://github.com/hdcm-dev/Lab-Documentos.Documentacion/blob/7803109ae7fe9bc309de652139d5528252aff931/PROMPTs/Concepts/01-Framework-Concept/OUTPUTs/Ensayos/E03-Red-Y-Autenticacion/INFORME.md) y sus [correcciones](https://github.com/hdcm-dev/Lab-Documentos.Documentacion/blob/7803109ae7fe9bc309de652139d5528252aff931/PROMPTs/Concepts/01-Framework-Concept/OUTPUTs/Ensayos/E03-Red-Y-Autenticacion/correcciones.md); dictamen P4, P5 del [folio 035](https://github.com/hdcm-dev/Lab-Documentos.Documentacion/blob/7803109ae7fe9bc309de652139d5528252aff931/PROMPTs/Concepts/01-Framework-Concept/OUTPUTs/Expedientes/0001-Framework-Concept-Maui-Autoactualizable/actuaciones/035-informe-r2-jurado-veredicto.md).
