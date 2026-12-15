# Guía de estilo de UICascaron

> **De qué se trata:** los tokens propios de UICascaron, una sola fuente para los paneles, el contenido de las apps y
> las pantallas nativas del cascarón, y las reglas para usarlos. **Qué persigue:** que un producto hecho con el framework
> se vea como de la familia sin copiar hojas, y que un color, un tamaño de toque o un contraste se cambien en un solo lugar.

**Versión de los tokens:** 0.2.0 · **Tema:** sólo claro · **Color principal:** c, ciruela (§5)

## Índice

1. [La fuente y lo que se genera](#1-la-fuente-y-lo-que-se-genera)
2. [Cómo se consume](#2-cómo-se-consume)
3. [Los tokens](#3-los-tokens)
4. [Reglas](#4-reglas)
5. [La maqueta y la elección del color principal](#5-la-maqueta-y-la-elección-del-color-principal)
6. [Lo que esta guía no cubre](#6-lo-que-esta-guía-no-cubre)
7. [Conocimientos que cita](#7-conocimientos-que-cita)

## 1. La fuente y lo que se genera

La fuente es [`tokens.json`](tokens.json). [`scripts/tokens.py`](../scripts/tokens.py) genera tres salidas, que
llevan la marca «GENERADO» y no se editan a mano:

| Salida | Para quién |
| --- | --- |
| `src/UICascaron.Content.Kit/wwwroot/css/tokens.css` | El contenido de las apps y los paneles. Viaja en el paquete `UICascaron.Content.Kit` |
| `src/UICascaron.Shell/Estilo/Tokens.xaml` | Las pantallas nativas del cascarón, como recursos (`StaticResource`) |
| `estilo/maqueta/marcas.css` | Sólo la maqueta: las opciones de color principal |

Para cambiar un token: se edita `tokens.json`, se corre `python3 scripts/tokens.py` y se suben juntas la fuente y las
salidas. Antes de generar, el script valida la fuente:
- cada color es `#RRGGBB`;
- las opciones de marca tienen todas las mismas claves y sólo redefinen `--primario*`;
- los pares nombran tokens que existen.

Si un par no llega a su contraste, sale con error también al escribir. `python3 scripts/tokens.py --verificar` falla si una
salida no está al día. Corre en `ci-local.sh`, así que la compuerta de los PR también lo controla.

## 2. Cómo se consume

**El contenido de una app** (Blazor WebAssembly) enlaza la hoja del paquete antes de la suya, en `index.html`:

```html
<link rel="stylesheet" href="_content/UICascaron.Content.Kit/css/tokens.css" />
<link rel="stylesheet" href="css/app.css" />
```

La hoja de la app puede darles nombres locales, siempre apuntando a un token
(`--color-marca: var(--primario)`), y nunca escribe un color literal. La demo lo hace así.

**Un panel** enlaza la misma hoja y **declara su hoja con esta forma**:
- tokens en `:root`, tomados de `tokens.css`;
- tema por `data-theme` en `<html>`: el claro es la ausencia del atributo, y el oscuro, cuando exista, va en
  `html[data-theme="dark"]`;
- nombres BEM en kebab-case sin prefijo (`.bloque__elemento--modificador`), con los estados aparte (`.is-open`,
  `.is-active`);
- un motor de modales propio, sin el de una biblioteca de componentes.

Es la forma de `Template-HTML-Sistema-De-Diseno-V2` (§7). Un producto que la declara puede cargar ese conocimiento y los
que heredan de él para construir y revisar sus pantallas. La hoja del panel se escribe de cero en el producto, a partir de
los tokens y de los conocimientos: no se copia de otro sistema.

**El cascarón** (MAUI) suma `Tokens.xaml` a los recursos de la app antes de la primera pantalla (`App.cs`). Las páginas
usan los nombres en PascalCase: `TextColor="{StaticResource Danger}"`, `HeightRequest="{StaticResource TapMin}"`. Desde el
código se usa `Estilo.Tokens.Color("Primario")`, por ejemplo para la barra de navegación de Android. Como los tokens son
sólo de tema claro, el cascarón fija el claro: `UserAppTheme` en `App` y `UIUserInterfaceStyle` en el `Info.plist` de iOS.

**Las versiones.** `tokens.css` llega con el paquete `UICascaron.Content.Kit` desde la 0.1.5. Una app hecha con la
plantilla recibe una copia de `Tokens.xaml`, y al subir de versión la reemplaza por la de la plantilla nueva.

## 3. Los tokens

Los nombres de color y forma siguen el contrato de tokens de `Template-HTML-Sistema-De-Diseno-V2` (§3.1), con tres
agregados propios: `--line-strong`, `--on-color` y `--tap-min`.

| Familia | Tokens | Uso |
| --- | --- | --- |
| Texto | `--ink` `--ink-soft` `--muted` | Texto principal, secundario y tenue. Los tres sirven para texto (§4) |
| Superficie | `--bg` `--surface` `--line` `--line-strong` | Fondo, tarjetas y diálogos, separador decorativo, borde de control |
| Sobre color | `--on-color` | Texto sobre un relleno de marca o de estado |
| Marca | `--primario` `--primario-deep` `--primario-tint` `--primario-tint-2` | La identidad del producto (§5) |
| Acentos | `--secundario*` `--terciario*` | Novedades e información; acento. Mismas cuatro variantes que la marca |
| Estado | `--danger` `--success` `--warning` y sus `*-tint` | Error, éxito y aviso. Los tres sirven como texto sobre blanco y sobre su tinte |
| Forma | `--radius` `--radius-sm` | Tarjetas y diálogos; controles |
| Elevación | `--shadow-sm` `--shadow` `--shadow-hover` | |
| Movimiento | `--ease` | Todas las transiciones |
| Tipografía | `--font` `--font-mono` `--text-xs` `--text-sm` `--text` `--text-lg` `--text-xl` | Del más chico al título de página. Ningún tamaño de letra se escribe a mano |
| Espacio | `--space-1` … `--space-5` | 4, 8, 12, 16 y 24 px |
| Toque | `--tap-min` | 48 px: el alto útil mínimo de un control |

**Los estados de red, con un solo color cada uno.** El mismo estado lleva el mismo token en el aviso, en el cartel y en la
línea de estado del pie:

| Estado | Token | Por qué |
| --- | --- | --- |
| En línea | Ninguno: no hay aviso, y la línea de estado lo dice en texto neutro | No hay nada que atender |
| Sin red | `--warning` y `--warning-tint` | Lo cargado queda en el teléfono y no se pierde |
| Hay red, pero el servidor no responde | `--warning` y `--warning-tint` | Tampoco se pierde nada; el texto dice que falta el servidor, no la señal |
| Pendientes por enviar, novedades | `--secundario` y `--secundario-tint` | Es información, no un problema |
| Enviado | `--success` y `--success-tint` | Confirma que salió |
| Algo falló o se perdió (rechazo, error de envío) | `--danger` y `--danger-tint` | Es lo único que pide una acción para no perder un dato |

## 4. Reglas

- **Ningún color literal** en una hoja, una pantalla o una página XAML: sale de un token. Un literal es un error de
  tema el día que exista el oscuro.
- **Contraste medido, no supuesto.** `tokens.json` lista los pares que se usan y su piso: 4,5:1 para texto (WCAG 2.2,
  1.4.3) y 3:1 para el borde de un control (1.4.11). `--verificar` los mide con la marca vigente y con cada opción.
  Un par nuevo se agrega a la lista antes de usarse.
- **Toque de 48 px como mínimo** (`--tap-min`), en la app y en el cascarón.
- **Los espacios entre botones responden al toque.** Es el defecto que más pesa en un panel usado desde el teléfono: un
  toque entre dos botones no hace nada. En una fila de botones la separación es un borde transparente de cada botón, con
  el fondo recortado al relleno: se ve el espacio, pero el toque cae en el botón más cercano (`.btn` y `.btn-row` de la
  maqueta).
- **Una acción bloqueada muestra el motivo a la vista,** al lado del botón, y no sólo en un aviso que desaparece.
- **Una acción bloqueada sigue alcanzable con el teclado:** lleva `aria-disabled="true"`, no `disabled`, y su motivo va
  unido con `aria-describedby`. Así quien recorre con Tab llega al botón y oye por qué no anda.
- **En una fila de botones, las secundarias van antes y la primaria al final,** en el mismo orden en el documento y en la
  vista (`Template-HTML-Sistema-De-Diseno-V2` 3.2, §5.9). Una sola primaria por fila.
- **Alta y edición cortas en cajón lateral** (`modal--drawer`, el formato lateral del mismo motor de modales), como pide
  `Estilo-Web` §7. El modal centrado queda para confirmar algo destructivo.
- **El diálogo y el cajón siguen el contrato mínimo de foco** de `Template-HTML-Sistema-De-Diseno-V2` 3.2, §5.10: el foco va al
  primer control al abrir, queda contenido mientras está abierto y vuelve al elemento que lo abrió al cerrar. El fondo queda
  inerte (`inert`). La maqueta muestra los tres paneles con el cajón abierto a la vez, así que no lleva `aria-modal`: el
  comportamiento lo trae el componente de la app.
- **La marca entra sólo por los tokens `--primario*`.** Un producto que necesita otro color principal los redefine en
  una hoja propia enlazada después de `tokens.css` (`Template-HTML-Sistema-De-Diseno-V2`, §2.3), sin tocar los demás.

## 5. La maqueta y la elección del color principal

[`maqueta/index.html`](maqueta/index.html) muestra los neutros, los acentos y los estados, y las mismas piezas con
las tres opciones de color principal:
- en el móvil, una cabecera, avisos de red y de pendientes, una tarjeta, un campo y botones, uno de ellos bloqueado con
  su motivo;
- en el panel, el menú, una tabla y el alta en cajón lateral.

Se abre tal cual en un navegador o se sirve desde `Demo/` con `python3 -m http.server`.

| Opción | Nombre | `--primario` |
| --- | --- | --- |
| a | Terracota | `#A3441C` |
| b | Azul índigo | `#3A4DB0` |
| c (vigente) | Ciruela | `#7B3A7A` |

Las tres llegan a su piso de contraste. **La vigente es la c**, elegida el 2026-12-14 por una mesa de experiencia de
usuario de aplicaciones de campo, con delegación escrita del PO. Es la que más se separa de los colores de estado y de
los acentos, también vista con filtros de daltonismo: la a, junto al rojo de `--danger`, casi no se distingue para una
persona con deuteranopía. Las otras dos quedan en la maqueta para comparar.

**Qué es norma y qué es muestra.** Son norma los tokens, las reglas de §4, los nombres de clase de las piezas (`.btn`,
`.btn-row`, `.alert--*`, `.field`, `.card`, `.modal--drawer`, `.sidebar__link`) y sus estados. Son muestra los textos, los
datos, las opciones de color que no son la vigente y que la lámina tenga los tres paneles con el cajón abierto a la vez.
La lámina junta seis pantallas (un teléfono y un cajón por opción). La regla de una sola primaria se mide en cada una:
en cada `.phone` y en cada `.modal--drawer`, no en la página entera.

## 6. Lo que esta guía no cubre

- **La hoja de los paneles.** Vive en el primer producto que la necesita y se escribe ahí. Cuando un segundo producto la
  repita, se decide si sube al framework.
- **El tema oscuro.** El eje está reservado (`html[data-theme="dark"]`), sin valores todavía.
- **El subestilo de campo** (captura en movimiento, sol, guantes): extiende el móvil base en el producto que lo pide.

## 7. Conocimientos que cita

Se citan por su alias. Su texto no se copia en este repositorio.

| Conocimiento | Para qué |
| --- | --- |
| `Template-HTML-Sistema-De-Diseno-V2` 3.2 | La forma de la hoja de un panel (§2), el contrato de tokens (§3) y el punto de entrada de la marca (§4) |
| `Estilo-Web` 0.4.0 | Capas, contraste, compuertas y patrón de navegación (§7) de los productos que lo declaran en su lock |
| `Template-HTML-Panel-De-Control` 4.0, §3 | Pantallas chicas |
| `Juicio-De-Interfaces-En-Navegador-Real` | Cómo se juzga la maqueta y cada pantalla: en un navegador de verdad, con capturas |
