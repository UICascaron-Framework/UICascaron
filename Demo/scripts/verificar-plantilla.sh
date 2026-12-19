#!/usr/bin/env bash
# T1-8 — Comprueba la plantilla empaquetada antes de publicarla: la instancia con un nombre con guion y un dígito,
# mira que el ApplicationId sea válido para Android, que no queden nombres de la plantilla ni de la PoC, que el código
# de cada plataforma siga ahí (#if ANDROID), y compila el contenido de la app contra los paquetes del feed.
# T1-8c — Y lo que encontró una guía de estudio con la 0.1.2: el guion de la app encuentra sus proyectos y arma
# el canal con un nombre con guion (R-0007), las pantallas del cascarón no traen «UICascaron» fijo (R-0008) y la
# receta del contenedor es un archivo, también dentro del paquete (R-0010).
# T1-8e — Y que el contenido sin Listo de la app no avise «Listo» (R-0012): lleva el AssemblyMetadata que lee Content.Kit.
# T1-12 — Y que el contenido publicado traiga la hoja de tokens del paquete.
# R-0009 — Y que la app traiga el receptor didáctico como herramienta local y que sirva.
# R-0020 — Y que los guiones de la app salgan con permiso de ejecución y corran aunque no lo tengan.
#
#   scripts/verificar-plantilla.sh <feed> <carpeta-de-trabajo>
set -euo pipefail
FEED="$(cd "${1:?feed}" && pwd)"
TRABAJO="${2:?carpeta de trabajo}"
mkdir -p "$TRABAJO"
TRABAJO="$(cd "$TRABAJO" && pwd)"
falla() { echo "verificar-plantilla: $*" >&2; exit 1; }

VERSION="$(sed -n 's:.*<VersionDePaquetes>\(.*\)</VersionDePaquetes>.*:\1:p' "$(dirname "${BASH_SOURCE[0]}")/../versionado/paquetes.props")"
PLANTILLA="$FEED/UICascaron.Templates.$VERSION.nupkg"
[ -f "$PLANTILLA" ] || falla "no está $PLANTILLA en el feed (la versión sale de versionado/paquetes.props)"
# R-0010: NuGet tomaba como carpeta el PackagePath de un archivo sin extensión y lo anidaba.
python3 - "$PLANTILLA" <<'PY2' || falla "el paquete de plantillas anida archivos (R-0010)"
import sys,zipfile
anidados=[n for n in zipfile.ZipFile(sys.argv[1]).namelist() if n.startswith('content/') and n.count('uicascaron-app/')>1]
for n in anidados: print('anidado en el paquete:', n)
sys.exit(1 if anidados else 0)
PY2
dotnet new install "$PLANTILLA" --force > /dev/null
APP="$TRABAJO/3d-relevamiento-vial"
rm -rf "${APP:?}"
# Sin --allow-scripts y con la entrada cerrada: si una acción posterior preguntara algo, fallaría acá.
dotnet new uicascaron-app -n 3d-relevamiento-vial -o "$APP" < /dev/null > "$TRABAJO/dotnet-new.log" 2>&1 \
  || { cat "$TRABAJO/dotnet-new.log"; falla "«dotnet new uicascaron-app» falló"; }
cd "$APP"

