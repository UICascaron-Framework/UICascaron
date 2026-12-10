#!/usr/bin/env bash
# Prueba el contenido Blazor en un navegador headless con el PUENTE SIMULADO, sin cascarón ni teléfono.
#
#   src/UICascaron.Content/Testing/probar-en-navegador.sh [carpeta-de-capturas]
#
# Pasos:
#   1. publica las tres variantes del contenido (v1 = versionado/contenido.json, v2 = 1.1.0 y sin-listo = 1.2.0 con
#      -p:ContenidoSinListo=true, R-0012) con scripts/contenedor.sh;
#   2. en el contenedor de Playwright, sirve cada variante con Testing/puente-simulado.js en lugar de
#      _framework/hybridwebview.js y recorre las pantallas (Testing/recorrido.mjs);
#   3. deja capturas contenido-navegador-*.png, cada una con su .txt de tres líneas.
# Sale con código 1 si alguna comprobación falla.
#
# Qué NO prueba: el cascarón real, el WebView de Android ni el transporte de HybridWebView. Eso es la
# integración en el teléfono.
#
# Dónde corre: en la CI de GitHub (workflow «Navegador», runner de GitHub). playwright-core se instala con versión
# exacta y sin scripts de instalación, en un volumen descartable del runner; no se instala en las máquinas propias.
#
# Variables:
#   FC_TRABAJO     carpeta para lo publicado (por defecto salida/contenido-navegador dentro de la demo; no se versiona)
#   FC_PLAYWRIGHT  imagen de Playwright (por defecto mcr.microsoft.com/playwright:v1.62.1-noble)
#   FC_NPM         volumen Docker donde se instala playwright-core una sola vez (por defecto fc-npm)
#   FC_SIN_PUBLICAR=1  salta el paso 1 y usa lo ya publicado en FC_TRABAJO (para repetir sólo el recorrido)
set -euo pipefail

CONTENIDO="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
DEMO="$(cd "$CONTENIDO/../.." && pwd)"
TRABAJO="${FC_TRABAJO:-$DEMO/salida/contenido-navegador}"
CAPTURAS="${1:-$TRABAJO/capturas}"
# T1-8: la imagen por digest, no sólo por etiqueta (la etiqueta se puede mover).
IMAGEN="${FC_PLAYWRIGHT:-mcr.microsoft.com/playwright:v1.62.1-noble@sha256:dcc5531e97840b9b5e794f2814476b21571c5124a3fca2267d73041f56e7580e}"
NPM="${FC_NPM:-fc-npm}"
VERSION_PLAYWRIGHT=1.62.1

mkdir -p "$TRABAJO" "$CAPTURAS"
TRABAJO="$(cd "$TRABAJO" && pwd)"
CAPTURAS="$(cd "$CAPTURAS" && pwd)"

if [ "${FC_SIN_PUBLICAR:-0}" != 1 ]; then
echo "== 1. Publicar v1, v2 y sin-listo del contenido"
# Se recompila entera cada variante (--no-incremental): la v2 cambia una constante de compilación.
# Con dotnet en la máquina (el runner de la CI) se compila ahí; si no, dentro del contenedor de compilación.
# T1-8: con pipefail y el estado del build conservado, una compilación que falla corta la prueba.
PUBLICAR='
  set -eo pipefail
  P=src/UICascaron.Content
  compilar() { dotnet build $P -c Release --no-incremental "$@" > /tmp/build.log 2>&1 || { cat /tmp/build.log; exit 1; }; grep -E "Advertencia|Errores" /tmp/build.log || true; }
  compilar
  dotnet publish $P -c Release --no-build -o "$0/v1" | tail -1
  compilar -p:ContenidoVersion=1.1.0
  dotnet publish $P -c Release --no-build -p:ContenidoVersion=1.1.0 -o "$0/v2" | tail -1
  compilar -p:ContenidoVersion=1.2.0 -p:ContenidoSinListo=true
  dotnet publish $P -c Release --no-build -p:ContenidoVersion=1.2.0 -p:ContenidoSinListo=true -o "$0/sl" | tail -1
'
if command -v dotnet >/dev/null 2>&1; then
  (cd "$DEMO" && bash -c "$PUBLICAR" "$TRABAJO")
else
  FC_DOCKER="-v $TRABAJO:/trabajo" "$DEMO/scripts/contenedor.sh" bash -c "$PUBLICAR" /trabajo
fi
fi

for v in v1 v2 sl; do
  [ -f "$TRABAJO/$v/wwwroot/index.html" ] || { echo "falta $TRABAJO/$v: publicá de nuevo (sin FC_SIN_PUBLICAR)" >&2; exit 1; }
done

echo "== 2. Recorrido en Chromium headless con el puente simulado"
if ! docker volume inspect "$NPM" >/dev/null 2>&1; then
  # Un volumen nuevo es de root: se le da a quien corre la prueba, que es quien instala ahí.
  docker volume create "$NPM" >/dev/null
  docker run --rm -v "$NPM":/npm "$IMAGEN" chown "$(id -u):$(id -g)" /npm
fi
docker run --rm --name "fc-content-navegador-$$" --ipc=host \
  -u "$(id -u):$(id -g)" -e HOME=/tmp \
  -e PLAYWRIGHT_BROWSERS_PATH=/ms-playwright \
  -e PLAYWRIGHT_CORE=/npm/node_modules/playwright-core \
  -e V1=/trabajo/v1/wwwroot -e V2=/trabajo/v2/wwwroot -e V3=/trabajo/sl/wwwroot \
  -e SIM=/pruebas/puente-simulado.js -e DEFINICIONES=/definiciones -e SALIDA=/capturas \
  -v "$NPM":/npm \
  -v "$CONTENIDO/Testing":/pruebas:ro \
  -v "$DEMO/definiciones":/definiciones:ro \
  -v "$TRABAJO":/trabajo:ro \
  -v "$CAPTURAS":/capturas \
  "$IMAGEN" bash -c "
    set -e
    [ -d /npm/node_modules/playwright-core ] || npm install --silent --ignore-scripts --prefix /npm playwright-core@$VERSION_PLAYWRIGHT
    node /pruebas/recorrido.mjs
  "

echo "== Capturas en $CAPTURAS"
