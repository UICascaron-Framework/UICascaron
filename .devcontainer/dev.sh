#!/usr/bin/env bash
# =====================================================================================================================
# dev.sh — el devcontainer de UICascaron sin editor: la misma receta y el mismo montaje que abre VS Code, para la
#          terminal, para un agente y para quien no usa VS Code.
#
#   .devcontainer/dev.sh up               construye la imagen si falta y levanta el contenedor (si ya existía, lo recrea)
#   .devcontainer/dev.sh exec <comando>   corre un comando adentro, desde la raíz del repo
#   .devcontainer/dev.sh prueba           la compuerta de los PR, el mismo comando que la CI (ver PRUEBA, más abajo)
#   .devcontainer/dev.sh down             apaga y borra el contenedor; la caché NuGet y las claves de adb quedan en sus
#                                         volúmenes
#
# Sólo «up» construye y crea. «exec» y «prueba» usan el contenedor que dejó «up»: si está detenido lo arrancan con las
# mismas opciones; si no existe, o la receta cambió, piden correr «up» otra vez. Así los límites y las etiquetas de
# DEV_DOCKER son siempre los del «up», y la salida de «prueba» empieza por la imagen y el comando.
#
# Ejemplos:
#   .devcontainer/dev.sh exec bash                                         una terminal adentro
#   .devcontainer/dev.sh exec dotnet build Demo/UICascaron.Demo.SinMaui.slnf -c Release
#   .devcontainer/dev.sh exec adb connect <máquina>:<puerto>               el emulador o el teléfono, por red
#
# Variables:
#   DEV_NOMBRE   nombre del contenedor           (por omisión uicascaron-dev)
#   DEV_NUGET    volumen de la caché NuGet       (por omisión uicascaron-dev-nuget, el mismo de devcontainer.json)
#   DEV_ADB      volumen de las claves de adb    (por omisión uicascaron-dev-adb, el mismo de devcontainer.json)
#   DEV_DOCKER   opciones extra para docker run  (por ejemplo «--cpus 8 --memory 12g», etiquetas o la red); sólo «up»
#   FC_BASE_REF  la rama de destino de «prueba»  (por omisión origin/main, como ci-local.sh); pasa al contenedor
#
# La imagen se etiqueta uicascaron-dev:<huella>-<uid>-<gid>: la huella son los primeros 12 caracteres del sha256 del
# Dockerfile, así que si la receta cambia se construye otra. Es linux/amd64, como la receta de la demo.
# =====================================================================================================================
set -euo pipefail

AQUI="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
RAIZ="$(dirname "$AQUI")"
ADENTRO="/workspaces/$(basename "$RAIZ")"
NOMBRE="${DEV_NOMBRE:-uicascaron-dev}"
NUGET="${DEV_NUGET:-uicascaron-dev-nuget}"
ADB="${DEV_ADB:-uicascaron-dev-adb}"
ETIQUETA="uicascaron.dev.raiz"
PLATAFORMA="linux/amd64"
# El comando de la compuerta. Tiene que ser el mismo que corre .github/workflows/compuerta.yml: lo controla el paso 0 de
# Demo/scripts/ci-local.sh. Va en una sola línea con esta forma.
PRUEBA=(bash Demo/scripts/ci-local.sh --hasta 4)

USUARIO="$(id -u)"; GRUPO="$(id -g)"
if [ "$USUARIO" = 0 ]; then
  echo "dev.sh: correlo con tu usuario, no como root: la imagen usa tu UID para que bin/ y obj/ sigan siendo tuyos" >&2
  exit 2
fi
IMAGEN="uicascaron-dev:$(sha256sum "$AQUI/Dockerfile" | cut -c1-12)-$USUARIO-$GRUPO"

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

