#!/usr/bin/env bash
# ADR-0005 en borrador — Prueba de punta a punta de la configuración en el receptor de la demo: lo levanta con
# una copia de scripts/configuracion-de-prueba, pide la configuración del equipo, manda un acuse, lee la vista por
# equipo y borra la excepción del equipo para ver que el número de versión sube (K2-4).
# Corre dentro del contenedor de compilación: scripts/contenedor.sh bash scripts/probar-configuracion.sh
set -euo pipefail
PUERTO="${PUERTO:-18731}"
DATOS="$(mktemp -d)"
cp -r scripts/configuracion-de-prueba "$DATOS/config"
dotnet build tools/UICascaron.Receptor -v q -nologo | grep -E " error |Advertencias|Errores" || true
dotnet run --no-build --project tools/UICascaron.Receptor -- --urls "http://127.0.0.1:$PUERTO" \
  --configuracion "$DATOS/config" --datos "$DATOS" --referencias referencias >"$DATOS/receptor.log" 2>&1 &
RECEPTOR=$!
trap 's=$?; [ $s -ne 0 ] && tail -n 15 "$DATOS/receptor.log"; kill $RECEPTOR 2>/dev/null || true; rm -rf "$DATOS"' EXIT
for _ in $(seq 1 60); do curl -fs "http://127.0.0.1:$PUERTO/salud" >/dev/null && break; sleep 0.5; done
falla() { echo "FALLA: $1"; exit 1; }
CAPA="$(curl -fs "http://127.0.0.1:$PUERTO/referencias/configuracion?instalacion=equipo-1&cuenta=ana")"
echo "configuración: $CAPA"
VERSION="$(grep -o '"version":{"epoca":[0-9]*,"numero":[0-9]*}' <<<"$CAPA")" || falla "versión"
EPOCA="$(grep -o '"epoca":[0-9]*' <<<"$VERSION")"
grep -q '"numero":1}' <<<"$VERSION" || falla "primera versión del equipo: número 1"
grep -q "$VERSION" <<<"$(curl -fs "http://127.0.0.1:$PUERTO/referencias/configuracion?instalacion=equipo-1")" || falla "sin cambios, la misma versión"
grep -q '"clave":"sync.red","valor":"solo_wifi"' <<<"$CAPA" || falla "la excepción del equipo va primera (K2-16)"
grep -q '"clave":"envio.appCerrada","valor":true,"modo":"fijo"' <<<"$CAPA" || falla "un fijo de todos gana a un sugerido del equipo (K2-1)"
curl -fs -X POST -H 'Content-Type: application/json' "http://127.0.0.1:$PUERTO/referencias/configuracion/acuse" -d \
  '{"instalacion":"equipo-1","cuenta":"ana",'"$VERSION"',"estado":"aplicada","clavesDesconocidas":["x.nueva"],"clavesQueNoRigen":[],"volverASugeridoAplicados":[],"volverASugeridoIgnorados":[],"elecciones":[{"clave":"ui.tema","valor":"oscuro","fecha":"2026-12-24T10:00:00+00:00"}]}' \
  || falla "acuse"
VISTA="$(curl -fs "http://127.0.0.1:$PUERTO/referencias/configuracion/equipos")"
echo "vista: $VISTA"
grep -q '"estado":"Aplicado"' <<<"$VISTA" || falla "estado Aplicado"
grep -q '"clave":"x.nueva"[^}]*"estado":"No rige"' <<<"$VISTA" || falla "estado No rige"
grep -q '"sinContactoDesde":"' <<<"$VISTA" || falla "sin contacto desde"
OTRO="$(curl -fs "http://127.0.0.1:$PUERTO/referencias/configuracion?instalacion=equipo-2&cuenta=ana")"
grep -q '"eleccionesDeLaCuenta":\[{"clave":"ui.tema"' <<<"$OTRO" || falla "las elecciones de la cuenta viajan a otro equipo (K2-22)"
grep -q "$EPOCA,\"numero\":1}" <<<"$OTRO" || falla "equipo sin excepción: la época del receptor y su número 1"
rm "$DATOS/config/equipo-1.json"
SIN="$(curl -fs "http://127.0.0.1:$PUERTO/referencias/configuracion?instalacion=equipo-1")"
echo "sin la excepción: $SIN"
grep -q "$EPOCA,\"numero\":2}" <<<"$SIN" || falla "se borra la excepción y el número sube (K2-4)"
grep -q '"clave":"sync.red","valor":"solo_wifi"' <<<"$SIN" && falla "sin la excepción no queda su valor"
curl -fs "http://127.0.0.1:$PUERTO/referencias/demo-inexistente" >/dev/null && falla "la ruta de conjuntos sigue respondiendo 404" || true
echo "OK: configuración de punta a punta"
