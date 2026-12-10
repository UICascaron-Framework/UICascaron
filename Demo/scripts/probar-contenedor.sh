#!/usr/bin/env bash
# R-0001 y R-0013 — Prueba contenedor.sh como en una máquina limpia: con volúmenes nuevos de NuGet y de HOME, con nombre
# propio, que se borran al terminar. Necesita Docker y la imagen de compilación (scripts/imagen.sh).
#
#   scripts/probar-contenedor.sh <paquete de plantillas .nupkg, dentro de la demo>
#   CONTENEDOR=<otro contenedor.sh de la misma carpeta> scripts/probar-contenedor.sh …   (para probar una versión anterior)
#
# R-0001: el volumen nuevo de la caché NuGet se puede escribir con el usuario de quien llama.
# R-0013: lo que instala «dotnet new install» sigue en la llamada siguiente («dotnet new list» lo encuentra).
# R-0001, volumen viejo: uno sin etiqueta, con archivos ocultos de root (un HOME usado antes), queda escribible.
# R-0001, volumen ajeno: uno con la etiqueta de otro usuario no se toca; contenedor.sh pide uno propio.
# Las corridas de preparación usan FC_DOCKER (acá, sólo etiquetas o límites) como las de contenedor.sh. Es una prueba
# manual: no la corre ningún workflow, porque necesita la imagen de compilación.
set -uo pipefail
DEMO="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$DEMO"
PLANTILLA="${1:?paquete de plantillas (.nupkg), con ruta relativa a la demo}"
[ -f "$PLANTILLA" ] || { echo "probar-contenedor: no está $PLANTILLA" >&2; exit 2; }
C="${CONTENEDOR:-scripts/contenedor.sh}"
export FC_NUGET="fc-nuget-prueba-$$" FC_HOME="fc-home-prueba-$$"
VIEJO="fc-home-viejo-$$" AJENO="fc-home-ajeno-$$"
trap 'docker volume rm -f "$FC_NUGET" "$FC_HOME" "$VIEJO" "$AJENO" >/dev/null 2>&1 || true' EXIT
fallas=0
if bash "$C" sh -c 'mkdir -p /nuget/packages/prueba && touch /nuget/packages/prueba/escrito'; then
  echo "R-0001: bien: el volumen nuevo de NuGet se escribe con $(id -u):$(id -g)"
else
  echo "R-0001: FALLA: el volumen nuevo de NuGet no se puede escribir"; fallas=1
fi
if bash "$C" dotnet new install "$PLANTILLA" > /dev/null && bash "$C" dotnet new list uicascaron-app > /dev/null; then
  echo "R-0013: bien: la plantilla instalada sigue en la llamada siguiente"
else
  echo "R-0013: FALLA: la plantilla instalada no está en la llamada siguiente"; fallas=1
fi
IMAGEN="$(scripts/imagen.sh)"
docker volume create "$VIEJO" >/dev/null
# shellcheck disable=SC2086
docker run --rm ${FC_DOCKER:-} -u 0 -v "$VIEJO":/v --entrypoint sh "$IMAGEN" -c 'mkdir -p /v/.dotnet && touch /v/.dotnet/de-root'
if FC_HOME="$VIEJO" bash "$C" sh -c 'touch /home/fc/.dotnet/escrito'; then
  echo "R-0001: bien: el volumen viejo, sin etiqueta y con ocultos de root, queda escribible"
else
  echo "R-0001: FALLA: el volumen viejo sigue con archivos de root"; fallas=1
fi
docker volume create --label uicascaron.dueno=4242:4242 "$AJENO" >/dev/null
if FC_HOME="$AJENO" bash "$C" true 2> ajeno.log; then
  echo "R-0001: FALLA: contenedor.sh usó un volumen etiquetado para otro usuario"; fallas=1
elif grep -q 'usá uno propio' ajeno.log; then
  echo "R-0001: bien: un volumen de otro usuario no se toca y se pide uno propio"
else
  echo "R-0001: FALLA: con un volumen ajeno falló por otra cosa: $(head -c 200 ajeno.log)"; fallas=1
fi
rm -f ajeno.log
exit $fallas
