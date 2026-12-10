#!/usr/bin/env bash
# T1-7 — Empaqueta los paquetes del framework (UICascaron.Core, UICascaron.Content.Kit y UICascaron.Tools) en un feed
# local, con la versión de versionado/paquetes.props. Lo usa quien prueba un cambio del framework en un ejemplo sin
# publicarlo (§6.1 del plan); el workflow «Paquetes» hace lo mismo y además publica en GitHub Packages.
#
#   scripts/paquetes.sh [carpeta-del-feed]     (por defecto salida/feed; no se versiona)
#
# Si la máquina no tiene dotnet, corre dentro del contenedor de compilación (scripts/contenedor.sh).
set -euo pipefail
DEMO="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
FEED="${1:-salida/feed}"
cd "$DEMO"
if ! command -v dotnet >/dev/null 2>&1; then
  exec scripts/contenedor.sh bash scripts/paquetes.sh "$FEED"
fi
mkdir -p "$FEED"
for p in src/UICascaron.Core src/UICascaron.Content.Kit tools/UICascaron.Tools tools/UICascaron.Receptor; do
  dotnet pack "$p" -c Release -o "$FEED" -v q -nologo
done
# T1-7b — El paquete de plantillas (uicascaron-app), armado desde el cascarón y el contenido de la PoC.
bash scripts/plantilla.sh "$FEED"
ls -1 "$FEED"/*.nupkg
