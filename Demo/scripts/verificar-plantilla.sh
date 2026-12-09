#!/usr/bin/env bash
# T1-8 — Comprueba la plantilla empaquetada antes de publicarla: la instancia con un nombre con guion y un dígito,
# mira que el ApplicationId sea válido para Android, que no queden nombres de la plantilla ni de la PoC, que el código
# de cada plataforma siga ahí (#if ANDROID), y compila el contenido de la app contra los paquetes del feed.
#
#   scripts/verificar-plantilla.sh <feed> <carpeta-de-trabajo>
set -euo pipefail
FEED="$(cd "${1:?feed}" && pwd)"
TRABAJO="${2:?carpeta de trabajo}"
mkdir -p "$TRABAJO"
TRABAJO="$(cd "$TRABAJO" && pwd)"
falla() { echo "verificar-plantilla: $*" >&2; exit 1; }

dotnet new install "$(ls "$FEED"/UICascaron.Templates.*.nupkg | head -1)" --force > /dev/null
APP="$TRABAJO/3d-relevamiento-vial"
rm -rf "${APP:?}"
dotnet new uicascaron-app -n 3d-relevamiento-vial -o "$APP" > /dev/null
cd "$APP"

ID=$(sed -n 's:.*<ApplicationId>\(.*\)</ApplicationId>.*:\1:p' src/*.Shell/*.Shell.csproj)
[[ "$ID" =~ ^[a-zA-Z][a-zA-Z0-9_]*(\.[a-zA-Z][a-zA-Z0-9_]*)+$ ]] || falla "ApplicationId inválido para Android: «$ID»"
grep -q "FC_PAQUETE_APP:-$ID}" scripts/guion.sh || falla "el guion no usa el mismo paquete que el .csproj ($ID)"
! grep -rIl 'MiApp\|miappminusculas\|VarianteDeLaPoc\|poc-formulario' . || falla "quedaron nombres de la plantilla o de la PoC (arriba)"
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
dotnet build src/*.Content -c Release -v q -nologo > build.log 2>&1 || { cat build.log; falla "el contenido de la app no compila"; }
dotnet tool restore > /dev/null || falla "no se restaura la herramienta UICascaron.Tools"
echo "plantilla verificada: app «3d-relevamiento-vial» ($ID), contenido compilado, herramienta restaurada"
