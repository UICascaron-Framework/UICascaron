# Acciones sin red

Cada acción del negocio tiene una **clase** que dice qué pasa sin red. La declara el contenedor nativo de tu app y la evalúa el framework: el contenido sólo muestra lo que el contenedor decidió.

| Clase | Sin servidor | Ejemplo |
|---|---|---|
| `SoloLocal` | Se hace igual | Guardar una nota en el teléfono |
| `Encolable` | Se guarda y se envía cuando vuelve la red | Registrar una encuesta |
| `EncolableConDatosVigentes` | Como Encolable, si los datos de referencia que usa (el plan del día) se bajaron hace menos de un plazo; si vencieron, se bloquea | Dar de alta un acta según el plan |
| `SoloEnLinea` | Se bloquea con motivo | Dar de alta algo que el servidor tiene que validar ya |
| `SoloWiFi` | Se bloquea también con datos móviles | Subir algo pesado |

Además, una acción puede pedir **el outbox vacío**: el «terminé la jornada» sólo cuando ya se envió todo.

## 1. Declararlas (contenedor nativo)

`src/<App>.Shell/Hosting/AccionesDeLaApp.cs`:

```csharp
public static AccionesDeLaApp Declarar() => new(
[
    new("actas.alta", ClaseDeAccion.SoloEnLinea, [], "Dar de alta un acta."),
    new("actas.altaConPlan", ClaseDeAccion.EncolableConDatosVigentes, [], "Alta según el plan del día.",
        new RequisitosDeAccion([new VigenciaRequerida("plan", TimeSpan.FromHours(12))])),
    new("jornada.terminar", ClaseDeAccion.SoloEnLinea, [], "Terminé la jornada.",
        new RequisitosDeAccion(OutboxVacio: true))
]);
```

## 2. El botón (contenido)

`BotonDeAccion` se deshabilita solo y muestra el motivo («Sin conexión», «Queda 1 envío pendiente»…):

```razor
<BotonDeAccion Accion="actas.alta" Texto="Dar de alta" OnClick="AltaAsync" />
```

## 3. Ejecutarla

```csharp
var r = await Puente.EjecutarAccionAsync("actas.altaConPlan", "actas", idDelActa, new { dominio = "AB123CD" });
if (r.Encolada) mensaje = "Guardada: se envía cuando haya conexión.";
else if (r.Aceptada) mensaje = "Dada de alta.";
else mensaje = r.Motivo;   // por ejemplo, el servidor la rechazó
```

Aunque el botón estuviera habilitado por error, el contenedor vuelve a evaluar la acción y la rechaza si no corresponde: es un **doble cerrojo**.

Para reintentar una `SoloEnLinea` que no se pudo confirmar, pasá la misma `clave` (`r.ClaveIdempotencia`): el servidor no la duplica.

## 4. Datos de referencia

```csharp
var r = await Puente.ActualizarReferenciaAsync("plan");     // con red: baja el plan y lo guarda con su versión y hora
var plan = await Puente.ObtenerReferenciaAsync("plan");     // lo que hay en el teléfono
```

Lo que envía una acción lleva las versiones de los datos que declara (`{ plan: 3 }`): el servidor decide con eso si la acepta.

## 5. «Sin conexión: sólo consulta»

Pasale al cartel las acciones de escritura de la pantalla; aparece cuando **todas** quedaron bloqueadas:

```razor
<CartelSoloConsulta Acciones="@(new[] { "actas.alta", "actas.altaConPlan", "jornada.terminar" })" />
```

Consultar (leer documentos) no es una acción: nunca se bloquea.
