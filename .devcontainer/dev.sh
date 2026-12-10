#!/usr/bin/env bash
# =====================================================================================================================
# dev.sh — el devcontainer de UICascaron sin editor: la misma imagen y el mismo montaje que abre VS Code, para la
#          terminal, para un agente y para quien no usa VS Code.
#
#   .devcontainer/dev.sh up               construye la imagen si falta y levanta el contenedor (si ya existía, lo recrea)
#   .devcontainer/dev.sh exec <comando>   corre un comando adentro, desde la raíz del repo (lo levanta si hace falta)
#   .devcontainer/dev.sh prueba           la compuerta de los PR, como la CI: Demo/scripts/ci-local.sh --hasta 4
#   .devcontainer/dev.sh down             apaga y borra el contenedor; la caché NuGet queda en su volumen
#
# Ejemplos:
#   .devcontainer/dev.sh exec bash                                         una terminal adentro
#   .devcontainer/dev.sh exec dotnet build Demo/UICascaron.Demo.SinMaui.slnf -c Release
#   .devcontainer/dev.sh exec adb connect <máquina>:<puerto>               el emulador o el teléfono, por red
#
# Variables:
#   DEV_NOMBRE   nombre del contenedor           (por omisión uicascaron-dev)
#   DEV_NUGET    volumen de la caché NuGet       (por omisión uicascaron-dev-nuget, el mismo de devcontainer.json)
#   DEV_DOCKER   opciones extra para docker run  (por ejemplo «--cpus 8 --memory 12g», etiquetas o la red)
#   FC_BASE_REF  la rama de destino de «prueba»  (por omisión origin/main, como ci-local.sh); pasa al contenedor
#
# La imagen se etiqueta uicascaron-dev:<huella>-<uid>-<gid>: la huella son los primeros 12 caracteres del sha256 del
# Dockerfile, así que si la receta cambia se construye otra. «prueba» empieza diciendo la imagen (con su id) y el
# comando que corre, para que su salida sirva de evidencia.
# =====================================================================================================================
set -euo pipefail

AQUI="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
RAIZ="$(dirname "$AQUI")"
ADENTRO="/workspaces/$(basename "$RAIZ")"
NOMBRE="${DEV_NOMBRE:-uicascaron-dev}"
NUGET="${DEV_NUGET:-uicascaron-dev-nuget}"
ETIQUETA="uicascaron.dev.raiz"
PRUEBA=(bash Demo/scripts/ci-local.sh --hasta 4)

USUARIO="$(id -u)"; GRUPO="$(id -g)"
if [ "$USUARIO" = 0 ]; then
  echo "dev.sh: corrélo con tu usuario, no como root: la imagen usa tu UID para que bin/ y obj/ sigan siendo tuyos" >&2
  exit 2
fi
IMAGEN="uicascaron-dev:$(sha256sum "$AQUI/Dockerfile" | cut -c1-12)-$USUARIO-$GRUPO"

imagen() {
  if ! docker image inspect "$IMAGEN" >/dev/null 2>&1; then
    echo "dev.sh: no existe $IMAGEN; se construye desde .devcontainer/Dockerfile (la primera vez tarda varios minutos)" >&2
    docker build --build-arg USER_UID="$USUARIO" --build-arg USER_GID="$GRUPO" -t "$IMAGEN" "$AQUI" >&2
  fi
}

# 0 si el contenedor existe y es de este clon; 1 si no existe. Si existe y es de otro clon (u otra cosa), no se toca.
propio() {
  local raiz
  raiz="$(docker inspect -f "{{index .Config.Labels \"$ETIQUETA\"}}" "$NOMBRE" 2>/dev/null)" || return 1
  if [ "$raiz" != "$RAIZ" ]; then
    echo "dev.sh: ya hay un contenedor «$NOMBRE» que no es de este clon («${raiz:-sin etiqueta}»): no se toca." >&2
    echo "        Elegí otro nombre con DEV_NOMBRE." >&2
    exit 3
  fi
}

cmd_up() {
  imagen
  if propio; then docker rm -f "$NOMBRE" >/dev/null; fi
  # --init: la señal de «docker stop» llega a un proceso que la atiende, y el contenedor se apaga sin esperar.
  # shellcheck disable=SC2086
  docker run -d --init --name "$NOMBRE" --label "$ETIQUETA=$RAIZ" \
    -v "$RAIZ":"$ADENTRO" -v "$NUGET":/nuget -w "$ADENTRO" \
    ${DEV_DOCKER:-} "$IMAGEN" sleep infinity >/dev/null
  echo "dev.sh: «$NOMBRE» arriba con $IMAGEN; el repo está en $ADENTRO" >&2
}

# Levanta el contenedor si no está corriendo, o si corre con una imagen que ya no es la de la receta.
asegurar() {
  if propio && [ "$(docker inspect -f '{{.State.Running}}' "$NOMBRE")" = true ]; then
    local actual
    actual="$(docker inspect -f '{{.Config.Image}}' "$NOMBRE")"
    [ "$actual" = "$IMAGEN" ] && return 0
    echo "dev.sh: «$NOMBRE» corre con $actual y la receta pide $IMAGEN: se recrea" >&2
  fi
  cmd_up
}

cmd_exec() {
  [ "$#" -gt 0 ] || { echo "uso: $0 exec <comando> [argumentos]" >&2; exit 2; }
  asegurar
  local tty=(-i)
  if [ -t 0 ] && [ -t 1 ]; then tty=(-it); fi
  docker exec "${tty[@]}" -w "$ADENTRO" "$NOMBRE" "$@"
}

cmd_prueba() {
  asegurar
  echo "imagen: $IMAGEN ($(docker image inspect -f '{{.Id}}' "$IMAGEN"))"
  local base=()
  if [ -n "${FC_BASE_REF:-}" ]; then base=(-e "FC_BASE_REF=$FC_BASE_REF"); fi
  echo "comando: ${PRUEBA[*]}${FC_BASE_REF:+ (FC_BASE_REF=$FC_BASE_REF)}"
  docker exec "${base[@]}" -w "$ADENTRO" "$NOMBRE" "${PRUEBA[@]}"
}

cmd_down() {
  if propio; then
    docker rm -f "$NOMBRE" >/dev/null
    echo "dev.sh: «$NOMBRE» apagado; la caché NuGet sigue en el volumen $NUGET" >&2
  else
    echo "dev.sh: no hay un contenedor «$NOMBRE»" >&2
  fi
}

case "${1:-}" in
  up)     cmd_up ;;
  exec)   shift; cmd_exec "$@" ;;
  prueba) cmd_prueba ;;
  down)   cmd_down ;;
  *)      sed -n '2,25p' "$0" >&2; exit 2 ;;
esac
