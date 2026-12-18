#!/usr/bin/env bash
# Corre un comando dentro del contenedor de compilación de la demo, con la demo montada en /work.
#
#   scripts/contenedor.sh dotnet build UICascaron.Demo.SinMaui.slnf
#   scripts/contenedor.sh dotnet test tests/UICascaron.Core.Tests
#
# Por qué un contenedor: la máquina de quien corre la demo no necesita tener .NET ni el workload de
# Android. La imagen sale de la receta versionada contenedor/Dockerfile (P11, «cómo se corre»: SDK 10.0.400,
# workload set 10.0.400.1 con maui-android 10.0.20, JDK 17, SDK de Android, python3 y openssl). Si la imagen no
# existe, este script la construye (la primera vez tarda varios minutos) y la etiqueta fc-demo-build:<huella>, donde
# la huella son los primeros 12 caracteres del sha256 de la receta: si la receta cambia, se construye otra.
#
# Variables que se pueden cambiar:
#   FC_IMAGEN   imagen de compilación          (por defecto la de la receta; otra imagen sólo para pruebas)
#   FC_NUGET    volumen Docker de caché NuGet   (por defecto fc-nuget; se crea si falta)
#   FC_HOME     volumen Docker del HOME         (por defecto fc-home; se crea si falta). R-0013: lo que se instala en
#               el HOME (por ejemplo, «dotnet new install») sigue ahí en la llamada siguiente
#   FC_VOLUMENES_PROPIOS  otros volúmenes que el comando monta (con FC_DOCKER) y que tienen que ser de quien llama
#   R-0001: los volúmenes nacen de root y el contenedor corre con -u uid:gid. Al crearlos se les da ese dueño y se
#   etiquetan (uicascaron.dueno). Uno sin la etiqueta, de una versión anterior, se revisa y se corrige en cada llamada
#   (un contenedor corto, también los archivos ocultos); «docker volume rm» lo recrea etiquetado. Uno con la etiqueta de
#   otro usuario no se toca: se pide un volumen propio (FC_NUGET, FC_HOME).
#   Las etiquetas de FC_DOCKER (--label, -l, --label-file) van también a ese contenedor corto.
#   FC_NOMBRE   nombre del contenedor           (por defecto ${FC_PREFIJO:-fc-demo}-<pid>)
#   FC_DOCKER   opciones extra para docker run  (por ejemplo «-p 8099:8099»)
#   GITHUB_PACKAGES_TOKEN, GITHUB_PACKAGES_USUARIO  si están definidas, pasan al contenedor POR NOMBRE (el valor no
#               queda en la línea de comandos): las usa el nuget.config de una app hecha con la plantilla (T1-8).
set -euo pipefail

if [ "$#" -eq 0 ]; then
  echo "uso: $0 <comando> [argumentos]   (ej.: $0 dotnet build UICascaron.Demo.SinMaui.slnf)" >&2
  exit 2
fi

DEMO="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
# R-0020: imagen.sh se llama con bash, así corre aunque le falte el permiso de ejecución.
IMAGEN="${FC_IMAGEN:-$(bash "$DEMO/scripts/imagen.sh")}"
NUGET="${FC_NUGET:-fc-nuget}"
NOMBRE="${FC_NOMBRE:-${FC_PREFIJO:-fc-demo}-$$}"

HOGAR="${FC_HOME:-fc-home}"
DUENO="$(id -u):$(id -g)"
# Las etiquetas de FC_DOCKER (--label) van también al contenedor corto que corrige el dueño de un volumen: quien reparte
# la máquina por etiquetas lo reconoce como parte de la misma llamada.
ETIQUETAS=()
set -- ${FC_DOCKER:-} -- "$@"
while [ "$1" != -- ]; do
  case $1 in
    --label | -l | --label-file) ETIQUETAS+=("$1" "$2"); shift 2 ;;
    --label=* | --label-file=*) ETIQUETAS+=("$1"); shift ;;
    *) shift ;;
  esac
done
shift
volumen_propio() {
  local v=$1
  if ! docker volume inspect "$v" >/dev/null 2>&1; then
    docker volume create --label "uicascaron.dueno=$DUENO" "$v" >/dev/null
  else
    local dueno
    dueno="$(docker volume inspect -f '{{ index .Labels "uicascaron.dueno" }}' "$v" 2>/dev/null)"
    [ "$dueno" = "$DUENO" ] && return 0
    if [ -n "$dueno" ] && [ "$dueno" != "<no value>" ]; then
      echo "contenedor.sh: el volumen «$v» es de $dueno y vos sos $DUENO: usá uno propio (FC_NUGET, FC_HOME o FC_VOLUMENES_PROPIOS)" >&2
      exit 1
    fi
  fi
  docker run --rm ${ETIQUETAS[@]+"${ETIQUETAS[@]}"} -u 0 -v "$v":/v --entrypoint sh "$IMAGEN" -c \
    'u=${1%:*}; g=${1#*:}; find /v \( ! -uid "$u" -o ! -gid "$g" \) -exec chown -h "$1" {} +' _ "$DUENO"
}
volumen_propio "$NUGET"
volumen_propio "$HOGAR"
for v in ${FC_VOLUMENES_PROPIOS:-}; do volumen_propio "$v"; done

# Se corre con el usuario de quien llama, para que bin/ y obj/ queden a su nombre y se puedan borrar.
# HOME va a su volumen (R-0013): ese usuario puede no existir dentro de la imagen, y así lo que se instala en el HOME
# sigue en la llamada siguiente. La caché NuGet va a su propio volumen.
# shellcheck disable=SC2086
exec docker run --rm --name "$NOMBRE" \
  -u "$(id -u):$(id -g)" \
  -e HOME=/home/fc \
  -e DOTNET_CLI_HOME=/home/fc \
  -e NUGET_PACKAGES=/nuget/packages \
  -e DOTNET_CLI_TELEMETRY_OPTOUT=1 \
  -e DOTNET_NOLOGO=1 \
  ${GITHUB_PACKAGES_TOKEN:+-e GITHUB_PACKAGES_TOKEN} ${GITHUB_PACKAGES_USUARIO:+-e GITHUB_PACKAGES_USUARIO} \
  -v "$NUGET":/nuget \
  -v "$HOGAR":/home/fc \
  -v "$DEMO":/work \
  -w /work \
  ${FC_DOCKER:-} \
  "$IMAGEN" "$@"
