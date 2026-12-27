---
doc_id: FC-ADR-0004
doc_type: proceso
title: ADR-0004 — Sincronización resiliente y paquete completo
description: La bandeja de una app de UICascaron sigue enviando con la app cerrada (con cuenta, con una credencial del teléfono que sólo sube y el administrador revoca), la sincronización sube y baja con un comprobante en la hora del servidor, un registro cuenta sólo cuando el servidor lo tiene completo y los adjuntos grandes suben con topes medidos y, después, por partes. Cada capacidad es una pieza que configura el administrador.
status: vigente
origin: ia-generated
confidence: media
owner: UICascaron
last_review: 2026-12-23
audience: [humano, agente]
traces: [FC-DECISIONES, FC-ADR-0002, FC-TEM-07]
---

# ADR-0004 — Sincronización resiliente y paquete completo

**Estado:** aceptado · **Fecha:** 2026-12-21

> Sale del expediente 0003 del repositorio de documentación `UICascaron.Documentacion`: el detalle está en su `Propuesta.md`, las fuentes en su `Informe.md` y cada respuesta, con quién la decidió, en su `Respuestas.md`. El PO contestó las 14 K3 el 2026-12-21 y las 12 K2 rigen desde ese día.

## Índice

1. [Contexto](#1-contexto)
2. [Decisión](#2-decisión)
3. [Reglas](#3-reglas)
4. [Consecuencias](#4-consecuencias)
5. [Riesgos](#5-riesgos)
6. [Las K3 resueltas](#6-las-k3-resueltas)
7. [Fuentes](#7-fuentes)

Palabras:

- **K2:** una decisión técnica de la mesa, con aviso al PO y plazo para objetar. **K3:** una pregunta que decide el PO.
- **Dueño de una fila:** la identidad con que se creó: el usuario de la cuenta o, en el modo `Dispositivo`, el teléfono.
- **Modo `Dispositivo`:** el modo sin cuenta, en el que el servidor sabe qué teléfono envía pero no qué persona.
- **Administrador:** quien configura cada app desde el panel. «Configurable por el administrador» quiere decir que se enciende, se apaga o se ajusta por app, sin tocar el código.
- **Credencial del teléfono:** una credencial propia del teléfono, distinta del token de la persona, que sólo sirve para subir a la bandeja (no lee datos ni entra al panel) y que el administrador puede revocar.
- **Trayecto** y **RelevamientoVial:** las dos apps de ejemplo del framework: la encuesta de movilidad y el relevamiento del agente que viaja en el auto.

## 1. Contexto

- **La bandeja corre sólo con la app viva** (`Demo/src/UICascaron.Shell/Sync/SincronizadorDelOutbox.cs:92`, `:105-119`). Con cuenta, el token de renovación vive en memoria o sellado con la huella (`Demo/src/UICascaron.Shell/Auth/SesionDelUsuario.cs:17-20`; ADR-0002): un trabajo de fondo sin pantalla no puede enviar con él.
- **El receptor acepta la respuesta antes que sus fotos** y la lista como aceptada; no hay manifiesto ni estado incompleto (`Demo/tools/UICascaron.Receptor/RecepcionDeRespuestas.cs:96-98`, `:121-129`). El teléfono borra cada foto al ser aceptada (`Demo/src/UICascaron.Core/Fotos/AlmacenDeFotos.cs:124-130`): si el servidor la pierde, no hay con qué reponerla.
- **Una fila de una versión retirada va a carta muerta** con la fecha de llegada (`RecepcionDeRespuestas.cs:157-158`): un dato válido se pierde por llegar tarde.
- **La hora del teléfono decide** el vencimiento de la sesión (`Demo/src/UICascaron.Core/Auth/Oidc.cs:131-135`; `SesionDelUsuario.cs:284`) y el comprobante.
- **Un tope de 20 s igual para JSON y fotos** (`Demo/src/UICascaron.Shell/Sync/ClienteDelReceptor.cs:41`): en red lenta una foto grande puede no terminar nunca.
- El PO pidió sincronización manual siempre y automática configurable, un comprobante «Datos sincronizados» que diga lo que subió y lo que bajó, y que no queden datos de un formulario sin sus imágenes. Al contestar las K3 fijó el criterio que ordena todas las capacidades: cada una es una pieza que configura el administrador (regla 10).

## 2. Decisión

| Capacidad | Qué hace | Primera versión | Estado |
|---|---|---|---|
| **Bandeja con la app cerrada** | Un solo trabajo de fondo de WorkManager con condición de red. En `Dispositivo` envía; con cuenta envía con la credencial del teléfono; con la pieza apagada, la credencial revocada o la sesión vencida, cuenta lo pendiente y avisa | Sí, con cuenta incluida: la credencial del teléfono sólo sube y el administrador la revoca. Aviso y permiso de notificaciones comprobado | K3 1, 4 y 5 resueltas: configurable por app; encendida con cualquier red en RelevamientoVial y apagada en Trayecto; sesión sin señal de 180 días sin uso en la demo. K2-6, K2-10 |
| **Sincronización con comprobante** | `sync.run`, `sync.status`, `sync.setAutomatic`, evento `sync.changed`; sube y baja; comprobante en la hora del servidor | Sí | K3 2, 10, 11 y 13 resueltas: automática encendida («sólo con wifi» sugerido en Trayecto, cualquier red en RelevamientoVial); RelevamientoVial baja el plan solo y Trayecto a mano con aviso; umbrales configurables. K2-3, K2-5, K2-11 |
| **Paquete completo** | Manifiesto con id, tipo, bytes y SHA-256; estados del servidor `Incompleto`, `Completo`, `VersionRetirada`, `CartaMuerta`; `Enviada` con el `Completo` | Sí, porque el audio llega en la primera versión | K3 3, 6, 7, 9, 12 y 14 resueltas. K2-1, K2-2, K2-7, K2-8, K2-9 |
| **Subida reanudable** | Por partes, debajo del PUT del adjunto | Antes: topes separados, vigía de «sin avance» y contador de intentos. La reanudable, para el video de la segunda versión | K3 8 resuelta: el audio lleva un tope de duración que permita subirlo entero, con la cifra que mida la prueba del expediente. K2-4, K2-12 |

El puente pasa de 2.4.0 a 2.5.0, **cambio menor**: métodos nuevos (`sync.*`, `notifications.status`, `notifications.request`), la capacidad `notifications.local` 1.0.0 con `POST_NOTIFICATIONS`, y campos opcionales en `outbox.status`, `outbox.changed` y `EstadoDeEnvio` (`otrosDuenos`, `segundoPlano: "envia" | "avisa" | "apagado"`, `adjuntos`, el estado `enRevision`). `EstadoDeEnvio` todavía es propuesta del capítulo 02 §2.8; el valor nuevo entra antes de implementarlo.

La credencial del teléfono se usa sólo si la pieza de la bandeja con la app cerrada está encendida y la app tiene cuenta. El contenedor, el receptor y el panel suman emitirla, guardarla y revocarla.

**K2-6 implementada (puente 2.7.0):** el trabajo de fondo de la bandeja corre en la demo con `JobScheduler` (sin WorkManager, para no sumar una dependencia), la clave `sync.segundoPlano` y `notifications.local` 1.0.0; con cuenta avisa hasta que la credencial del teléfono esté emitida. Con la pieza apagada el trabajo no envía, pero sigue programado mientras haya pendientes y avisa «hay N pendientes: abrí la app»; lo pendiente sale con la app abierta. Con cuenta sube con la credencial del teléfono («Authorization: Equipo …»); si el receptor la rechaza (401 o 403), se olvida, la fila queda pendiente sin ir a carta muerta (K2-7) y el trabajo avisa.

## 3. Reglas

1. Un registro cuenta sólo cuando el servidor tiene sus datos y todos sus adjuntos con los bytes y la huella del manifiesto. Lo deduce el servidor, nunca una marca del cliente.
2. Un adjunto aceptado se borra del teléfono recién con el `Completo` del servidor; la marca `.ok` sigue evitando la resubida.
3. El contenedor manda cada fila tal como se guardó, sin pasarla por el contenido nuevo, y conserva toda definición con filas pendientes.
4. Una falla de red reintenta sin límite y nunca manda una fila a carta muerta; sólo un rechazo del receptor lo hace.
5. Comprobante, panel y vencimiento de la sesión usan la hora del servidor, con el desfase del encabezado `Date`. El reloj nunca bloquea la captura.
6. Ningún aviso depende sólo de una notificación: sin el permiso, la app y Diagnóstico muestran «sin avisos».
7. La bandeja no usa un servicio `dataSync` ni pide la exención de batería.
8. «Sólo lo `Completo` cuenta» entra como campo nuevo o versión nueva de `GET /respuestas`; `aceptadas` no cambia de sentido.
9. Las cifras de los topes, del desfase y del reintento tras un cambio de red se miden en la prueba del expediente (escenarios E3, E5 y E6, en un teléfono real) antes de fijarlas.
10. Cada capacidad es una pieza que se enciende o se apaga, la configura el administrador por app y se documenta con qué problema resuelve, cómo se activa, qué cuesta (batería, datos, espacio, seguridad) y qué pasa si se descarta.

## 4. Consecuencias

- Una foto o un audio que el servidor perdió se repone desde el teléfono, a cambio de espacio: la app avisa con un umbral y nunca borra lo pendiente.
- La persona ve «recibida, en revisión» en lugar de perder una encuesta de una versión retirada, y el administrador ve los incompletos con lo que les falta.
- Con cuenta, la app cerrada envía con la credencial del teléfono si el administrador encendió la pieza; si está apagada, la credencial se revocó o la sesión venció, avisa «hay N pendientes: abrí la app». El trabajo de fondo mejora la entrega pero no la garantiza (Doze, App Standby).
- Cada app trae sus valores iniciales y el administrador los cambia sin tocar el código: RelevamientoVial envía y baja solo con cualquier red; Trayecto envía con wifi sugerido y baja a mano.
- El receptor didáctico suma estados, manifiesto y `{estado, faltan}`: es API pública y se versiona.

## 5. Riesgos

- **El paso a `Completo` con varias instancias del receptor** no está diseñado ni tiene dueño.
- **Cómo obtiene un trabajo de WorkManager los servicios de MAUI sin pantalla** está `[SIN VERIFICAR]`; iOS no se miró.
- **El protocolo de la subida reanudable** está `[SIN VERIFICAR]`.
- **La credencial del teléfono entra en la primera versión:** quien robe el teléfono puede subir con esa cuenta. Se mitiga porque sólo sube (no lee datos ni entra al panel) y el administrador la revoca. Su emisión, su guarda y su revocación todavía no están diseñadas ni estimadas.

## 6. Las K3 resueltas

1. **Envío con la app cerrada, con cuenta:** configurable por app; con cuenta en la primera versión, con la credencial del teléfono que sólo sube y el administrador revoca; encendido en RelevamientoVial y apagado en Trayecto.
2. **Envío automático por defecto:** encendido, «sólo con wifi» sugerido y sin «sólo datos» en Trayecto; en RelevamientoVial, con cualquier red; configurable.
3. **Versión retirada:** entra marcada «versión retirada», no cuenta hasta que decide el administrador y la persona ve «recibida, en revisión».
4. **Teléfono compartido:** varios usuarios, cada uno con sus registros; el comprobante avisa los pendientes de otros y al cerrar sesión ofrece «enviar ahora».
5. **Días sin señal sin volver a ingresar:** los fija cada app, con aviso antes de vencer y al vencer; 180 días sin uso en la demo.
6. **Quién tomó el dato en `Dispositivo`:** va como dato del registro, sin dar permisos: el encuestador dado de alta en Trayecto y el agente en RelevamientoVial.
7. **Teléfono sin espacio:** aviso en un umbral, nunca se borra lo pendiente y primero se frenan las capturas periódicas; antes se mide cuánto ocupa una jornada.
8. **Duración máxima del audio:** un tope que permita subirlo entero, con la cifra que mida la prueba; la subida reanudable, para el video.
9. **Cuánto se guarda lo ya enviado:** hasta el `Completo` del servidor, más los días que fije cada app.
10. **Cómo bajan los cambios del servidor:** RelevamientoVial se iguala solo al plan; Trayecto, a mano con aviso; configurable por app.
11. **Aviso de atraso en rojo:** lo fija el administrador con la hora del servidor; cada app trae un valor inicial.
12. **Registro incompleto en el panel:** marcado para el administrador, fuera de totales y exportes.
13. **Teléfono «trabado»:** desde su último contacto; la cifra se fija con el uso y es configurable.
14. **Cerrar un registro al que le falta un adjunto:** sí, con motivo y firma, distinto de un completo.

## 7. Fuentes

Del repositorio de documentación `UICascaron.Documentacion`:

- `Expedientes/0003-Sincronizacion-Resiliente/Propuesta.md`: las capacidades, su contrato y las K2-1 a K2-12 (§5).
- `Expedientes/0003-Sincronizacion-Resiliente/Informe.md`: lo encontrado, cada afirmación con su fuente verificada.
- `Expedientes/0003-Sincronizacion-Resiliente/Respuestas.md`: las 14 K3, quién decidió cada una, y que las K2 rigen desde el 2026-12-21.
- `Mis-Devoluciones/0005-Informe-Pendientes-UICascaron/Devolucion-Pendientes-UICascaron.md`: el criterio de piezas (§4), las respuestas a las K3 (§5) y las K2 aprobadas (§6).