# R-0020: «dotnet new» crea los archivos sin el permiso de ejecución que traen en el paquete. La acción posterior chmod
# de la plantilla se lo da a scripts/*.sh. Los guiones se llaman entre sí con bash, así que corren aunque les falte: se
# prueban sin la x, con un docker de mentira que anota la llamada (ni construye la imagen ni corre un contenedor).
r0020=()
sin_x="$(find scripts -name '*.sh' ! -perm -u+x | sort | tr '\n' ' ')"
[ -z "$sin_x" ] || r0020+=("«dotnet new» dejó sin permiso de ejecución: ${sin_x}(no corrió la acción posterior chmod)")
falso="$TRABAJO/docker-de-mentira"
rm -rf "${falso:?}" && mkdir -p "$falso"
cat > "$falso/docker" <<'SH'
#!/usr/bin/env bash
# La imagen y los volúmenes «existen» y son de quien llama; cada llamada queda anotada.
echo "$*" >> "$(dirname "$0")/llamadas"
if [ "$1 $2 ${3:-}" = "volume inspect -f" ]; then echo "$(id -u):$(id -g)"; fi
exit 0
SH
chmod +x "$falso/docker"
chmod -x scripts/*.sh
for guion in "contenedor.sh dotnet --version" "guion.sh claves"; do
  : > "$falso/llamadas"
  rc=0
  # Sin FC_IMAGEN ni FC_CONTENEDOR del entorno: la prueba pasa por contenedor.sh e imagen.sh.
  # shellcheck disable=SC2086 # el guion y sus argumentos
  PATH="$falso:$PATH" env -u FC_IMAGEN -u FC_CONTENEDOR bash scripts/$guion > "$TRABAJO/r0020.log" 2>&1 || rc=$?
  if [ "$rc" != 0 ]; then
    motivo=""
    [ "$rc" != 126 ] || motivo=": un guion llama a otro como ejecutable"
    r0020+=("«bash scripts/$guion» sin la x salió con $rc$motivo: $(tail -n 3 "$TRABAJO/r0020.log" | tr '\n' ' ')")
  elif ! grep -q '^run .*fc-demo-build:' "$falso/llamadas"; then
    r0020+=("«bash scripts/$guion» no llegó a «docker run» con la imagen de compilación")
  fi
done
chmod +x scripts/*.sh
[ "${#r0020[@]}" = 0 ] || falla "$(printf '%s; ' "${r0020[@]}")(R-0020)"

ID=$(sed -n 's:.*<ApplicationId>\(.*\)</ApplicationId>.*:\1:p' src/*.Shell/*.Shell.csproj)
[[ "$ID" =~ ^[a-zA-Z][a-zA-Z0-9_]*(\.[a-zA-Z][a-zA-Z0-9_]*)+$ ]] || falla "ApplicationId inválido para Android: «$ID»"
grep -q "FC_PAQUETE_APP:-$ID}" scripts/guion.sh || falla "el guion no usa el mismo paquete que el .csproj ($ID)"
! grep -rIl 'MiApp\|NombreDeLaAppTalCual\|miappminusculas\|VarianteDeLaPoc\|poc-formulario' . || falla "quedaron nombres de la plantilla o de la PoC (arriba)"
# R-0007: el nombre va tal cual (con guion) en todo lo que nombra carpetas o se muestra; nunca la forma con guion bajo.
! grep -rIl '3d_relevamiento_vial' . || falla "quedó el nombre con guion bajo (arriba): no coincide con las carpetas (R-0007)"
grep -q '<ApplicationTitle>3d-relevamiento-vial</ApplicationTitle>' src/*.Shell/*.Shell.csproj || falla "ApplicationTitle no es el nombre de la app"
for variable in FC_CONTENIDO FC_CASCARON; do
  ruta=$(sed -n "s/^[A-Z]*=\"\\\${$variable:-\(.*\)}\"$/\1/p" scripts/guion.sh)
  [ -n "$ruta" ] && [ -d "$ruta" ] || falla "el guion usa «$ruta» por defecto para $variable y esa carpeta no existe (R-0007)"
done
# R-0008: las pantallas del cascarón muestran el nombre de la app (ApplicationTitle), no uno fijo.
! grep -rnE 'Title="UICascaron"|Text="UICascaron"|"UICascaron · ' src/*.Shell --include=*.xaml --include=*.cs || falla "el cascarón muestra «UICascaron» fijo (arriba, R-0008)"
# R-0010: la receta del contenedor de compilación es un archivo.
[ -f contenedor/Dockerfile ] || falla "contenedor/Dockerfile no es un archivo: la app no puede armar su contenedor (R-0010)"
# El estilo propio (<UICascaronEstilo>) genera sus tokens con scripts/tokens.py (Shell/Estilo/EstiloDelCascaron.targets).
[ -f scripts/tokens.py ] || falla "scripts/tokens.py no llegó a la app: EstiloDelCascaron.targets lo busca cuando la app declara <UICascaronEstilo>"
grep -q '#if ANDROID' src/*.Shell/Bitacora.cs || falla "dotnet new borró los #if ANDROID del cascarón"
! grep -q 'ProjectReference' src/*/*.csproj || falla "la app tiene ProjectReference"

