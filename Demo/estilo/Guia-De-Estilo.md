# Guía de estilo de UICascaron

> **De qué se trata:** los tokens propios de UICascaron, una sola fuente para los paneles, el contenido de las apps y
> las pantallas nativas del cascarón, y las reglas para usarlos. **Qué persigue:** que un producto hecho con el framework
> se vea como de la familia sin copiar hojas, y que un color, un tamaño de toque o un contraste se cambien en un solo lugar.

**Versión de los tokens:** 0.3.0 · **Tema:** sólo claro · **Color principal:** d, azul de la propuesta del PO, #699 (§5) ·
**Estilo:** por defecto y reemplazable (§7, ADR-0003)

## Índice

1. [La fuente y lo que se genera](#1-la-fuente-y-lo-que-se-genera)
2. [Cómo se consume](#2-cómo-se-consume)
3. [Los tokens](#3-los-tokens)
4. [Reglas](#4-reglas)
5. [La maqueta y la elección del color principal](#5-la-maqueta-y-la-elección-del-color-principal)
6. [Subestilo de campo](#6-subestilo-de-campo)
7. [Cómo se reemplaza el estilo](#7-cómo-se-reemplaza-el-estilo)
8. [Lo que esta guía no cubre](#8-lo-que-esta-guía-no-cubre)
9. [Conocimientos que cita](#9-conocimientos-que-cita)

## 1. La fuente y lo que se genera

La fuente es [`tokens.json`](tokens.json). [`scripts/tokens.py`](../scripts/tokens.py) genera cuatro salidas, que
llevan la marca «GENERADO» (o son copia de la fuente) y no se editan a mano:

| Salida | Para quién |
| --- | --- |
| `src/UICascaron.Content.Kit/wwwroot/css/tokens.css` | El contenido de las apps y los paneles. Viaja en el paquete `UICascaron.Content.Kit` |
| `src/UICascaron.Shell/Estilo/Tokens.xaml` | Las pantallas nativas del cascarón, como recursos (`StaticResource`) |
| `estilo/maqueta/marcas.css` | Sólo la maqueta: las opciones de color principal |
| `src/UICascaron.Content.Kit/build/estilo/tokens.json` | Copia de la fuente: el estilo por defecto que viaja en el paquete, junto con `tokens.py`, para el reemplazo (§7) |

Para cambiar un token: se edita `tokens.json`, se corre `python3 scripts/tokens.py` y se suben juntas la fuente y las
salidas. Antes de generar, el script valida la fuente:
- cada color es `#RRGGBB`;
- las opciones de marca tienen todas las mismas claves y sólo redefinen `--primario*`;
- los pares nombran tokens que existen.

Si un par no llega a su contraste, sale con error también al escribir. `python3 scripts/tokens.py --verificar` falla si una
salida no está al día o si la prueba del reemplazo (§7) no da lo esperado. Corre en `ci-local.sh`, así que la compuerta de los PR también lo controla.

## 2. Cómo se consume

**El contenido de una app** (Blazor WebAssembly) enlaza la hoja del paquete antes de la suya, en `index.html`:

```html
<link rel="stylesheet" href="_content/UICascaron.Content.Kit/css/tokens.css" />
<link rel="stylesheet" href="css/app.css" />
```

La hoja de la app puede darles nombres locales, siempre apuntando a un token
(`--color-marca: var(--primario)`), y nunca escribe un color literal. La demo lo hace así.

**Las piezas del Kit traen su hoja.** Los componentes del paquete (`AvisoDeRed`, `IndicadorDeRed`, `CartelSoloConsulta`,
`BotonDeAccion`, `EnviarAhora`, `PuertaDeSesion`) emiten clases `fc-*`, y su aspecto es parte de la pieza: no lo escribe
cada app. El paquete trae `css/piezas.css` con esas reglas, y la app la enlaza entre las dos hojas:

```html
<link rel="stylesheet" href="_content/UICascaron.Content.Kit/css/tokens.css" />
<link rel="stylesheet" href="_content/UICascaron.Content.Kit/css/piezas.css" />
<link rel="stylesheet" href="css/app.css" />
```

- La app ajusta una pieza con sus nombres locales de tokens; no la vuelve a estilar desde cero.
- **Hoy** las reglas `fc-*` están sólo en la `app.css` de la demo, y el paquete trae nada más que `tokens.css`. Una app
  nueva que siga esta guía mostraría «Sin conexión» sin fondo ni color de estado. Hasta la versión del Kit que traiga
  `piezas.css`, una app copia esas reglas de la demo.
- **Cómo se pasa:** las reglas se **mueven** de la `app.css` de la demo a `piezas.css` sin reescribirlas, y la compuerta
  es la diferencia de capturas de la PoC: 0 px.

**Un panel** enlaza la misma hoja y **declara su hoja con esta forma**:
- tokens en `:root`, tomados de `tokens.css`;
- tema por `data-theme` en `<html>`: el claro es la ausencia del atributo, y el oscuro va en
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

**Las versiones.** `tokens.css` llega con el paquete `UICascaron.Content.Kit` desde la 0.1.5. El estilo de la propuesta
del PO (#699) como estilo por defecto, y el reemplazo de §7, desde la 0.5.0. Una app hecha con la
plantilla recibe una copia de `Tokens.xaml`, y al subir de versión la reemplaza por la de la plantilla nueva.

## 3. Los tokens

Los nombres de color y forma siguen el contrato de tokens de `Template-HTML-Sistema-De-Diseno-V2` (§3.1), con agregados
propios: `--line-strong`, `--on-color`, `--radius-pill`, `--text-2xl`, `--space-6` y los de toque. **Los nombres de esta
tabla son el contrato del estilo** (ADR-0003): son estables, y un producto que reemplaza el estilo (§7) sólo puede usar estos.
Agregar un nombre es un cambio compatible; quitarlo o renombrarlo rompe a los productos.

| Familia | Tokens | Uso |
| --- | --- | --- |
| Texto | `--ink` `--ink-soft` `--muted` | Texto principal, secundario y tenue. Los tres sirven para texto (§4) |
| Superficie | `--bg` `--surface` `--line` `--line-strong` | Fondo, tarjetas y diálogos, separador decorativo, borde de control |
| Sobre color | `--on-color` | Texto sobre un relleno de marca o de estado |
| Marca | `--primario` `--primario-deep` `--primario-tint` `--primario-tint-2` | La identidad del producto (§5) |
| Acentos | `--secundario*` `--terciario*` | Novedades e información; acento. Mismas cuatro variantes que la marca |
| Estado | `--danger` `--success` `--warning` y sus `*-tint` | Error, éxito y aviso. Los tres sirven como texto sobre blanco y sobre su tinte |

**Los valores de la versión 0.3.0** salen de la propuesta del PO (#699), con los nombres de esta tabla (M1). La hoja de la
propuesta no se carga: su `--text` era un color, y acá es el tamaño de la letra. Los valores son:

- **Texto:** `--ink` `#0D2622`, `--ink-soft` `#2C4440` y `--muted` `#465C58`.
- **Superficies:** `--bg` `#EEF3F1`, `--surface` `#FFFFFF` y `--line` `#E3EAE7`.
- **Borde de control:** `--line-strong` `#71827E`, con 4,04:1 sobre `--surface` y 3,60:1 sobre `--bg`.
- **Estados:** `--success-tint` `#D0F4DD`, `--warning` `#7A4A00` y `--warning-tint` `#FFF4E0`.
- **Marca:** sale de §5. «Por enviar» sale de §5.1.
| Forma | `--radius` `--radius-sm` `--radius-pill` | Tarjetas y diálogos (16 px); controles (12 px); chips en píldora |
| Elevación | `--shadow-sm` `--shadow` `--shadow-hover` | |
| Movimiento | `--ease` | Todas las transiciones |
| Tipografía | `--font` `--font-mono` `--text-xs` `--text-sm` `--text` `--text-lg` `--text-xl` `--text-2xl` | Del más chico al título grande, en rem (0,75 a 1,5 rem: 12 a 24 px con la letra del sistema al 100 %). La pila de letras es la del sistema: nada externo (M2). Ningún tamaño de letra se escribe a mano |
| Espacio | `--space-1` … `--space-6` | En rem: 0,25, 0,5, 0,75, 1, 1,5 y 2 rem (4 a 32 px al 100 %) |
| Toque | `--tap-min` `--control-h` `--topbar-h` `--bottomnav-h` `--rail-w` | 48, 52, 60, 72 y 88 px: toque, campo, barra superior, navegación inferior y riel lateral. **Son mínimos** (`min-height`), nunca un alto fijo para texto (WCAG 2.2, 1.4.4) |

**Los estados de red, con un solo color cada uno.** El mismo estado lleva el mismo token en el aviso, en el cartel y en la
línea de estado del pie:

| Estado | Token | Por qué |
| --- | --- | --- |
| En línea | Ninguno: no hay aviso, y la línea de estado lo dice en texto neutro | No hay nada que atender |
| Sin red | `--warning` y `--warning-tint` | Lo cargado queda en el teléfono y no se pierde |
| Hay red, pero el servidor no responde | `--warning` y `--warning-tint` | Tampoco se pierde nada; el texto dice que falta el servidor, no la señal |
| Pendientes por enviar, novedades | `--secundario` y `--secundario-tint` | Es información, no un problema. Neutro cálido, separado de la marca también con daltonismo (§5.1) |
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
- **La marca entra sólo por los tokens `--primario*`.** Un producto que necesita otro color principal los redefine en su
  propio `tokens.json`, que se lleva a CSS y a XAML al compilar y se verifica (§7). Ya no es una hoja escrita a mano.
- **Cortes de ancho de móvil hacia arriba:** sólo `min-width: 600px` (riel lateral) y `min-width: 840px` (dos columnas),
  sin cortes `max-width` que se pisen con ellos en el borde (M6).
- **Letra y rellenos en rem, alturas con `min-height`:** la pantalla aguanta la letra del sistema al 200 % (WCAG 2.2,
  1.4.4 y 1.4.10).

## 5. La maqueta y la elección del color principal

[`maqueta/index.html`](maqueta/index.html) muestra los neutros, los acentos y los estados, y las mismas piezas con
las tres opciones de color principal:
- en el móvil, una cabecera, avisos de red y de pendientes, una tarjeta, un campo y botones, uno de ellos bloqueado con
  su motivo;
- en el panel, el menú, una tabla y el alta en cajón lateral;
- en el subestilo de campo (§6), un teléfono con pestañas, la barra de acciones fija, la línea de estado del pie y los
  estados de envío de un registro, con el color principal vigente.

Se abre tal cual en un navegador o se sirve desde `Demo/` con `python3 -m http.server`.

| Opción | Nombre | `--primario` |
| --- | --- | --- |
| a | Terracota | `#A3441C` |
| b | Azul índigo | `#3A4DB0` |
| c | Ciruela (vigente hasta el 2026-12-18, D14) | `#7B3A7A` |
| **d (vigente)** | Azul de la propuesta del PO (#699) | `#1D5E84` |

Las cuatro llegan a su piso de contraste. **La vigente es la d**, el azul `#1D5E84` de la propuesta de diseño móvil del PO
(pedido #699), con `--primario-deep` `#154A6A`, `--primario-tint` `#E3EEF5` y `--primario-tint-2` `#F1F7FA`. El PO pidió
aplicar esa propuesta, y la propuesta declara su color por pedido del PO. El PO lo confirmó el 2026-12-18: «que trabajen en
eso que le pase de diseño». La maqueta todavía dibuja sólo las opciones a, b y c. La d está en `marcas.css` y se ve con
`data-marca="d"`.

**D14 queda reemplazada.** El 2026-12-14, una mesa de experiencia de usuario de aplicaciones de campo eligió la c, con
delegación escrita del PO. Era la que más se separaba de los colores de estado y de los acentos, también con filtros de
daltonismo: la a, junto al rojo de `--danger`, casi no se distingue para una persona con deuteranopía. El pedido del PO
prevalece sobre una decisión tomada por su delegación. La c y las otras dos quedan en la maqueta para comparar. Cambiar la
marca obligó a volver a medir el color de «Por enviar» (§5.1).

### 5.1 El color de «Por enviar», separado de la marca

Con la marca azul, el azul de «Por enviar» (`--secundario` `#1F5FA6`) quedaba casi igual que la marca. Por eso
`--secundario` pasa a **`#57534E`**, un neutro cálido. Lo pide además M3: la cuenta de pendientes va en color neutro, y el
rojo queda para «No se envió». Las otras variantes son `--secundario-deep` `#3F3C38`, `--secundario-tint` `#EFEDEA` y
`--secundario-tint-2` `#F7F6F4`. La letra blanca sobre `#57534E` da 7,63:1.

**Método.** La distancia de color se mide con CIEDE2000, no con CIE76: a la misma distancia CIE76, CIEDE2000 corrige lo
poco que se separan dos azules oscuros. Los detalles:

- **Fórmula:** Sharma, Wu y Dalal (2005), con kL = kC = kH = 1, sobre CIELAB D65 calculado desde sRGB.
- **Daltonismo:** se simuló la dicromacia con las matrices de Machado, Oliveira y Fernandes (2009) de severidad 1.0,
  aplicadas en RGB lineal. Las matrices se copiaron de
  <https://www.inf.ufrgs.br/~oliveira/pubs_files/CVD_Simulation/CVD_Simulation.html>, que dice: «1.0 represents the
  highest severity or a case of dichromacy». Que se apliquen en RGB lineal es [SIN VERIFICAR]: la página no lo dice en
  texto.
- **Control de la implementación:** seis pares de los datos de prueba de Sharma et al. pasan con un error menor que
  0,0005. Esos pares se tomaron de memoria, porque el sitio de los datos no abrió: [SIN VERIFICAR]. Además, el par
  marca/`#1F5FA6` reproduce el 21,3 de CIE76 que había medido la mesa.
- **Herramienta:** un script en Python puro, sin dependencias.

Marca (`#1D5E84`) contra «Por enviar», en ΔE00:

| «Por enviar» | Normal | Protanopía | Deuteranopía | Tritanopía | CIE76 |
| --- | --- | --- | --- | --- | --- |
| Antes, `#1F5FA6` | 6,2 | 6,9 | 6,1 | 4,1 | 21,3 |
| Después, `#57534E` | 21,4 | 20,3 | 22,3 | 25,5 | 31,4 |

`#57534E` contra los demás colores, en ΔE00:

| Contra | Normal | Protanopía | Deuteranopía | Tritanopía |
| --- | --- | --- | --- | --- |
| `--terciario` | 28,7 | 27,6 | 27,8 | 15,8 |
| `--danger` | 26,6 | 15,1 | 21,0 | 27,0 |
| `--success` | 24,6 | 17,5 | 12,9 | 27,9 |
| `--warning` (`#7A4A00`) | 20,8 | 19,1 | 19,8 | 19,3 |
| `--muted` | 12,3 | 3,2 | 4,8 | 17,4 |

- **Con protanopía, «Por enviar» se acerca a `--muted`.** Por eso «Por enviar» lleva siempre la palabra: un estado nunca
  se dice sólo con el color.
- **Se descartaron los violetas y las ciruelas.** Con protanopía y deuteranopía colapsan con la marca: la ciruela `#7B3A7A`
  da 6,2 y 3,6.
- **Se descartaron los verdes azulados.** Colapsan con la marca en tritanopía y además se acercan a `--success`.

**Qué es norma y qué es muestra.** Son norma los tokens, las reglas de §4, los nombres de clase de las piezas (`.btn`,
`.btn-row`, `.alert--*`, `.field`, `.card`, `.modal--drawer`, `.sidebar__link`) y sus estados. Son muestra los textos, los
datos, las opciones de color que no son la vigente y que la lámina tenga los tres paneles con el cajón abierto a la vez.
La lámina junta seis pantallas (un teléfono y un cajón por opción). La regla de una sola primaria se mide en cada una:
en cada `.phone` y en cada `.modal--drawer`, no en la página entera.

## 6. Subestilo de campo

Es lo que cambia sobre el móvil base (§5) para capturar datos en la calle: con una mano, al sol, con guantes, con
interrupciones y con red intermitente. Lo declara el producto que lo necesita. Lo que esta sección no dice queda como en
el móvil base.

Sale de la revisión de experiencia de usuario de aplicaciones de campo de diciembre de 2026, que recorrió la app de
prueba del framework a 360 px. Cada regla lleva su porqué. Lo que todavía no tiene una medida está en §6.6 y no rige.

En la maqueta lo muestra `.phone--campo`. Además de las piezas de §5, son norma `.phone__nav`, `.phone__pie`,
`.phone__acciones`, `.phone__estado`, `.phone__paso`, `.alert__title`, `.field__hint` y las insignias `.envio--*`. La pantalla tiene un alto fijo de
muestra: lo que se desplaza es el cuerpo, y la barra de acciones y la línea de estado quedan quietas al pie.

### 6.1 La acción principal, siempre a la vista

- **Barra de acciones fija sobre el pie** (`.phone__acciones`). El cuerpo se desplaza; la barra, no.
  Por qué: a 360 px, el botón que registraba un paso quedaba fuera de la vista y tapado en parte por el pie.
- **En la barra rige el orden de §4:** la secundaria antes y la primaria al final, que es la más ancha. Si no entran en
  un renglón, la primaria baja y queda más cerca del pulgar.
  Por qué: la traba era de visibilidad, no de orden, y el orden del foco tiene que ser el que se ve.
- **El motivo de una acción bloqueada va dentro de la barra, junto al botón.**
  Por qué: a 360 px, el motivo quedaba lejos del botón que explica.
- **Al cambiar de paso, el desplazamiento vuelve arriba y el foco va al título del paso.**
  Por qué: el paso nuevo heredaba el desplazamiento del anterior y su título quedaba bajo la cabecera.
- **Una sola primaria por pantalla, contando la barra;** la bloqueada también cuenta. Qué acción le toca a cada
  intención lo fija la especificación del contenido.
  Por qué: con guantes, dos primarias juntas hacen publicar cuando se quería enviar.

### 6.2 La línea de estado del pie

- **Un renglón de `--tap-min` de alto, que no crece** (`.phone__estado`): el estado de la red y cuántos registros
  faltan enviar. El detalle se abre al tocarla.
  Por qué: con un pendiente y sin red, el pie llegó a 114 px, el 15 % de la pantalla.
- **Su color sale de la tabla de estados de red de §3,** igual que el del aviso y el del cartel. En línea, texto neutro.
  Por qué: el mismo estado pintado con tres colores en una misma pantalla no se lee como uno solo.
- **«Sin red» y «sin servidor» se dicen distinto** en todos los textos, aunque compartan el token.
  Por qué: el portal cautivo y el servidor caído son comunes en la calle, y con «sin conexión» se cree que falta señal.
- **El aviso de red dice el estado; la promesa la dice cada acción.** «Se guarda en el teléfono» o «sólo consulta» va
  en el motivo de la acción que lo cumple. Los textos están en `../../Conocimientos/Knowledge-Blazor-WebAssembly.md` §6.4.
  Por qué: un aviso que prometía «se guarda y se envía» convivía, en la misma pantalla, con acciones que no guardaban.

### 6.3 Al sol

- **Los avisos de estado van en `--text` y en semibold,** nunca en `--text-sm` ni en `--text-xs`. Llevan un título que
  nombra el estado (`.alert__title`).
  Por qué: eran el texto más chico y más liviano del teléfono; en una simulación de sol, sus pares cayeron por debajo
  de 3,5:1 mientras el cuerpo seguía arriba de 4,5:1.
- **El estado no se dice sólo con el color:** el título del aviso lo nombra con palabras.
  Por qué: con deuteranopía, el rojo de error y el ámbar de aviso casi no se separan, y en gris ninguna marca se
  separa del rojo de error.
- **El bloqueado no se hace con opacidad:** fondo `--bg`, texto `--muted` (un par medido) y el motivo a la vista (§4).
  Por qué: con opacidad, el texto bajó a 2,74:1 y el botón parecía activo.

### 6.4 Con guantes y con una mano

- **Nada destructivo por un roce.** Lo que borra o descarta no va en la barra de acciones ni al lado de la primaria:
  vive en un menú y se confirma en el modal centrado (§4), que dice qué se pierde (`Estilo-Web` §7 y §7.1).
  Por qué: con guantes, el dedo cae en el hueco o en el botón vecino.
- **Un toque que crea datos no guarda vacío, confirma en una región viva y no pierde el foco.** Mientras guarda, el
  botón queda con `disabled` y `aria-busy`, y devuelve el foco al terminar.
  Por qué: un toque con el guante creaba una nota vacía que no se veía, y con el botón activo un doble toque guardaba dos.
- **El toque mínimo sigue en `--tap-min`** y los espacios entre botones responden al toque (§4).
  Por qué: para guantes no hay todavía una cifra medida (§6.6).

### 6.5 La entrada, las interrupciones y la red intermitente

- **Los números van con `inputmode="decimal"`, o `"numeric"` si son enteros, y nunca con `type="number"`.** Se aceptan
  la coma y el punto, y el valor se muestra con coma.
  Por qué: «12,5» no entraba y el resumen mostraba «12.5». El sistema de diseño de GOV.UK pide lo mismo.
- **El error de un campo se va al corregir el valor** y se revalida al salir del campo. Va unido al campo con
  `aria-invalid` y `aria-describedby`, y al fallar el foco va al primero. El momento exacto está en
  `../../Conocimientos/Knowledge-Blazor-WebAssembly.md` §6.7.
  Por qué: con los valores ya corregidos, los campos seguían en rojo, y con guantes se volvían a escribir.
- **Confirmar lo que se guardó y lo que se envió.** Toda acción que escribe dice qué se guardó, dónde quedó (en el
  teléfono o en el servidor) y si falta enviarlo, en una región viva (`role="status"`) que no dependa de que la pantalla
  siga abierta.
  Por qué: con cero por enviar, ningún texto decía «enviado», y un alta aceptada por el servidor seguía «en el teléfono».
- **Cada registro muestra su estado de envío** con una insignia de vocabulario cerrado (`.envio--*`): por enviar,
  enviando, enviado con la hora o rechazado con el motivo. El color sale de §3. El estado viene de lo que pasó con el
  registro, nunca de un texto fijo. Los textos están en `../../Conocimientos/Knowledge-Blazor-WebAssembly.md` §6.5, y el contrato que lo trae, en
  `../../02-Cascaron-Puente-Y-Capacidades.md` §2.8.
  Por qué: en la calle, es la única forma de saber qué ya salió.
- **Mientras carga, nunca «vacío»:** un estado de carga explícito, distinto de «no hay».
  Por qué: «sin bajar» aparecía antes que el plan ya bajado, y eso es un estado falso.
- **El relevamiento va en una página con su dirección, no en un cajón ni en un modal.** El cajón de §4 queda para el
  alta corta del panel.
  Por qué: con interrupciones y red intermitente, lo cargado tiene que sobrevivir a una recarga (`Estilo-Web` §7, P-10).
- **Lo pendiente sale solo cuando vuelve la red.** En cuánto tiempo y qué se muestra mientras tanto está en
  `../../07-Red-Y-Autenticacion.md` §2.6.
  Por qué: con red y un pendiente, el contador quedó quieto seis segundos y nada decía «enviando».

### 6.6 Lo que queda abierto

No rige hasta tener su medida:
- **El toque con guantes:** si hace falta más de 48 px. Se mide con un teléfono real y guantes de trabajo.
- **Una escala de letra más grande** (cuerpo de 16 px, secundario de 14 y título de 18): agranda el teléfono más de
  100 px. Se mide a 320 y a 360 antes de adoptarla.
- **La lectura real al sol:** las cifras de §6.3 salen de una simulación. Falta un teléfono al aire libre.
- **Un ícono por estado** en los avisos, además del título.
- **Con una mano:** si el alta corta va mejor en una hoja inferior que en el cajón lateral. Es una pregunta.
- **El relleno de la secundaria** casi no se separa del fondo (1,21:1). El texto identifica el botón, pero al sol pesa.
- **Lo primero que cae al sol:** con el velo simulado, el borde del campo baja a 2,29:1, y la insignia de enviado y la ayuda
  del campo, a 3,25 y 3,40. Son los candidatos a reforzar cuando haya medida real.
- **Sin observar:** las interrupciones reales (una llamada, la app al fondo y la vuelta) y la orientación horizontal.

### 6.7 Cómo se juzga

Con `Juicio-De-Interfaces-En-Navegador-Real`, como el resto de la maqueta:
- de 320 a 1440 px (320, 360, 768, 1024 y 1440): 0 px de desborde y 0 elementos recortados por un `overflow`, no sólo
  `scrollWidth`;
- ningún control debajo de 48 px;
- el pie fijo, con Tab real a 360 en cada estado de red: el foco nunca queda tapado por la barra ni por la línea de
  estado (WCAG 2.2, 2.4.11);
- los colores con un banco de filtros (normal, sol, gris, deuteranopía y protanopía), que son aproximaciones;
- la primaria única, por pantalla (§5).

## 7. Cómo se reemplaza el estilo

El estilo de esta guía es el que trae el framework por defecto. Un producto puede cambiarlo por otro **sin tocar el
framework** (ADR-0003). Los pasos son:

1. **Su `tokens.json`, parcial.** Nombra sólo lo que cambia, con los nombres del contrato (§3). Para la marca, agrega una
   opción y la hace vigente. Ejemplo mínimo, en [`ejemplos/estilo-alternativo.json`](ejemplos/estilo-alternativo.json):

   ```json
   {
     "version": "1.0.0",
     "marca": { "vigente": "verde", "opciones": { "verde": { "nombre": "Verde de ejemplo",
       "primario": "#2E6B3F", "primario-deep": "#22512F", "primario-tint": "#E2F0E6", "primario-tint-2": "#F1F8F3" } } },
     "color": { "bg": "#F3F5F2" }
   }
   ```

   Lo que no nombra queda como en el estilo por defecto. Puede sumar pares a `contraste`, pero no sacar los del framework.
2. **La propiedad `UICascaronEstilo`** apunta a ese archivo, en el `.csproj` del contenido y en el del contenedor nativo, o
   una sola vez en su `Directory.Build.props`:

   ```xml
   <PropertyGroup>
     <UICascaronEstilo>$(MSBuildThisFileDirectory)estilo/tokens.json</UICascaronEstilo>
   </PropertyGroup>
   ```

   - **En el contenido,** antes de compilar, el target `UICascaronEstiloDelProducto` del Kit genera
     `wwwroot/css/estilo.css` (otra ruta con `UICascaronEstiloCss`).
   - **En el contenedor nativo,** `Estilo/EstiloDelCascaron.targets` genera un `Tokens.xaml` con la misma clase y las
     mismas claves (otra ruta con `UICascaronEstiloXaml`) y lo usa en lugar de `Estilo/Tokens.xaml`.
3. **El `index.html` del contenido enlaza la hoja del producto después de la del Kit:**

   ```html
   <link rel="stylesheet" href="_content/UICascaron.Content.Kit/css/tokens.css" />
   <link rel="stylesheet" href="css/estilo.css" />
   <link rel="stylesheet" href="css/app.css" />
   ```

   Es una hoja del mismo origen: anda sin red y con la CSP `default-src 'self'`.
4. **`css/estilo.css` se versiona en el producto**, como `tokens.css` en el framework. Un archivo creado durante la primera
   compilación no entra en los recursos estáticos de esa misma compilación. El target lo reescribe sólo si cambió.

**Qué controla la compilación.** `tokens.py --estilo` monta el estilo del producto sobre el del framework y lo verifica:

- **`UIC0001`:** el archivo no se puede leer, o usa un nombre fuera del contrato. Es un error.
- **`UIC0002`:** un par de contraste de la marca vigente no llega a su piso (4,5:1 para texto y 3:1 para bordes y foco,
  WCAG 2.2, 1.4.3 y 1.4.11). Falla la compilación. Con `UICascaronEstiloSoloAviso=true` queda como advertencia, y el
  producto asume el riesgo por escrito.

La compilación necesita `python3`. `UICascaronPython` indica otro intérprete. Sin `UICascaronEstilo` no se usa.

**A mano, sin MSBuild:**

```sh
python3 tokens.py --estilo estilo/tokens.json --css wwwroot/css/estilo.css --xaml Estilo/Tokens.xaml
```

En el paquete, `tokens.py` y el estilo por defecto están en `build/estilo/`.

**Cómo se prueba en el framework.**

- **`python3 scripts/tokens.py --verificar`** comprueba que `ejemplos/estilo-alternativo.json` pasa los pisos y cambia
  `--primario` en la hoja y `Primario` en el XAML. También comprueba que
  [`ejemplos/estilo-sin-contraste.json`](ejemplos/estilo-sin-contraste.json) falla, y que un nombre fuera del contrato
  falla.
- **`scripts/ci-local.sh`** corre el target con `dotnet msbuild` sobre el contenido de la PoC: con el alternativo, la hoja
  tiene que traer el verde; con el sin contraste, la compilación tiene que fallar con `UIC0002`.

## 8. Lo que esta guía no cubre

- **La hoja de los paneles.** Vive en el primer producto que la necesita y se escribe ahí. Cuando un segundo producto la
  repita, se decide si sube al framework.
- **El tema oscuro.** Construido (el PO, 20/12/2026: «el tema es del usuario, por accesibilidad»): el grupo `oscuro` de `tokens.json` con los mismos nombres; `js/tema.js` pone `html[data-theme="dark"]` según `ui.tema` (`sistema` sigue a `prefers-color-scheme` y, en el cascarón, al tema del sistema que le pasa `TemaDelCascaron` con `uicascaronTema.sistema(oscuro)`, porque en Android el WebView no ve el cambio en vivo); en XAML, `{AppThemeBinding Light={StaticResource Ink}, Dark={StaticResource InkOscuro}}`. Los 29 pares de contraste se miden en los dos temas.

## 9. Conocimientos que cita

Se citan por su alias. Su texto no se copia en este repositorio.

| Conocimiento | Para qué |
| --- | --- |
| `Template-HTML-Sistema-De-Diseno-V2` 3.2 | La forma de la hoja de un panel (§2), el contrato de tokens (§3) y el punto de entrada de la marca (§4) |
| `Estilo-Web` 0.4.0 | Capas, contraste, compuertas, patrón de navegación (§7) y patrones táctiles (§7.1) de los productos que lo declaran en su lock |
| `Template-HTML-Panel-De-Control` 4.0, §3 | Pantallas chicas |
| `Juicio-De-Interfaces-En-Navegador-Real` | Cómo se juzga la maqueta y cada pantalla: en un navegador de verdad, con capturas |
