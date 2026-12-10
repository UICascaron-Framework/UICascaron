#!/usr/bin/env bash
# R-0001 y R-0013 — Prueba contenedor.sh como en una máquina limpia: con volúmenes nuevos de NuGet y de HOME, con nombre
# propio, que se borran al terminar. Necesita Docker y la imagen de compilación (scripts/imagen.sh).
#
#   scripts/probar-contenedor.sh <paquete de plantillas .nupkg, dentro de la demo>
#   CONTENEDOR=<otro contenedor.sh de la misma carpeta> scripts/probar-contenedor.sh …   (para probar una versión anterior)
#
# R-0001: el volumen nuevo de la caché NuGet se puede escribir con el usuario de quien llama.
# R-0013: lo que instala «dotnet new install» sigue en la llamada siguiente («dotnet new list» lo encuentra).
set -uo pipefail
DEMO="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$DEMO"
PLANTILLA="${1:?paquete de plantillas (.nupkg), con ruta relativa a la demo}"
[ -f "$PLANTILLA" ] || { echo "probar-contenedor: no está $PLANTILLA" >&2; exit 2; }
C="${CONTENEDOR:-scripts/contenedor.sh}"
export FC_NUGET="fc-nuget-prueba-$$" FC_HOME="fc-home-prueba-$$"
trap 'docker volume rm -f "$FC_NUGET" "$FC_HOME" >/dev/null 2>&1 || true' EXIT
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
exit $fallas
