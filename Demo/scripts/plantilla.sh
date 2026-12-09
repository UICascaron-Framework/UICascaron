#!/usr/bin/env bash
# T1-7b — Arma el contenido de la plantilla «uicascaron-app» en salida/plantilla/content/uicascaron-app y empaqueta
# UICascaron.Templates en el feed (por defecto salida/feed). No se versiona una copia del cascarón: se toma de
# src/UICascaron.Shell, y el contenido mínimo, del de la PoC sin lo que es de la PoC (Formulario, Actas, la variante v2).
#
#   scripts/plantilla.sh [carpeta-del-feed]
#
# La app generada usa los paquetes con la versión de versionado/paquetes.props.
set -euo pipefail
DEMO="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
FEED="${1:-salida/feed}"
cd "$DEMO"
if ! command -v dotnet >/dev/null 2>&1; then
  exec scripts/contenedor.sh bash scripts/plantilla.sh "$FEED"
fi
VERSION="$(sed -n 's:.*<VersionDePaquetes>\(.*\)</VersionDePaquetes>.*:\1:p' versionado/paquetes.props)"
BASE=salida/plantilla/content
P="$BASE/uicascaron-app"
rm -rf "${BASE:?}" && mkdir -p "$P"

copiar() {  # copiar <origen> <destino>: sin bin/ ni obj/
  mkdir -p "$2"
  (cd "$1" && find . -type f -not -path './bin/*' -not -path './obj/*' -not -path './Testing/*' -print0) |
    while IFS= read -r -d '' f; do mkdir -p "$2/$(dirname "$f")"; cp "$1/$f" "$2/$f"; done
}