# El contenido compila con los paquetes recién armados (el feed local en lugar de GitHub Packages).
cp "$FEED"/*.nupkg . 2>/dev/null || true
mkdir -p feed-local && mv ./*.nupkg feed-local/
python3 - <<'PY'
import pathlib,re
p=pathlib.Path('nuget.config'); t=p.read_text()
t=t.replace('<!-- <add key="local" value="feed-local" /> -->','<add key="local" value="feed-local" />')
t=t.replace('<!-- <packageSource key="local"><package pattern="UICascaron.*" /></packageSource> -->','<packageSource key="local"><package pattern="UICascaron.*" /></packageSource>')
t=re.sub(r'\s*<add key="uicascaron"[^>]*/>','',t); t=re.sub(r'\s*<packageSource key="uicascaron">.*?</packageSource>','',t,flags=re.S)
t=re.sub(r'\s*<packageSourceCredentials>.*?</packageSourceCredentials>','',t,flags=re.S)
p.write_text(t)
PY
# La navegación inferior de la app generada trae sólo Inicio: con menos de dos destinos la barra no se dibuja ni deja
# hueco (app.css). Si el layout queda así, la regla tiene que haber llegado.
destinos=$(grep -c 'class="fc-nav__enlace"' src/*.Content/Layout/MainLayout.razor || true)
if [ "${destinos:-0}" -lt 2 ]; then
  grep -qF '.fc-nav:not(:has(> :nth-child(2)))' src/*.Content/wwwroot/css/app.css \
    || falla "la navegación inferior tiene $destinos destino(s) y app.css no la oculta: una barra de un solo destino no lleva a ningún lado"
fi
dotnet build src/*.Content -c Release -v q -nologo > build.log 2>&1 || { cat build.log; falla "el contenido de la app no compila"; }
dotnet tool restore > /dev/null || falla "no se restauran las herramientas locales (uicascaron y uicascaron-receptor)"
# R-0007: el guion de la app, con sus valores por defecto, arma el canal con la herramienta del paquete. Corre con el
# .NET de la máquina (FC_CONTENEDOR=env): la imagen de compilación no se construye en la verificación.
for paso in claves "publicar v1" firmar semilla verificar; do
  # shellcheck disable=SC2086 # «publicar v1» son dos argumentos
  FC_CONTENEDOR=env bash scripts/guion.sh $paso > guion.log 2>&1 || { cat guion.log; falla "«guion.sh $paso» falló en la app"; }
done
ls semilla/indice.json > /dev/null || falla "la semilla no tiene índice"
# R-0009: «guion.sh servir» de la app usa la herramienta local uicascaron-receptor (paquete UICascaron.Receptor). Acá se
# levanta con el .NET de la máquina, en un puerto libre de loopback, y se le pide /salud.
grep -q '"uicascaron-receptor"' .config/dotnet-tools.json || falla "la app no declara la herramienta uicascaron-receptor: «guion.sh servir» no tiene receptor (R-0009)"
puerto=$(python3 -c 'import socket; s=socket.socket(); s.bind(("127.0.0.1", 0)); print(s.getsockname()[1])')
dotnet tool run uicascaron-receptor --urls "http://127.0.0.1:$puerto" --canal salida/canal --datos salida/receptor-prueba > receptor.log 2>&1 &
receptor=$!
trap 'kill "$receptor" 2>/dev/null || true' EXIT
sano=""
for _ in $(seq 1 40); do
  python3 -c 'import sys, urllib.request; urllib.request.urlopen(sys.argv[1], timeout=2)' "http://127.0.0.1:$puerto/salud" 2>/dev/null && { sano=1; break; }
  sleep 1
done
kill "$receptor" 2>/dev/null || true; wait "$receptor" 2>/dev/null || true
trap - EXIT
[ -n "$sano" ] || { cat receptor.log; falla "el receptor de la app (uicascaron-receptor) no respondió /salud (R-0009)"; }
# T1-12: la hoja de tokens llega con el paquete Content.Kit de esta versión; sin ella, app.css queda sin valores.
[ -n "$(find salida/publicacion -path '*_content/UICascaron.Content.Kit/css/tokens.css' | head -1)" ] \
  || falla "el contenido publicado no trae _content/UICascaron.Content.Kit/css/tokens.css: ¿el paquete Content.Kit es de esta versión?"
# R-0012: «publicar sin-listo» deja en el ensamblado de la app el AssemblyMetadata «ContenidoSinListo», que la app recibe
# por el .targets del paquete UICascaron.Content.Kit (build/). Sin él, el contenido sin Listo avisa «Listo» y la vuelta
# atrás no se dispara. «publicar v1» no lo deja. El valor del atributo va en UTF-8: se busca como texto.
base=$(sed -n 's/.*"version" *: *"\([^"]*\)".*/\1/p' versionado/contenido.json)
sl=$(echo "$base" | awk -F. '{ printf "%d.%d.0\n", $1, $2 + 2 }')
FC_CONTENEDOR=env bash scripts/guion.sh publicar sin-listo > guion.log 2>&1 || { cat guion.log; falla "«guion.sh publicar sin-listo» falló en la app"; }
con_marca() { grep -rlas --include='3d-relevamiento-vial.Content.*' ContenidoSinListo "salida/publicacion/contenido-$1" | head -1 || true; }
[ -n "$(con_marca "$sl")" ] || falla "el contenido sin-listo ($sl) no lleva el AssemblyMetadata «ContenidoSinListo»: avisaría «Listo» (R-0012)"
[ -z "$(con_marca "$base")" ] || falla "el contenido v1 ($base) lleva «ContenidoSinListo» (R-0012)"
echo "plantilla verificada: app «3d-relevamiento-vial» ($ID), guiones con x y sin depender de ella (R-0020), contenido compilado, herramienta restaurada, canal armado con el guion de la app, sin-listo marcado (R-0012), receptor de la app sano (R-0009)"
