#!/usr/bin/env python3
"""T1-12 — Genera los tokens de UICascaron desde estilo/tokens.json, la fuente única, y los verifica.

    python3 scripts/tokens.py              # escribe las tres salidas
    python3 scripts/tokens.py --verificar  # falla si una salida no está al día o si un par no llega a su contraste
    python3 scripts/tokens.py --contraste  # escribe y además muestra la medida de cada par

    # ADR-0003 — reemplazo del estilo por un producto, sin tocar el framework:
    python3 tokens.py --estilo mi/tokens.json --css wwwroot/css/estilo.css [--xaml Estilo/Tokens.xaml] [--solo-aviso]

Antes de generar valida la fuente: cada color es #RRGGBB, las opciones de marca tienen todas las mismas claves y sólo
redefinen tokens --primario*, y los pares nombran tokens que existen. Si algo falla, sale con 1 y no escribe nada. En el
modo de escritura, un par por debajo de su piso también sale con 1, después de escribir.

Salidas (generadas: no se editan a mano):
  - src/UICascaron.Content.Kit/wwwroot/css/tokens.css: los tokens en :root. El contenido de la app y los paneles la
    enlazan desde _content/UICascaron.Content.Kit/css/tokens.css, antes de su hoja.
  - src/UICascaron.Shell/Estilo/Tokens.xaml: los colores y las medidas como recursos del cascarón (StaticResource).
  - estilo/maqueta/marcas.css: las opciones de color principal por [data-marca], sólo para la maqueta.
  - src/UICascaron.Content.Kit/build/estilo/tokens.json: copia de la fuente, el estilo por defecto que viaja en el
    paquete para el reemplazo (ADR-0003).

Reemplazo (--estilo): el tokens.json del producto es parcial y se monta sobre el que trae el framework (--base, por
defecto el tokens.json junto a este script o estilo/tokens.json); sólo puede usar nombres del contrato (los del
tokens.json por defecto). Se valida la forma y los pisos de contraste de la marca vigente: si un par no llega, sale con 1
(error de compilación en MSBuild, en formato canónico); con --solo-aviso lo informa como advertencia y sale con 0.
--verificar además prueba el reemplazo con estilo/ejemplos/: el alternativo pasa y cambia la salida; el que no llega a
los pisos falla.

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
# ADR-0003 — el estilo por defecto y este script viajan en el paquete del Kit (build/estilo/) para el reemplazo.
PAQUETE = DEMO / 'src/UICascaron.Content.Kit/build/estilo/tokens.json'
AVISO = 'GENERADO por Demo/scripts/tokens.py desde Demo/estilo/tokens.json: no se edita a mano.'
GRUPOS = ['forma', 'elevacion', 'movimiento', 'tipografia', 'espacio', 'toque']
EJEMPLOS = DEMO / 'estilo/ejemplos'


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
    # Cada token de color tiene su valor oscuro, y cada opción de marca también (el PO, 20/12/2026, pregunta 5).
    o = t.get('oscuro', {})
    if set(o.get('color', {})) != set(t['color']):
        faltas.append(f'«oscuro.color» no tiene los mismos tokens que «color»: {sorted(set(t["color"]) ^ set(o.get("color", {})))}')
    for clave, op in opciones.items():
        if set(o.get('marca', {}).get(clave, {})) != {k for k in op if k != 'nombre'}:
            faltas.append(f'la opción de marca {clave} no tiene sus valores en «oscuro.marca.{clave}»')
    faltas += [f'«oscuro»: «{k}» = «{v}» no es #RRGGBB' for k, v in
               [*o.get('color', {}).items(), *(kv for m in o.get('marca', {}).values() for kv in m.items())] if not hexa.match(v)]
    if set(o.get('elevacion', {})) != set(t['elevacion']):
        faltas.append('«oscuro.elevacion» no tiene las mismas sombras que «elevacion»')
    nombres = set(t['color']) | {k for op in opciones.values() for k in op if k != 'nombre'}
    faltas += [f'el par {fg} sobre {bg} nombra un token que no existe' for fg, bg, _ in t['contraste'] if {fg, bg} - nombres]
    return faltas


def marca(t, clave):
    return {k: v for k, v in t['marca']['opciones'][clave].items() if k != 'nombre'}


def colores(t, clave=None, oscuro=False):
    clave = clave or t['marca']['vigente']
    if oscuro:   # El PO, 20/12/2026 (pregunta 5): el oscuro es del framework, con el mismo contrato de colores.
        return {**t['oscuro']['color'], **t['oscuro']['marca'].get(clave, {})}
    return {**t['color'], **marca(t, clave)}


def css(t, aviso=AVISO):
    v = t['marca']['vigente']
    lineas = [f'/* {aviso}', f'   Tokens {t["version"]} de UICascaron. Marca vigente: «{v}» ({t["marca"]["opciones"][v]["nombre"]}).',
              '   Tema claro: sin atributo. El oscuro: html[data-theme="dark"], que pone js/tema.js (Guia-De-Estilo.md). */', '',
              ':root {']
    for k, val in colores(t).items():
        lineas.append(f'    --{k}: {val};')
    for g in GRUPOS:
        lineas.append('')
        lineas += [f'    --{k}: {val};' for k, val in t[g].items()]
    lineas += ['}', '', '/* Tema oscuro: los mismos nombres con los valores de «oscuro» (colores y sombras). */',
               'html[data-theme="dark"] {', '    color-scheme: dark;']
    lineas += [f'    --{k}: {val};' for k, val in colores(t, oscuro=True).items()]
    lineas += [f'    --{k}: {val};' for k, val in t['oscuro']['elevacion'].items()]
    return '\n'.join(lineas + ['}', ''])


def pascal(k):
    return ''.join(p[:1].upper() + p[1:] for p in k.split('-'))


def numero(v):
    """Una medida CSS como número de XAML (unidades independientes del dispositivo): px tal cual, rem por 16."""
    if v.endswith('rem'):
        return f'{float(v[:-3]) * 16:g}'
    return v.removesuffix('px')


def xaml(t, aviso=AVISO, clase='UICascaron.Shell.Estilo.Tokens'):
    lineas = ['<?xml version="1.0" encoding="utf-8" ?>', f'<!-- {aviso}',
              '     Los colores y las medidas de los tokens como recursos: {StaticResource Ink}, {StaticResource TapMin}.',
              '     Cada color tiene su par …Oscuro: {AppThemeBinding Light={StaticResource Ink}, Dark={StaticResource InkOscuro}}.',
              '     Las fuentes, las sombras y el easing son de la web y no pasan a XAML. -->',
              '<ResourceDictionary xmlns="http://schemas.microsoft.com/dotnet/2021/maui"',
              '                    xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"',
                    f'                    x:Class="{clase}">']
    lineas += [f'    <Color x:Key="{pascal(k)}">{v}</Color>' for k, v in colores(t).items()]
    lineas += [f'    <Color x:Key="{pascal(k)}Oscuro">{v}</Color>' for k, v in colores(t, oscuro=True).items()]
    for g in ('forma', 'espacio', 'toque'):
        lineas += [f'    <x:Double x:Key="{pascal(k)}">{numero(v)}</x:Double>' for k, v in t[g].items() if v.endswith(('px', 'rem'))]
    lineas += [f'    <x:Double x:Key="{pascal(k)}">{numero(v)}</x:Double>'
               for k, v in t['tipografia'].items() if k.startswith('text')]
    return '\n'.join(lineas + ['</ResourceDictionary>', ''])


def marcas(t):
    lineas = [f'/* {AVISO}', '   Sólo para la maqueta: cada opción de color principal por [data-marca], en cualquier contenedor. */', '']
    for clave, op in t['marca']['opciones'].items():
        lineas.append(f'[data-marca="{clave}"] {{  /* {op["nombre"]} */')
        lineas += [f'    --{k}: {v};' for k, v in marca(t, clave).items()]
        lineas += ['}', f'[data-theme="dark"] [data-marca="{clave}"], [data-theme="dark"][data-marca="{clave}"] {{']
        lineas += [f'    --{k}: {v};' for k, v in t['oscuro']['marca'][clave].items()]
        lineas += ['}', '']
    return '\n'.join(lineas)


def luminancia(hexa):
    r, g, b = (int(hexa.lstrip('#')[i:i + 2], 16) / 255 for i in (0, 2, 4))
    lin = [c / 12.92 if c <= 0.04045 else ((c + 0.055) / 1.055) ** 2.4 for c in (r, g, b)]
    return 0.2126 * lin[0] + 0.7152 * lin[1] + 0.0722 * lin[2]


def contraste(a, b):
    la, lb = sorted((luminancia(a), luminancia(b)), reverse=True)
    return (la + 0.05) / (lb + 0.05)


def faltas_de_contraste(t, mostrar=False, solo_vigente=False):
    faltas = []
    for clave in ([t['marca']['vigente']] if solo_vigente else t['marca']['opciones']):
        # Los mismos pares y pisos en el claro y en el oscuro (AA en texto y controles en los dos temas).
        temas = [(False, clave)] + ([(True, f'{clave} oscuro')] if clave in t.get('oscuro', {}).get('marca', {}) else [])
        for oscuro, nombre in temas:
            c = colores(t, clave, oscuro)
            for fg, bg, piso in t['contraste']:
                if clave != t['marca']['vigente'] and not {fg, bg} & set(marca(t, clave)):
                    continue   # el par no cambia con esta opción: ya se midió con la vigente
                r = contraste(c[fg], c[bg])
                if mostrar:
                    print(f'  [{nombre}] {fg} sobre {bg}: {r:.2f}:1 (piso {piso})')
                if r < piso:
                    faltas.append(f'[{nombre}] {fg} sobre {bg}: {r:.2f}:1, piso {piso}:1')
    return faltas


def montar(base, propio, ruta=''):
    """El estilo del producto sobre el del framework. Devuelve (tokens, faltas): un nombre fuera del contrato es falta."""
    faltas, t = [], json.loads(json.dumps(base))
    for clave, valor in propio.items():
        if clave.startswith('_') or clave == 'version':
            t[clave] = valor
        elif clave == 'contraste':
            t['contraste'] = base['contraste'] + valor   # se suman pares; los del framework no se sacan
        elif clave == 'oscuro':   # el oscuro del producto: sólo nombres del contrato, y opciones de marca nuevas
            for grupo, valores in valor.items():
                if grupo.startswith('_'):
                    continue
                if grupo == 'marca':
                    t['oscuro']['marca'] = {**base['oscuro']['marca'], **valores}
                elif grupo in base['oscuro'] and isinstance(valores, dict):
                    faltas += [f'«oscuro.{grupo}.{k}» no es un token del contrato (ADR-0003)' for k in valores if k not in base['oscuro'][grupo]]
                    t['oscuro'][grupo].update({k: v for k, v in valores.items() if k in base['oscuro'][grupo]})
                else:
                    faltas.append(f'«oscuro.{grupo}» no es un grupo del contrato (ADR-0003)')
        elif clave == 'marca':
            t['marca'] = {'vigente': valor.get('vigente', base['marca']['vigente']),
                          'opciones': {**base['marca']['opciones'], **valor.get('opciones', {})}}
        elif clave in base and isinstance(base[clave], dict):
            for k, v in valor.items():
                if k.startswith('_'):
                    continue
                if k not in base[clave]:
                    faltas.append(f'«{clave}.{k}» no es un token del contrato (ADR-0003)')
                else:
                    t[clave][k] = v
        else:
            faltas.append(f'«{clave}» no es un grupo del contrato (ADR-0003)')
    return t, faltas


def reemplazar(argumentos):
    """--estilo: escribe las salidas del producto. Devuelve el código de salida; los mensajes van en formato canónico."""
    def valor(opcion, defecto=None):
        return argumentos[argumentos.index(opcion) + 1] if opcion in argumentos else defecto
    estilo = pathlib.Path(valor('--estilo'))
    junto = pathlib.Path(__file__).resolve().parent / 'tokens.json'
    base_ruta = pathlib.Path(valor('--base', junto if junto.exists() else FUENTE))
    nivel = 'warning' if '--solo-aviso' in argumentos else 'error'
    try:
        t, faltas = montar(json.loads(base_ruta.read_text(encoding='utf-8')), json.loads(estilo.read_text(encoding='utf-8')))
    except (OSError, ValueError) as e:
        print(f'{estilo}: error UIC0001: no se pudo leer el estilo: {e}')
        return 1
    faltas += faltas_de_forma(t)
    for f in faltas:
        print(f'{estilo}: error UIC0001: {f}')
    if faltas:
        return 1
    aviso = f'GENERADO por tokens.py desde {estilo.name}, el estilo del producto sobre el del framework: no se edita a mano.'
    salidas = {pathlib.Path(valor('--css')): css(t, aviso)} if '--css' in argumentos else {}
    if '--xaml' in argumentos:
        salidas[pathlib.Path(valor('--xaml'))] = xaml(t, aviso, valor('--clase-xaml', 'UICascaron.Shell.Estilo.Tokens'))
    for p, texto in salidas.items():
        if not p.exists() or p.read_text(encoding='utf-8') != texto:   # sin cambios no se toca: no recompila de más
            p.parent.mkdir(parents=True, exist_ok=True)
            p.write_text(texto, encoding='utf-8')
            print(f'tokens: escrito {p}')
    pisos = faltas_de_contraste(t, solo_vigente=True)
    for f in pisos:
        print(f'{estilo}: {nivel} UIC0002: contraste insuficiente {f} (WCAG 2.2 1.4.3 y 1.4.11)')
    return 1 if pisos and nivel == 'error' else 0


def probar_reemplazo(base):
    """La prueba de ADR-0003: el estilo alternativo pasa y cambia la salida; el que no llega a los pisos falla."""
    faltas = []
    defecto_css, defecto_xaml = css(base), xaml(base)
    alt, f1 = montar(base, json.loads((EJEMPLOS / 'estilo-alternativo.json').read_text(encoding='utf-8')))
    f1 += faltas_de_forma(alt) + faltas_de_contraste(alt, solo_vigente=True)
    faltas += [f'estilo-alternativo.json debería pasar: {f}' for f in f1]
    primario = colores(alt)['primario']
    if primario == colores(base)['primario']:
        faltas.append('estilo-alternativo.json no cambia la marca')
    if f'--primario: {primario};' not in css(alt) or css(alt) == defecto_css:
        faltas.append('el reemplazo no cambia la hoja CSS')
    if f'<Color x:Key="Primario">{primario}</Color>' not in xaml(alt) or xaml(alt) == defecto_xaml:
        faltas.append('el reemplazo no cambia el XAML del cascarón')
    malo, f2 = montar(base, json.loads((EJEMPLOS / 'estilo-sin-contraste.json').read_text(encoding='utf-8')))
    if f2 or not faltas_de_contraste(malo, solo_vigente=True):
        faltas.append('estilo-sin-contraste.json debería fallar por contraste y pasó')
    sin_oscuro = json.loads(json.dumps(base))
    sin_oscuro['oscuro']['color'].pop('danger')
    if not faltas_de_forma(sin_oscuro):
        faltas.append('un token de color sin valor oscuro debería fallar y pasó')
    oscuro_bajo, _ = montar(base, {'oscuro': {'color': {'muted': '#3A4A46'}}})
    if not faltas_de_contraste(oscuro_bajo, solo_vigente=True):
        faltas.append('un oscuro sin contraste debería fallar y pasó')
    _, f3 = montar(base, {'color': {'texto-inventado': '#000000'}})
    if not f3:
        faltas.append('un nombre fuera del contrato debería fallar y pasó')
    return faltas


def main():
    if '--estilo' in sys.argv:
        sys.exit(reemplazar(sys.argv))
    t = json.loads(FUENTE.read_text(encoding='utf-8'))
    forma = faltas_de_forma(t)
    for f in forma:
        print(f'tokens: estilo/tokens.json: {f}', file=sys.stderr)
    if forma:
        sys.exit(1)
    salidas = {CSS: css(t), XAML: xaml(t), MARCAS: marcas(t), PAQUETE: FUENTE.read_text(encoding='utf-8')}
    if '--verificar' in sys.argv:
        viejas = [str(p.relative_to(DEMO)) for p, s in salidas.items() if not p.exists() or p.read_text(encoding='utf-8') != s]
        faltas = faltas_de_contraste(t)
        reemplazo = probar_reemplazo(t)
        for p in viejas:
            print(f'tokens: {p} no está al día con estilo/tokens.json (correr scripts/tokens.py)', file=sys.stderr)
        for f in faltas:
            print(f'tokens: contraste insuficiente {f}', file=sys.stderr)
        for f in reemplazo:
            print(f'tokens: reemplazo del estilo (ADR-0003): {f}', file=sys.stderr)
        if viejas or faltas or reemplazo:
            sys.exit(1)
        print(f'tokens: las {len(salidas)} salidas al día, {len(t["contraste"])} pares de contraste en su piso y el reemplazo '
              'probado (el alternativo pasa y cambia CSS y XAML; el sin contraste, un nombre fuera del contrato, un color sin oscuro y un oscuro sin contraste fallan)')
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
