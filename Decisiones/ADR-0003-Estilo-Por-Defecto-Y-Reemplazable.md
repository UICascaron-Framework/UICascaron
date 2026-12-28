---
doc_id: FC-ADR-0003
doc_type: proceso
title: ADR-0003 — Estilo por defecto y reemplazable
description: El estilo de la propuesta de diseño móvil del PO (#699) pasa a ser el estilo por defecto de UICascaron; los nombres de tokens.json son el contrato del estilo, y un producto lo reemplaza con su propio tokens.json al compilar, sin tocar el framework y con los pisos de contraste verificados.
status: vigente
origin: ia-generated
confidence: media
owner: UICascaron
last_review: 2026-12-18
audience: [humano, agente]
traces: [FC-DECISIONES, FC-ADR-0001, FC-ADR-0002]
---

# ADR-0003 — Estilo por defecto y reemplazable

**Estado:** aceptado · **Fecha:** 2026-12-18 · **Actualización (0.7.0):** el tema oscuro dejó de estar reservado: grupo `oscuro` de los tokens, `html[data-theme="dark"]` y pares `…Oscuro` en XAML (el PO, 20/12/2026).

## Índice

1. [Contexto](#1-contexto)
2. [Decisión](#2-decisión)
3. [Alcance](#3-alcance)
4. [Consecuencias](#4-consecuencias)
5. [Riesgos](#5-riesgos)
6. [La prueba](#6-la-prueba)
7. [Fuentes](#7-fuentes)

## 1. Contexto

Hasta ahora el estilo de UICascaron tenía una sola fuente, `Demo/estilo/tokens.json`. `Demo/scripts/tokens.py` la llevaba a
tres salidas: la hoja `tokens.css` del paquete `UICascaron.Content.Kit`, el diccionario `Tokens.xaml` del contenedor nativo
y las marcas de la maqueta. La guía de estilo decía que un producto con otro color principal redefiniera los `--primario*`
en una hoja propia. Pero nada medía el contraste de esa hoja, y el contenedor nativo no tenía cómo tomarla.

El 18/12/2026 el PO hizo dos pedidos:

- **#699:** aplicar a la app de prueba su propuesta de diseño móvil, con las nueve mejoras imprescindibles del dictamen de
  la mesa de diseño móvil (M1 a M9). Su color principal es el azul `#1D5E84`, que reemplaza a la ciruela de D14 (guía de
  estilo, §5).
- **#701:** que ese estilo se propague a las aplicaciones y forme parte del framework, y que el framework permita usar
  otros estilos. En palabras del PO, el estilo de la propuesta es el que le gustó, pero no tiene que ser el único.

## 2. Decisión

1. **Los nombres de `tokens.json` son el contrato del estilo.** Los grupos (`color`, `marca`, `forma`, `elevacion`,
   `movimiento`, `tipografia`, `espacio`, `toque`) y los nombres de cada token son estables y están documentados en la guía
   de estilo (§3). Un nombre nuevo es un cambio compatible (versión menor). Quitar o renombrar uno rompe a los productos
   (versión mayor).
2. **El estilo de la propuesta del PO (#699) es el estilo por defecto.** Viaja en tres lugares:
   - en `tokens.css` del paquete del Kit;
   - en `build/estilo/` del mismo paquete, con `tokens.json` y `tokens.py`, para el reemplazo;
   - en `Estilo/Tokens.xaml` del contenedor nativo.

   Una app que no hace nada recibe ese estilo.
3. **Un producto lo reemplaza con su propio `tokens.json`, al compilar.** El archivo es parcial: nombra sólo lo que cambia
   y usa sólo nombres del contrato. Con la propiedad `UICascaronEstilo` apuntando a ese archivo:
   - **en el contenido**, el target `UICascaronEstiloDelProducto` del Kit genera `wwwroot/css/estilo.css` antes de compilar
     (`UICascaronEstiloCss` cambia la ruta). El `index.html` del producto lo enlaza **después** de
     `_content/UICascaron.Content.Kit/css/tokens.css`. Es una hoja del mismo origen: anda sin red y con la CSP
     `default-src 'self'`;
   - **en el contenedor nativo**, `Estilo/EstiloDelCascaron.targets` genera un `Tokens.xaml` desde el mismo estilo
     (`UICascaronEstiloXaml`) y lo pone como recurso en lugar de `Estilo/Tokens.xaml`. La clase y las claves no cambian:
     `{StaticResource Primario}` sigue valiendo.
4. **`tokens.py --estilo` hace el montaje y la verificación.** Monta el `tokens.json` del producto sobre el del framework y
   rechaza un nombre fuera del contrato (`UIC0001`). Después mide los pisos de contraste de la marca vigente: 4,5:1 para
   texto y 3:1 para bordes y foco. Si un par no llega, **la compilación falla** (`UIC0002`). Con
   `UICascaronEstiloSoloAviso=true`, el mismo mensaje queda como advertencia. Los mensajes salen en el formato canónico de
   MSBuild, así que `Exec` los muestra como error o advertencia del producto.

### Alternativas descartadas

- **Otra hoja CSS escrita a mano y enlazada después de `tokens.css`.** Es lo que decía la guía hasta ahora. Nada mide su
  contraste, el contenedor nativo no se entera y nada controla que los nombres sean los del contrato.
- **Variables cambiadas en tiempo de ejecución** (un tema que el contenido elige al arrancar). Suma código y estado a cada
  arranque, y el contenedor nativo dibuja antes que el contenido. Además, el contraste se mediría tarde, en el teléfono, y
  no al compilar.
- **Temas en C#** (clases con los colores, compartidas por el contenido y el contenedor). Duplica la fuente única de
  `tokens.json`, obliga a recompilar el Kit para cambiar un color y deja afuera a la maqueta y a los paneles, que sólo leen
  CSS.

## 3. Alcance

- **Entra:** los tokens del contenido (CSS) y los recursos del contenedor nativo (XAML), con el mismo estilo; la
  verificación de la forma y del contraste al compilar el producto; el ejemplo y la prueba del reemplazo.
- **No entra:** la hoja de los paneles (guía de estilo, «Lo que esta guía no cubre»), el tema oscuro (el eje
  `html[data-theme="dark"]` sigue reservado) y las fuentes tipográficas empaquetadas. Por M2 el estilo por defecto usa la pila
  de letras del sistema. Si un producto quiere otra fuente, la trae en su propio `wwwroot`, porque nada externo se carga en
  ejecución.
- **Las piezas `fc-*` del Kit** leen los tokens por nombre, así que toman el estilo reemplazado sin cambios.

## 4. Consecuencias

- Un producto cambia la marca, el fondo o la letra sin copiar ni editar archivos del framework. Al subir de versión del Kit
  conserva su `tokens.json`, y recibe los tokens nuevos con su valor por defecto.
- El contenido y el contenedor nativo de un producto no pueden quedar con estilos distintos si los dos apuntan al mismo
  `tokens.json`.
- Un estilo que no llega a los pisos de WCAG 2.2 (1.4.3 y 1.4.11) no compila sin que alguien lo decida
  (`UICascaronEstiloSoloAviso`).
- La versión de los paquetes sube a **0.5.0**: es un cambio nuevo y compatible. El catálogo del puente no cambia, así que
  su versión tampoco.

## 5. Riesgos

- **Hace falta `python3` en la compilación del producto.** `UICascaronPython` permite indicar otro intérprete. Sin
  intérprete, `Exec` falla y la compilación lo dice. Sin `UICascaronEstilo` no se usa Python.
- **El archivo generado se versiona en el producto,** como `tokens.css` en el framework. Un archivo creado durante la
  primera compilación no entra en los recursos estáticos de esa misma compilación, porque los recursos se buscan al
  evaluar el proyecto. Si no estuviera versionado, la primera compilación limpia saldría sin `estilo.css`. El target lo
  reescribe sólo si cambió.
- **El contenedor nativo con MAUI no se compiló en la compuerta local.** La parte XAML del reemplazo quedó probada con
  `tokens.py --verificar` (el XAML generado cambia y conserva clase y claves), no con una compilación MAUI. Queda por
  confirmar en la primera compilación del contenedor con `UICascaronEstilo`.
- **El contrato puede crecer de más.** Cada nombre nuevo es una promesa para los productos. Antes de agregar uno se mira si
  alcanza con los que hay.

## 6. La prueba

- **Ejemplos:** `Demo/estilo/ejemplos/estilo-alternativo.json` es un estilo mínimo, con otra marca (verde `#2E6B3F`) y otro
  fondo. `Demo/estilo/ejemplos/estilo-sin-contraste.json` tiene una marca celeste clara con letra blanca encima, que no
  llega a 4,5:1.
- **`python3 Demo/scripts/tokens.py --verificar`** controla además el reemplazo:
  - el alternativo pasa los pisos y cambia `--primario` en la hoja CSS y `Primario` en el XAML;
  - el sin contraste falla;
  - un nombre fuera del contrato falla.
- **`Demo/scripts/ci-local.sh`**, después de compilar, corre el target `UICascaronEstiloDelProducto` con `dotnet msbuild`
  sobre el contenido de la PoC:
  - con el alternativo, la hoja generada tiene que traer `--primario: #2E6B3F;`;
  - con el sin contraste, la compilación tiene que fallar con `UIC0002`.

## 7. Fuentes

- [WCAG 2.2](https://www.w3.org/TR/WCAG22/): 1.4.3 (contraste del texto, 4,5:1) y 1.4.11 (contraste de lo que no es texto, 3:1).
- [`Demo/estilo/Guia-De-Estilo.md`](../Demo/estilo/Guia-De-Estilo.md): §3 (los tokens), §5 (la marca y el color de
  «Por enviar») y §7 (cómo se reemplaza el estilo).
- [`Demo/scripts/tokens.py`](../Demo/scripts/tokens.py), [`Demo/src/UICascaron.Content.Kit/build/UICascaron.Content.Kit.targets`](../Demo/src/UICascaron.Content.Kit/build/UICascaron.Content.Kit.targets)
  y [`Demo/src/UICascaron.Shell/Estilo/EstiloDelCascaron.targets`](../Demo/src/UICascaron.Shell/Estilo/EstiloDelCascaron.targets).
