# Captura de fallas

Desde la 0.6.0 (puente 2.4.0), la app anota sus fallas en el teléfono y avisa, una vez, si la última vez se cerró mal.
Nada sale del teléfono todavía: el envío a un servidor es un puerto (`IPuertoDeReporte`) sin implementación.

## Qué se anota

| Origen | Dónde se captura |
| --- | --- |
| Excepción no manejada de .NET | `AppDomain.UnhandledException` |
| Tarea que falló y nadie miró | `TaskScheduler.UnobservedTaskException` |
| Excepción de Android | `AndroidEnvironment.UnhandledExceptionRaiser` |
| Error de la bitácora | `Bitacora.Error`, por un gancho |
| Falla de una pantalla del contenido | `LimiteDePantalla`, por `diagnostics.reportFault` |
| Cierre anterior anormal (Android 11 o posterior) | `ApplicationExitInfo`, al arrancar |

El registro es JSONL en archivos propios, fuera de la base: 256 KiB por archivo y dos archivos rotados. Al lado hay una
cola local de reportes con su estado. Todo se ve en **Diagnóstico → Fallas** (menú ⋮).

## El cierre anterior

Al arrancar, el cascarón le pregunta al sistema por qué terminó el proceso anterior y lo clasifica:

| Clase | Qué fue |
| --- | --- |
| Bajo memoria | El sistema la cerró porque le faltaba memoria |
| Falla nativa | Falló código nativo (una señal del proceso) |
| ANR | La app dejó de responder y el sistema la cerró |
| Falla administrada | Una excepción de .NET o de Java que nadie atrapó |
| Otro | Un código que no se conoce, o una señal que no se puede distinguir |

El contenido lo lee con `diagnostics.lastExit` y lo muestra **una sola vez**. Antes de Android 11 no hay cierre que
informar.

## En el contenido

Dos componentes del Kit (`UICascaron.Content.Kit`):

- **`LimiteDePantalla`**: un límite de error alrededor de cada pantalla. Si una pantalla falla, en su lugar queda un
  texto y «Volver a Inicio»; la barra, el menú y las otras pantallas siguen. La falla va al registro del cascarón con
  el nombre de la pantalla; con un cascarón de puente anterior a 2.4 (`BridgeSession.PuedeInformarFallas` en falso),
  queda sólo en la consola.

  ```razor
  <PuertaDeSesion ConBarraDeSesion="@EsInicio"><LimiteDePantalla>@Body</LimiteDePantalla></PuertaDeSesion>
  ```

- **`AvisoDeCierreAnterior`**: la banda «La app se cerró la última vez: …». Va en Inicio.

  ```razor
  <AvisoDeCierreAnterior />
  ```

Para probarlo en el navegador, el puente simulado acepta `?cierre=` (la banda) y la página `/falla-adrede` falla
sólo en la variante defectuosa de la demo.

## Si la app se cierra

Si tu app se cierra sola, abrí **Diagnóstico → Fallas**, anotá la clase y el texto y abrí una falla como dice
[Fallas y dudas](Fallas-y-dudas): la versión de los paquetes, la del cascarón y la del puente.

Ver también: [Componente de foto](Componente-de-foto) (la cámara es el caso más común de muerte por memoria).