# Raíz: la receta de compilación, los guiones, el versionado y la configuración.
cp -r plantilla/.template.config "$P/"
cp -r plantilla/raiz/. "$P/"
cp global.json "$P/"
mkdir -p "$P/scripts" "$P/contenedor" "$P/versionado" "$P/semilla" "$P/claves" "$P/definiciones"
cp scripts/contenedor.sh scripts/imagen.sh "$P/scripts/"
cp contenedor/Dockerfile "$P/contenedor/"
cp versionado/contenido.json versionado/puente.json versionado/version-cascaron.props "$P/versionado/"
touch "$P/semilla/.gitkeep" "$P/claves/.gitkeep" "$P/definiciones/.gitkeep"
python3 - "$P" "$VERSION" <<'PY'
import pathlib,re,sys
P=pathlib.Path(sys.argv[1]); version=sys.argv[2]
# Directory.Build.props: el de la demo, más la versión de los paquetes de UICascaron.
dbp=pathlib.Path('Directory.Build.props').read_text(encoding='utf-8')
dbp=dbp.replace('</Project>', f'''  <!-- La versión de los paquetes de UICascaron que usa esta app (un solo número para los tres). -->
  <PropertyGroup>
    <VersionUICascaron>{version}</VersionUICascaron>
  </PropertyGroup>

</Project>''')
(P/'Directory.Build.props').write_text(dbp,encoding='utf-8')
herr=(P/'.config/dotnet-tools.json'); herr.write_text(herr.read_text(encoding='utf-8').replace('"0.1.0"', f'"{version}"'),encoding='utf-8')
# El guion: el del framework, con los proyectos de la app.
g=pathlib.Path('scripts/guion.sh').read_text(encoding='utf-8')
g=g.replace('${FC_CONTENIDO:-src/UICascaron.Content}','${FC_CONTENIDO:-src/MiApp.Content}')
g=g.replace('${FC_CASCARON:-src/UICascaron.Shell}','${FC_CASCARON:-src/MiApp.Shell}')
g=g.replace('${FC_PAQUETE_APP:-com.uicascaron.demo}','${FC_PAQUETE_APP:-com.uicascaron.miappminusculas}')
(P/'scripts/guion.sh').write_text(g,encoding='utf-8')
PY
chmod +x "$P"/scripts/*.sh

# El contenedor nativo: src/UICascaron.Shell con el paquete UICascaron.Core en vez del proyecto.
copiar src/UICascaron.Shell "$P/src/MiApp.Shell"
mv "$P/src/MiApp.Shell/UICascaron.Shell.csproj" "$P/src/MiApp.Shell/MiApp.Shell.csproj"
python3 - "$P/src/MiApp.Shell" <<'PY'
import pathlib,re,sys
S=pathlib.Path(sys.argv[1]); p=S/'MiApp.Shell.csproj'; t=p.read_text(encoding='utf-8')
t=t.replace('<ProjectReference Include="../UICascaron.Core/UICascaron.Core.csproj" />',
            '<PackageReference Include="UICascaron.Core" Version="$(VersionUICascaron)" />')
t=t.replace('<ApplicationTitle>UICascaron</ApplicationTitle>','<ApplicationTitle>MiApp</ApplicationTitle>')
t=t.replace('<ApplicationId>com.uicascaron.demo</ApplicationId>','<ApplicationId>com.uicascaron.miappminusculas</ApplicationId>')
assert 'UICascaron.Core.csproj' not in t
p.write_text(t,encoding='utf-8')
# Las acciones de la app: ninguna de ejemplo de negocio; la app agrega las suyas.
a=S/'Hosting/AccionesDeLaApp.cs'; s=a.read_text(encoding='utf-8')
i=s.index('/// <summary>\n/// Las acciones de la PoC mínima')
s=s[:i]+'''/// <summary>
/// Las acciones del negocio de esta app. Cada una con su clase según la red (SoloLocal, Encolable,
/// EncolableConDatosVigentes, SoloEnLinea o SoloWiFi) y, si hace falta, sus requisitos (datos de referencia vigentes,
/// outbox vacío). El contenido las ejecuta con BridgeClient.EjecutarAccionAsync («acciones.ejecutar»).
/// </summary>
public static class AccionesDeLaPoc
{
    public static AccionesDeLaApp Declarar() => new(
    [
        // new("pedidos.enviar", ClaseDeAccion.Encolable, [], "Enviar un pedido: sin red se guarda y sale cuando vuelva."),
    ]);
}
'''
a.write_text(s,encoding='utf-8')
PY

# El contenido: el de la PoC, sin lo que es de la PoC.
copiar src/UICascaron.Content "$P/src/MiApp.Content"
mv "$P/src/MiApp.Content/UICascaron.Content.csproj" "$P/src/MiApp.Content/MiApp.Content.csproj"
rm -f "$P/src/MiApp.Content/Pages/"*.razor "$P/src/MiApp.Content/VarianteDeLaPoc.cs"
cp plantilla/contenido/Inicio.razor "$P/src/MiApp.Content/Pages/Inicio.razor"
python3 - "$P/src/MiApp.Content" <<'PY'
import pathlib,re,sys
C=pathlib.Path(sys.argv[1]); p=C/'MiApp.Content.csproj'; t=p.read_text(encoding='utf-8')
t=re.sub(r'\s*<!-- T1-7 — La parte del contenido que es del framework.*?-->', '', t, flags=re.S)
t=t.replace('<ProjectReference Include="../UICascaron.Core/UICascaron.Core.csproj" />','')
t=t.replace('<ProjectReference Include="../UICascaron.Content.Kit/UICascaron.Content.Kit.csproj" />',
            '<PackageReference Include="UICascaron.Content.Kit" Version="$(VersionUICascaron)" />')
t=t.replace('<_Parameter2>UICascaron PoC</_Parameter2>','<_Parameter2>MiApp</_Parameter2>')
assert 'ProjectReference' not in t, 'quedó un ProjectReference'
p.write_text(t,encoding='utf-8')
m=C/'Layout/MainLayout.razor'; s=m.read_text(encoding='utf-8')
s=s.replace('        <NavLink class="fc-nav__enlace" href="formulario">Formulario</NavLink>\n','')
s=s.replace('        <NavLink class="fc-nav__enlace" href="actas">Actas</NavLink>\n','')
s=s.replace('VarianteDeLaPoc.ConNovedades ? "fc-cabecera--novedades" : ""','""')
m.write_text(s,encoding='utf-8')
PY
grep -rl 'VarianteDeLaPoc\|Actas\|poc-formulario' "$P/src/MiApp.Content" --include=*.razor --include=*.cs | sed 's/^/aviso: queda algo de la PoC en /' || true

# El paquete de plantillas.
mkdir -p "$FEED"
dotnet pack plantilla/UICascaron.Templates.csproj -c Release -o "$FEED" -p:Version="$VERSION" -v q -nologo
ls -1 "$FEED"/UICascaron.Templates.*.nupkg
