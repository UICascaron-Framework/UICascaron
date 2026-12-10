#!/usr/bin/env python3
"""T1-12 — Genera los tokens de UICascaron desde estilo/tokens.json, la fuente única, y los verifica.

    python3 scripts/tokens.py              # escribe las tres salidas
    python3 scripts/tokens.py --verificar  # falla si una salida no está al día o si un par no llega a su contraste
    python3 scripts/tokens.py --contraste  # escribe y además muestra la medida de cada par

Antes de generar valida la fuente: cada color es #RRGGBB, las opciones de marca tienen todas las mismas claves y sólo
redefinen tokens --primario*, y los pares nombran tokens que existen. Si algo falla, sale con 1 y no escribe nada. En el
modo de escritura, un par por debajo de su piso también sale con 1, después de escribir.

Salidas (generadas: no se editan a mano):
  - src/UICascaron.Content.Kit/wwwroot/css/tokens.css: los tokens en :root. El contenido de la app y los paneles la
    enlazan desde _content/UICascaron.Content.Kit/css/tokens.css, antes de su hoja.
  - src/UICascaron.Shell/Estilo/Tokens.xaml: los colores y las medidas como recursos del cascarón (StaticResource).
  - estilo/maqueta/marcas.css: las opciones de color principal (D14) por [data-marca], sólo para la maqueta.

El contraste es el de WCAG 2.2 (1.4.3 para texto, 4,5:1; 1.4.11 para bordes de control, 3:1). Los pares con
«primario» se miden con la marca vigente y con cada opción, para que la mesa elija entre opciones que ya cumplen.
"""
import json
import pathlib
import re
import sys

DEMO = pathlib.Path(__file__).resolve().parent.parent
FUENTE = DEMO / 'estilo/tokens.json'
CSS = DEMO / 'src/UICascaron.Content.Kit/wwwroot/css/tokens.css'
XAML = DEMO / 'src/UICascaron.Shell/Estilo/Tokens.xaml'
MARCAS = DEMO / 'estilo/maqueta/marcas.css'
AVISO = 'GENERADO por Demo/scripts/tokens.py desde Demo/estilo/tokens.json: no se edita a mano.'
GRUPOS = ['forma', 'elevacion', 'movimiento', 'tipografia', 'espacio', 'toque']


def faltas_de_forma(t):
    faltas = []
    hexa = re.compile(r'^#[0-9A-Fa-f]{6}$')
    opciones = t['marca']['opciones']
    if t['marca']['vigente'] not in opciones:
        faltas.append(f'la marca vigente «{t["marca"]["vigente"]}» no es una opción')
    claves = {frozenset(k for k in op if k != 'nombre') for op in opciones.values()}
    if len(claves) != 1:
        faltas.append('las opciones de marca no tienen todas las mismas claves')
    for clave, op in opciones.items():
        faltas += [f'la opción {clave} redefine «{k}»: la marca entra sólo por --primario*'
                   for k in op if k != 'nombre' and not k.startswith('primario')]
        faltas += [f'la opción {clave}: «{k}» = «{v}» no es #RRGGBB' for k, v in op.items() if k != 'nombre' and not hexa.match(v)]
    faltas += [f'«{k}» = «{v}» no es #RRGGBB' for k, v in t['color'].items() if not hexa.match(v)]
    nombres = set(t['color']) | {k for op in opciones.values() for k in op if k != 'nombre'}
    faltas += [f'el par {fg} sobre {bg} nombra un token que no existe' for fg, bg, _ in t['contraste'] if {fg, bg} - nombres]
    return faltas


def marca(t, clave):
    return {k: v for k, v in t['marca']['opciones'][clave].items() if k != 'nombre'}


def colores(t, clave=None):
    return {**t['color'], **marca(t, clave or t['marca']['vigente'])}


def css(t):
    v = t['marca']['vigente']
    lineas = [f'/* {AVISO}', f'   Tokens {t["version"]} de UICascaron. Marca vigente: «{v}» ({t["marca"]["opciones"][v]["nombre"]}, D14).',
              '   Tema claro: sin atributo. El oscuro, cuando exista, va en html[data-theme="dark"] (Guia-De-Estilo.md). */', '',
              ':root {']
    for k, val in colores(t).items():
        lineas.append(f'    --{k}: {val};')
    for g in GRUPOS:
        lineas.append('')
        lineas += [f'    --{k}: {val};' for k, val in t[g].items()]
    return '\n'.join(lineas + ['}', ''])


