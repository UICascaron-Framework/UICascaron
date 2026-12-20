# Componente de foto

`CampoDeFotos` (en `UICascaron.Content.Kit`, desde la 0.6.0) es el campo para sacar una o varias fotos con la cámara
del teléfono, con vista previa y sin perder lo hecho si el sistema cierra la app con la cámara abierta.

## Qué hace

1. «Agregar foto» guarda el borrador y abre la cámara del sistema (`camera.capture`).
2. Al volver, muestra la **vista previa**: «Aceptar» la suma a la tira de miniaturas; «Repetir» la descarta y abre la
   cámara de nuevo.
3. La tira tiene un **tope** declarado. Lleno, «Agregar foto» queda deshabilitado y el campo dice por qué.
4. Cada miniatura se puede quitar; la foto que no se adjuntó se borra del teléfono (`camera.discard`).

La foto completa nunca cruza el puente: queda en el cascarón y el contenido la nombra por su `id`. Sin ubicación: el
cascarón quita los metadatos que la pueden llevar.

## Cómo se usa

```razor
@if (Sesion.Capacidad("camera.capture").Disponible)
{
    <CampoDeFotos Fotos="_encuesta.Fotos" MaximoDeFotos="3" GuardarBorrador="GuardarBorradorAsync" />
}
```

| Parámetro | Obligatorio | Qué es |
| --- | --- | --- |
| `Fotos` | sí | La lista de fotos aceptadas, la del borrador. El campo la cambia y llama a `GuardarBorrador` |
| `GuardarBorrador` | sí | Guarda el borrador con la lista (`documents.put`): antes de cada captura y después de cada cambio |
| `MaximoDeFotos` | no (3) | El tope, de 1 a 20 |
| `Etiqueta` | no («Foto (opcional)») | El texto del campo |
| `IdDelCampo` | no («foto») | Prefijo de los id, por si hay dos campos en la misma pantalla |
| `MaxLado`, `Calidad` | no (1600, 80) | Los de `camera.capture`: lado mayor de 256 a 4096 y calidad de 30 a 95 |

La cámara es una capacidad **opcional**: preguntá por `camera.capture` antes de mostrar el campo y, si no está, decí
que llega en una versión próxima sin que parezca un error.

## Si el sistema cierra la app con la cámara abierta

Con la cámara al frente, la app queda en segundo plano y, si falta memoria, Android la cierra. Por eso:

- el campo **guarda el borrador antes de abrir la cámara**, así las fotos ya aceptadas no se pierden;
- el cascarón guarda una marca de la captura antes de abrirla;
- al volver, la app reabre la pantalla del campo, y el campo le pide al cascarón la captura interrumpida
  (`camera.pending`): llega la foto, que pasa a la vista previa, o el aviso de que **la foto no llegó**.

`camera.pending` contesta una sola vez. Necesita un cascarón con puente 2.4.0 o posterior; con uno anterior, el campo
funciona igual pero no recupera la captura interrumpida.

## Probarlo

- En el navegador, el puente simulado con `?camara=1` imita la cámara; el recorrido prueba la vista previa, Repetir,
  el tope y las muertes con recarga.
- En el teléfono, la prueba manual de la muerte forzada está en
  [Estrategia de pruebas §4.3](https://github.com/UICascaron-Framework/UICascaron/blob/main/04-Estrategia-De-Pruebas.md#43-la-muerte-forzada-con-la-cámara-abierta).

Ver también: [Captura de fallas](Captura-de-fallas) (la banda del cierre anterior).
