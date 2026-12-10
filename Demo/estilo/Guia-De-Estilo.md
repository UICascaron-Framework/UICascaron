# Guía de estilo de UICascaron

> **De qué se trata:** los tokens propios de UICascaron, una sola fuente para los paneles, el contenido de las apps y
> las pantallas nativas del cascarón, y las reglas para usarlos. **Qué persigue:** que un producto hecho con el framework
> se vea como de la familia sin copiar hojas, y que un color, un tamaño de toque o un contraste se cambien en un solo lugar.

**Versión de los tokens:** 0.1.0 · **Tema:** sólo claro · **Color principal:** provisorio, en elección (§5)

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
| Tipografía | `--font` `--font-mono` `--text-sm` `--text` `--text-lg` | |
| Espacio | `--space-1` … `--space-5` | 4, 8, 12, 16 y 24 px |
| Toque | `--tap-min` | 48 px: el alto útil mínimo de un control |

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
- **Alta y edición cortas en diálogo modal.** Un producto que además siga un conocimiento que pide cajón lateral lo
  declara como excepción de producto.
- **La marca entra sólo por los tokens `--primario*`.** Un producto que necesita otro color principal los redefine en
  una hoja propia enlazada después de `tokens.css` (`Template-HTML-Sistema-De-Diseno-V2`, §2.3), sin tocar los demás.

## 5. La maqueta y la elección del color principal

[`maqueta/index.html`](maqueta/index.html) muestra los neutros, los acentos y los estados, y las mismas piezas con
las tres opciones de color principal:
- en el móvil, una cabecera, avisos de red y de pendientes, una tarjeta, un campo y botones, uno de ellos bloqueado con
  su motivo;
- en el panel, el menú, una tabla y el alta en diálogo modal.

Se abre tal cual en un navegador o se sirve desde `Demo/` con `python3 -m http.server`.

| Opción | Nombre | `--primario` |
| --- | --- | --- |
| a (vigente, provisoria) | Terracota | `#A3441C` |
| b | Azul índigo | `#3A4DB0` |
| c | Ciruela | `#7B3A7A` |

Las tres llegan a su piso de contraste. La elegida pasa a `marca.vigente` en `tokens.json`. Si gana la b, conviene
alejar `--secundario`, que también es azul.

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
| `Estilo-Web` | Capas, contraste y compuertas de estilo del producto |
| `Template-HTML-Panel-De-Control` 4.0, §3 | Pantallas chicas |
| `Juicio-De-Interfaces-En-Navegador-Real` | Cómo se juzga la maqueta y cada pantalla: en un navegador de verdad, con capturas |
