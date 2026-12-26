---
doc_id: FC-ADR-0002
doc_type: proceso
title: ADR-0002 — Autenticación por piezas opcionales
description: La autenticación de una app de UICascaron se arma con piezas independientes que se eligen al compilar (desbloqueo con la seguridad del sistema operativo, ingreso con cuenta y, como ideas, el manejador de cuentas y la doble autenticación del sistema), y la demo deja de traer un emisor OIDC propio.
status: vigente
origin: ia-generated
confidence: media
owner: UICascaron
last_review: 2026-12-15
audience: [humano, agente]
traces: [FC-DECISIONES, FC-GUIA-LIBRO, FC-ADR-0001, FC-TEM-07]
---

# ADR-0002 — Autenticación por piezas opcionales

**Estado:** aceptado · **Fecha:** 2026-12-15 · 2026-12-26: la primera entrada de la pieza B es con código de alta de un solo uso, con reseteo y revocación por equipo (el PO, 20/12/2026; 07-Red-Y-Autenticacion.md §2.4.1.1); la pieza C sigue pendiente

## Índice

1. [Contexto](#1-contexto)
2. [Decisión](#2-decisión)
3. [Alcance](#3-alcance)
4. [Consecuencias](#4-consecuencias)
5. [Riesgos](#5-riesgos)
6. [Fuentes](#6-fuentes)
7. [Enmienda 1 — El teléfono sin bloqueo de pantalla](#7-enmienda-1--el-teléfono-sin-bloqueo-de-pantalla)

## 1. Contexto

Hoy la autenticación de la demo viene en un solo paquete:

- **La identidad sale de un emisor OIDC o del dispositivo.** `ModoDeSesion` tiene `Dispositivo`, sin emisor, y `Oidc`
  (`Demo/src/UICascaron.Core/Auth/Sesion.cs:8-15`). El emisor se fija al compilar con `-p:FcOidcAutoridad`. Si queda vacío,
  la sesión es por dispositivo (`Demo/src/UICascaron.Shell/UICascaron.Shell.csproj:95`).
- **El ingreso con cuenta canjea la clave en el emisor.** El modo `Formulario` manda usuario y clave al emisor
  (`Sesion.cs:43-50`; el canje está en `Demo/src/UICascaron.Core/Auth/Oidc.cs:97-115`). Ese canje sólo está habilitado
  en el emisor de ensayo (`07-Red-Y-Autenticacion.md:148`). El modo `Navegador` usa code + PKCE en el navegador del
  sistema (RFC 8252).
- **El desbloqueo con la seguridad del teléfono sólo existe con cuenta.** Protege el token de renovación con una clave del
  Keystore en Android, o del Keychain en iOS, sin verificar, atada a la autenticación del dispositivo
  (`Demo/src/UICascaron.Shell/Auth/CofreDeSesion.cs` y su rama `Platforms/iOS/Auth/CofreDeSesion.cs`). En modo
  `Dispositivo` no se ofrece: la sesión por dispositivo nace con `DesbloqueoLocal.NoDisponible` (`Sesion.cs:84-85`).
- **El emisor de ensayo es un servidor de identidad completo** en un contenedor (`Demo/infra/keycloak/`), con su realm de
  demostración.

El dueño del producto pidió el 12/12/2026 separar estas piezas. Una app de relevamiento de campo puede necesitar que
nadie abra la app sin el PIN o la huella del teléfono, aunque no haya cuentas. Otra puede necesitar un ingreso sencillo
contra la API de su propio servidor, sin un servidor de identidad aparte. Y el servidor de identidad completo es pesado
para la demo y no tiene que ver con el sistema operativo: se pidió dejarlo como teoría.

## 2. Decisión

La autenticación de una app de UICascaron se arma con piezas **independientes**, que se eligen al compilar el contenedor
nativo. Cada una se puede usar sin las otras.

| Pieza | Valores | Qué hace | Estado |
|---|---|---|---|
| **A. Desbloqueo con la seguridad del sistema operativo** | `Ninguno` (por defecto) · `Sistema` | Pide la huella, el rostro, el PIN o el patrón del teléfono para abrir la app. **Anda con cuenta o sin ella.** Sin cuenta es una **puerta**: mientras está bloqueada, el contenedor tapa el contenido y rechaza los métodos de datos del puente, lecturas incluidas. Lo guardado queda con la protección del sistema operativo y no se cifra con esta clave. Con cuenta, además protege el token de renovación, como hoy | Se implementa |
| **B. Ingreso con cuenta** | `Ninguno` (por defecto) · `Api` · `Oidc` | `Ninguno` es la sesión por dispositivo de hoy. `Api` es un ingreso sencillo: un formulario propio con usuario y clave contra la API del producto, que devuelve su propio token de sesión, con vencimiento y renovación, y un identificador estable del usuario. `Oidc` es code + PKCE en el navegador del sistema contra cualquier emisor que cumpla OpenID Connect | `Ninguno` y `Api` se implementan. `Oidc` compila y queda sin verificar en la demo: la teoría está en el capítulo 07 |
| **C. Manejador de cuentas del sistema operativo** | — | Las cuentas y las llaves de acceso (*passkeys*) que guarda el teléfono: Credential Manager en Android y AuthenticationServices en iOS | Idea. No se implementa. iOS no se puede probar |
| **D. Doble autenticación del sistema** | — | Un segundo factor, o un autenticador que ya vale por dos, como la llave de acceso con verificación del usuario, con los mecanismos propios de cada plataforma | Propuesta teórica en el capítulo 07 |

**Reglas que acompañan la decisión:**

- **Con `Sistema`, el desbloqueo es obligatorio.** Se activa en el primer arranque, sin «Ahora no». La regla de hoy no
  cambia: Android 11 o más nuevo y bloqueo de pantalla configurado (`ReglaDelDesbloqueo`, `Sesion.cs:171-185`). Lo que
  cambia es qué pasa si el teléfono no la cumple: la app no abre y dice el motivo. Una app que tiene que andar en
  teléfonos más viejos no usa la pieza A. **Enmendado (§7):** si la app tiene ingreso con cuenta (`Api` u `Oidc`), un
  teléfono sin bloqueo de pantalla no la deja cerrada: se ingresa con la cuenta en cada apertura. Sin ingreso, sigue
  sin abrir.
- **Sin cuenta, lo pendiente sigue saliendo con la app bloqueada.** El envío del outbox no muestra datos, y en el campo no
  se pierde nada por bloquear el teléfono. Con cuenta sigue la regla de hoy: una fila sale con la sesión en `Activa`
  (`Sesion.cs:205-206`).
- **No hay canje de clave contra un emisor OIDC.** El RFC 9700 §2.4 prohíbe el *password grant* («MUST NOT be used»).
  El canje con clave que hoy está en `Oidc.cs:97-115` sale. El ingreso `Api` habla con la API del producto, que es la
  dueña de sus cuentas.
- **El token de `Api` y su renovación no cruzan el puente**, igual que hoy el refresh (`Sesion.cs:3-4`). La clave cruza
  una sola vez, en `auth.signInWithPassword`.
- **El dueño de lo pendiente sigue las reglas de hoy.** Sin cuenta, es el dispositivo. Con cuenta, es el identificador
  estable del usuario que devuelve la API o el emisor. Cerrar o vencer la sesión no borra lo pendiente
  (`PropiedadDelOutbox`, `Sesion.cs:187-207`).
- **Los valores por defecto son los mínimos:** sin desbloqueo y sin cuenta. Una app suma piezas cuando las necesita.

## 3. Alcance

| Qué | Cambia | Dónde |
|---|---|---|
| Propiedades de compilación | `FcDesbloqueo` (pieza A) y `FcIngreso` (pieza B). `Oidc` sigue tomando `FcOidcAutoridad` y `FcOidcClienteId`. `Api` toma la URL de la API del producto, que la implementación nombra o resuelve con `FcReceptorUrl`. **Migración:** si llega `FcOidcAutoridad` o `FcModoDeIngreso` sin `FcIngreso`, la compilación falla y dice el reemplazo, al menos durante una versión | `UICascaron.Shell.csproj:93-143`, `ConfiguracionDelCascaron.cs:18-26`, `Demo/scripts/guion.sh` (`:62-63`, `:264`, `:276-277`, `:330`) y la plantilla |
| La puerta sin cuenta | La sesión por dispositivo puede tener `DesbloqueoLocal.Activado`. Con `Sistema` pasa por `Disponible` sólo hasta activarse en el primer arranque, y no se puede rechazar. El contenedor tapa el contenido y el despachador del puente rechaza los métodos de datos mientras está bloqueada | `Sesion.cs`, `CofreDeSesion.cs` (Android e iOS), `SesionDelUsuario.cs`, `DespachadorDelPuente.cs`, `PoliticaDeAcciones.cs` (`:256-259`, `:272`) y `PresentadorDeSesion.cs`, que hoy muestra las pantallas XAML sólo con `Oidc` |
| El ingreso `Api` | Un contrato mínimo entre el contenedor nativo y la API del producto: pedir el token, renovarlo, cerrarlo y devolver el identificador del usuario. Se fija al implementarlo. Reusa `auth.signInWithPassword` y el modo de ingreso «formulario» | Core, `SesionDelUsuario.cs`, `ManejadorDeSesion.cs`, `SincronizadorDelOutbox.cs`, `IdentidadDelDispositivo.cs` y el receptor didáctico (`AutenticacionDelReceptor.cs`), que es una herramienta publicada: sus opciones nuevas son API pública |
| El Kit del contenido | Su puerta aprende el estado bloqueado sin cuenta y el ingreso `Api`. Es un paquete publicado | `Content.Kit/Auth/PuertaDeSesion.razor:41` y `SesionDelContenido.cs:43` |
| Las pantallas XAML (`FcPantallasDeSesion=Cascaron`) | `IngresoPage` suma usuario y clave para `Api`. `PresentadorDeSesion` muestra el desbloqueo también sin cuenta | `IngresoPage.xaml`, `PresentadorDeSesion.cs` y `ConfiguracionDelCascaron.cs:54` |
| El puente | `auth.session` sube de **versión mayor**: hay valores y estados nuevos que un contenido viejo no sabe leer. Los enums del puente son estrictos (`Contracts/JsonDelContrato.cs:24`), y la sesión por dispositivo bloqueada es un estado nuevo que la puerta vieja deja pasar. **Con cualquier pieza nueva activa, el contenedor no activa un paquete de contenido que no declare `auth.session` 2.0.0 o más en `requires`**: sigue con el contenido anterior que sí la declare o, si no hay ninguno, muestra su pantalla propia con el motivo. Con `Sistema`, además, el contenedor tapa el contenido él mismo mientras está bloqueado | `Contracts/contrato.json`, `TablaDeMetodos.cs`, `CatalogoDeCapacidades.cs:44-49`, `ContratoDelPuente.cs` y `Core/Update/PredicadoDeCompatibilidad.cs`, que hoy ignora lo opcional |
| El emisor de ensayo | Sale de la demo: `Demo/infra/keycloak/` y el canje con clave. La validación OIDC del receptor didáctico (`--oidc-emisor` y JwtBearer, `AutenticacionDelReceptor.cs:9-40`) queda, sin verificar, como `Oidc` | La demo y el capítulo 07, que conserva OIDC como teoría con sus RFC |
| Pruebas | Las que fijan que `Dispositivo` siempre está abierta y las del canje con clave cambian con la decisión | `EvaluadorDeAccionesTests.cs:33-35`, `FlujoOidcTests.cs:72-80`, `SinTokensEnElPuenteTests.cs:36`, `PropiedadDelOutboxTests.cs`, el puente simulado (`?sesion=`, `?ingreso=`) y `recorrido.mjs` |
| Documentos | Se actualizan en el PR que implementa cada pieza, no después. Al tocar el capítulo 07, en el mismo PR se re-apuntan sus citas por línea en el libro | `07-Red-Y-Autenticacion.md`, `Demo/README.md`, `Demo/DISENO-RED-Y-AUTENTICACION.md` y el libro |
| Las piezas C y D | Sólo texto | Capítulo 07 |

**Nota de implementación.** El puente subió de mayor, a 2.0.0, y no sólo `auth.session`: la regla P7 del clasificador
de cambios dice que si una entrada del catálogo cambia de mayor, cambia de mayor el puente. Si no, el contenido publicado
que pide `auth.session <2.0.0` dejaría de encontrarla y se abriría sin puerta. La limitación del cofre con la rotación
(con `Api` y el desbloqueo con cuenta, la renovación sellada quedaría vieja cuando la API la rota) pasa a la pieza A: hasta
entonces, con `Api` el desbloqueo con cuenta no se ofrece.

**Nota de implementación de la pieza A.** El cofre de dos claves resuelve esa limitación: una clave de datos sellada por
la clave del sistema cifra la renovación, y cada rotación se vuelve a cifrar sin diálogo. Con `Api` + `Sistema` el
desbloqueo anda. Puente 2.1.0 y `auth.session` 2.1.0. Dos apartamientos y una observación:

- **Apartamiento 1: con cuenta, el cofre se activa al primer ingreso.** Antes del ingreso no hay qué proteger: no hay
  renovación ni identidad. Sin cuenta, se activa en el primer arranque, como dice la tabla.
- **Apartamiento 2: con `Sistema` se informa `activado` desde el arranque.** La tabla dice que la puerta sin cuenta pasa
  por `Disponible` hasta activarse; la implementación no informa nunca `disponible`, porque el desbloqueo es obligatorio
  y no hay nada que el contenido pueda ofrecer ni rechazar.
- **Observación, para revisar:** la clave del cofre en Android sigue con `SetInvalidatedByBiometricEnrollment(true)`, y
  §5 dice que enrolar una huella nueva no la invalida. Con `DEVICE_CREDENTIAL` permitido, Android sólo invalida por
  enrolamiento las claves exclusivamente biométricas; falta medirlo en un teléfono y decidir si se saca la marca o se
  corrige §5.

No cambia la política de acciones por estado de red. Sí cambia lo que depende de la sesión: la entrada abierta de
`Dispositivo` pasa a depender de la puerta.

## 4. Consecuencias

- Una app sin cuentas puede pedir la seguridad del teléfono para abrirse. Es lo que pedía el relevamiento de campo.
- Una app que ya tiene usuarios en su servidor entra con ellos, sin montar un servidor de identidad.
- **Con `Api` y sin desbloqueo, el token vive en memoria.** Después de un arranque en frío hace falta red para entrar,
  porque ingresar es una acción que necesita servidor. Una app que trabaja sin red combina `Api` con `Sistema`, que
  guarda la renovación en el cofre.
- La demo deja de depender de un contenedor de identidad para probar el ingreso. El receptor didáctico atiende también
  el ingreso `Api`.
- Un contenedor nuevo que usa las piezas nuevas no activa un contenido viejo: sigue con el último contenido que declara
  `auth.session` 2.0.0, o muestra su pantalla propia con el motivo. Así ningún contenido viejo se ve sin la puerta.

## 5. Riesgos

- **El token propio de la API.** La API del producto tiene que emitirlo, vencerlo, revocarlo y limitar los intentos de
  clave. Las razones del RFC 9700 §2.4 también valen para este formulario: la clave pasa por el cliente y no admite
  doble factor. Para producción, el capítulo 07 recomienda el borrador *OAuth 2.0 for First-Party Applications* o el
  modo `Oidc` con doble factor. El framework fija el contrato del lado del teléfono, pero no puede asegurar el servidor.
  El receptor didáctico que emite tokens no es una referencia para producción. Referencia general: OWASP ASVS 5.0.0,
  el capítulo de gestión de sesión.
- **La puerta sin cuenta no identifica a la persona.** Protege el teléfono perdido o prestado, no dice quién cargó un
  dato. Si eso importa, la app suma el ingreso con cuenta.
- **La clave se invalida si se quita el bloqueo de pantalla o si se restaura una copia en otro teléfono.** Enrolar una
  huella nueva no la invalida (capítulo 07, §8). Como la puerta no cifra los datos, la salida es volver a configurar el
  desbloqueo después de autenticar con el sistema, sin tocar lo pendiente. Con `Sistema`, la base de la app queda fuera
  de la copia de seguridad del sistema (`AndroidManifest.xml:11` hoy la permite), para que una copia restaurada en otro
  teléfono no abra los datos con el PIN de ese teléfono.
- **Cambiar `FcIngreso` en una app ya instalada cambia el dueño de lo pendiente.** Las filas viejas esperarían a un dueño
  que no vuelve (`IdentidadDelDispositivo.cs:6-9`). Antes de cambiar se envía lo pendiente, o la implementación define
  una reasignación explícita.
- **iOS no se puede probar** en el entorno del proyecto. La pieza A tiene rama iOS por diseño y queda sin verificar, como
  hoy.

## 6. Fuentes

- [RFC 8252](https://www.rfc-editor.org/rfc/rfc8252.html), *OAuth 2.0 for Native Apps*: code + PKCE en el navegador del sistema.
- [RFC 9700](https://www.rfc-editor.org/rfc/rfc9700.html#section-2.4), *Best Current Practice for OAuth 2.0 Security*, §2.4:
  «The resource owner password credentials grant [RFC6749] MUST NOT be used.»
- [OWASP ASVS 5.0.0](https://asvs.owasp.org/), el capítulo de gestión de sesión.
- Android: `KeyGenParameterSpec.Builder.setUserAuthenticationParameters` (API 30), `BiometricPrompt` y Credential Manager.
- Apple: LocalAuthentication, el Keychain con control de acceso y AuthenticationServices (llaves de acceso).
- [`07-Red-Y-Autenticacion.md`](../07-Red-Y-Autenticacion.md) y [`Demo/DISENO-RED-Y-AUTENTICACION.md`](../Demo/DISENO-RED-Y-AUTENTICACION.md).

## 7. Enmienda 1 — El teléfono sin bloqueo de pantalla

**Qué cambia.** El §2 decía que, con `-p:FcDesbloqueo=Sistema`, un teléfono sin bloqueo de pantalla (sin PIN, patrón,
contraseña ni huella) deja la app sin abrir. Eso sigue valiendo sólo sin ingreso con cuenta. Con ingreso, la cuenta
reemplaza a la seguridad del teléfono.

**Por qué.** La clave del sistema que sella el cofre está atada a la autenticación del usuario, y Android no la deja
crear ni usar sin bloqueo de pantalla. La [documentación de `KeyGenParameterSpec.Builder#setUserAuthenticationRequired`](https://developer.android.com/reference/android/security/keystore/KeyGenParameterSpec.Builder#setUserAuthenticationRequired(boolean))
dice: «The key can only be generated if secure lock screen is set up» y «The key will become *irreversibly
invalidated* once the secure lock screen is disabled». Una persona que quita el PIN no tiene cómo volver a abrir la app
con la seguridad del teléfono; si la app tiene ingreso, sí tiene cómo probar quién es: su usuario y su clave.

**La regla** (`SinCredencialDelDispositivo.Entrada`, en `Core/Auth/PuertaDelDesbloqueo.cs`):

| Pieza de desbloqueo | Bloqueo de pantalla | Ingreso | Entrada |
|---|---|---|---|
| `Ninguno` | cualquiera | cualquiera | sin puerta, como antes |
| `Sistema` | sí | cualquiera | el desbloqueo del sistema; con cuenta, la sesión se restaura en un arranque en frío |
| `Sistema` | no | `Api` u `Oidc` | el ingreso con la cuenta en cada apertura |
| `Sistema` | no | `Ninguno` | la app no abre y dice el motivo |

**Lo que se guarda.** Sólo con el desbloqueo del sistema se guarda la renovación, cifrada en el cofre, y por eso sólo
ahí la sesión sobrevive a la muerte del proceso (un cierre forzado o la falta de memoria con la cámara abierta). Sin
bloqueo de pantalla no se guarda nada atado a la autenticación del usuario: la renovación queda en memoria, y lo
sellado que haya quedado se borra, porque ya no se puede abrir. Lo pendiente del outbox no se toca: queda con su dueño
y sale cuando la misma cuenta vuelve a ingresar.

**Si el bloqueo se quita con la app abierta.** Con cuenta, el próximo desbloqueo encuentra la clave invalidada: la
sesión pasa a `SinCuenta`, el motivo lo explica y la pantalla de ingreso queda al frente. Sin cuenta, la app pasa a su
pantalla terminal con el motivo, como antes.

**Si el bloqueo vuelve.** El arranque siguiente vuelve a la regla del §2: el primer ingreso configura el cofre y, desde
ahí, la sesión se restaura con el desbloqueo.