def pascal(k):
    return ''.join(p[:1].upper() + p[1:] for p in k.split('-'))


def xaml(t):
    lineas = ['<?xml version="1.0" encoding="utf-8" ?>', f'<!-- {AVISO}',
              '     Los colores y las medidas de los tokens como recursos: {StaticResource Ink}, {StaticResource TapMin}.',
              '     Las fuentes, las sombras y el easing son de la web y no pasan a XAML. -->',
              '<ResourceDictionary xmlns="http://schemas.microsoft.com/dotnet/2021/maui"',
              '                    xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"',
              '                    x:Class="UICascaron.Shell.Estilo.Tokens">']
    lineas += [f'    <Color x:Key="{pascal(k)}">{v}</Color>' for k, v in colores(t).items()]
    for g in ('forma', 'espacio', 'toque'):
        lineas += [f'    <x:Double x:Key="{pascal(k)}">{v.removesuffix("px")}</x:Double>' for k, v in t[g].items()]
    lineas += [f'    <x:Double x:Key="{pascal(k)}">{v.removesuffix("px")}</x:Double>'
               for k, v in t['tipografia'].items() if k.startswith('text')]
    return '\n'.join(lineas + ['</ResourceDictionary>', ''])


def marcas(t):
    lineas = [f'/* {AVISO}', '   Sólo para la maqueta: cada opción de color principal (D14) por [data-marca], en cualquier contenedor. */', '']
    for clave, op in t['marca']['opciones'].items():
        lineas.append(f'[data-marca="{clave}"] {{  /* {op["nombre"]} */')
        lineas += [f'    --{k}: {v};' for k, v in marca(t, clave).items()]
        lineas += ['}', '']
    return '\n'.join(lineas)


def luminancia(hexa):
    r, g, b = (int(hexa.lstrip('#')[i:i + 2], 16) / 255 for i in (0, 2, 4))
    lin = [c / 12.92 if c <= 0.04045 else ((c + 0.055) / 1.055) ** 2.4 for c in (r, g, b)]
    return 0.2126 * lin[0] + 0.7152 * lin[1] + 0.0722 * lin[2]


def contraste(a, b):
    la, lb = sorted((luminancia(a), luminancia(b)), reverse=True)
    return (la + 0.05) / (lb + 0.05)


def faltas_de_contraste(t, mostrar=False):
    faltas = []
    for clave in t['marca']['opciones']:
        c = colores(t, clave)
        for fg, bg, piso in t['contraste']:
            if clave != t['marca']['vigente'] and not {fg, bg} & set(marca(t, clave)):
                continue   # el par no cambia con esta opción: ya se midió con la vigente
            r = contraste(c[fg], c[bg])
            if mostrar:
                print(f'  [{clave}] {fg} sobre {bg}: {r:.2f}:1 (piso {piso})')
            if r < piso:
                faltas.append(f'[{clave}] {fg} sobre {bg}: {r:.2f}:1, piso {piso}:1')
    return faltas


def main():
    t = json.loads(FUENTE.read_text(encoding='utf-8'))
    forma = faltas_de_forma(t)
    for f in forma:
        print(f'tokens: estilo/tokens.json: {f}', file=sys.stderr)
    if forma:
        sys.exit(1)
    salidas = {CSS: css(t), XAML: xaml(t), MARCAS: marcas(t)}
    if '--verificar' in sys.argv:
        viejas = [str(p.relative_to(DEMO)) for p, s in salidas.items() if not p.exists() or p.read_text(encoding='utf-8') != s]
        faltas = faltas_de_contraste(t)
        for p in viejas:
            print(f'tokens: {p} no está al día con estilo/tokens.json (correr scripts/tokens.py)', file=sys.stderr)
        for f in faltas:
            print(f'tokens: contraste insuficiente {f}', file=sys.stderr)
        if viejas or faltas:
            sys.exit(1)
        print(f'tokens: las {len(salidas)} salidas al día y {len(t["contraste"])} pares de contraste en su piso')
        return
    for p, s in salidas.items():
        p.parent.mkdir(parents=True, exist_ok=True)
        p.write_text(s, encoding='utf-8')
        print(f'tokens: escrito {p.relative_to(DEMO)}')
    faltas = faltas_de_contraste(t, mostrar='--contraste' in sys.argv)
    for f in faltas:
        print(f'tokens: contraste insuficiente {f}', file=sys.stderr)
    if faltas:
        sys.exit(1)


if __name__ == '__main__':
    main()