# Si el clon es un worktree, .git es un archivo que apunta al repositorio principal: ese directorio también se monta, en
# la misma ruta, para que git funcione adentro (el paso 0 de la compuerta compara contra la rama de destino).
montaje_git() {
  local comun
  comun="$(cd "$RAIZ" && cd "$(git rev-parse --git-common-dir 2>/dev/null)" 2>/dev/null && pwd)" || return 0
  case "$comun/" in
    "$RAIZ"/*) ;;
    *) printf '%s\n' -v "$comun:$comun" ;;
  esac
}

cmd_up() {
  if ! docker image inspect "$IMAGEN" >/dev/null 2>&1; then
    echo "dev.sh: no existe $IMAGEN; se construye desde .devcontainer/Dockerfile (la primera vez tarda varios minutos)" >&2
    docker build --platform "$PLATAFORMA" --build-arg USER_UID="$USUARIO" --build-arg USER_GID="$GRUPO" \
      -t "$IMAGEN" "$AQUI" >&2
  fi
  if propio; then docker rm -f "$NOMBRE" >/dev/null; fi
  local git_extra=()
  while IFS= read -r linea; do git_extra+=("$linea"); done < <(montaje_git)
  # --init: la señal de «docker stop» llega a un proceso que la atiende, y el contenedor se apaga sin esperar.
  # shellcheck disable=SC2086
  docker run -d --init --platform "$PLATAFORMA" --name "$NOMBRE" --label "$ETIQUETA=$RAIZ" \
    -v "$RAIZ":"$ADENTRO" ${git_extra[@]+"${git_extra[@]}"} \
    -v "$NUGET":/nuget -v "$ADB":/home/dev/.android -w "$ADENTRO" \
    ${DEV_DOCKER:-} "$IMAGEN" sleep infinity >/dev/null
  echo "dev.sh: «$NOMBRE» arriba con $IMAGEN; el repo está en $ADENTRO" >&2
}

# El contenedor que dejó «up», corriendo. No construye ni recrea: eso es de «up».
listo() {
  if ! propio; then
    echo "dev.sh: no hay un contenedor «$NOMBRE»: corré primero «.devcontainer/dev.sh up»" >&2
    exit 4
  fi
  local actual
  actual="$(docker inspect -f '{{.Config.Image}}' "$NOMBRE")"
  if [ "$actual" != "$IMAGEN" ]; then
    echo "dev.sh: «$NOMBRE» es de $actual y la receta ahora pide $IMAGEN: corré «.devcontainer/dev.sh up»" >&2
    exit 4
  fi
  if [ "$(docker inspect -f '{{.State.Running}}' "$NOMBRE")" != true ]; then
    docker start "$NOMBRE" >/dev/null
  fi
}

cmd_exec() {
  [ "$#" -gt 0 ] || { echo "uso: $0 exec <comando> [argumentos]" >&2; exit 2; }
  listo
  local tty=-i
  if [ -t 0 ] && [ -t 1 ]; then tty=-it; fi
  docker exec "$tty" -w "$ADENTRO" "$NOMBRE" "$@"
}

cmd_prueba() {
  listo
  local base="${FC_BASE_REF:-origin/main}"
  echo "imagen: $IMAGEN ($(docker image inspect -f '{{.Id}}' "$IMAGEN"))"
  echo "comando: ${PRUEBA[*]} (base $base)"
  # Sin la rama de destino, el paso 0 compararía contra una base vacía y Gate.Tests pasaría sin comparar.
  if ! docker exec -w "$ADENTRO" "$NOMBRE" git rev-parse -q --verify "$base^{commit}" >/dev/null; then
    echo "dev.sh: adentro del contenedor git no encuentra «$base»: la compuerta compararía contra una base vacía" >&2
    exit 5
  fi
  docker exec ${FC_BASE_REF:+-e "FC_BASE_REF=$FC_BASE_REF"} -w "$ADENTRO" "$NOMBRE" "${PRUEBA[@]}"
}

cmd_down() {
  if propio; then
    docker rm -f "$NOMBRE" >/dev/null
    echo "dev.sh: «$NOMBRE» apagado; la caché NuGet y las claves de adb siguen en $NUGET y $ADB" >&2
  else
    echo "dev.sh: no hay un contenedor «$NOMBRE»" >&2
  fi
}

case "${1:-}" in
  up)     cmd_up ;;
  exec)   shift; cmd_exec "$@" ;;
  prueba) cmd_prueba ;;
  down)   cmd_down ;;
  *)      sed -n '2,31p' "$0" >&2; exit 2 ;;
esac
