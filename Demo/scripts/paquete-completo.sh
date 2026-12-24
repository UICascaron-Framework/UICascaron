#!/usr/bin/env bash
# ADR-0004, K2-8 — La regla del paquete completo de punta a punta, contra el receptor didáctico levantado:
#   1. una respuesta con manifiesto de dos adjuntos → paquete «incompleto», faltan los dos;
#   2. el primer adjunto → «incompleto», falta uno; la consulta GET /respuestas/incompletas lo muestra;
#   3. el segundo adjunto → «completo», y GET /respuestas lo cuenta en «completas».
# Uso (desde Demo/): «bash scripts/guion.sh definicion v1» para publicar poc-formulario v1 en salida/canal, el receptor
# levantado con «--canal salida/canal» (con la pieza encendida, que es lo por defecto) y después:
#   bash scripts/paquete-completo.sh [http://127.0.0.1:8099]
# Necesita curl, sha256sum y python3. Sale con 0 si los tres pasos dan lo esperado.
set -euo pipefail
URL="${1:-http://127.0.0.1:8099}"
TMP="$(mktemp -d)"; trap 'rm -rf "$TMP"' EXIT
falla() { echo "FALLA: $*" >&2; exit 1; }
campo() { python3 -c 'import json,sys; d=json.load(sys.stdin); print(eval(sys.argv[1], {}, {"d": d}))' "$1"; }

curl -fsS --retry 60 --retry-all-errors --retry-delay 2 "$URL/salud" >/dev/null || falla "el receptor no contesta en $URL"

hex() { python3 -c 'import secrets; print(secrets.token_hex(16))'; }
A="$(hex)"; B="$(hex)"; CLAVE="paquete-$(hex)"
head -c 3000 /dev/urandom > "$TMP/a"; head -c 1200 /dev/urandom > "$TMP/b"
sha() { sha256sum "$1" | cut -d' ' -f1; }
bytes() { wc -c < "$1" | tr -d ' '; }

cat > "$TMP/envio.json" <<JSON
{"claveIdempotencia":"$CLAVE","encuestaId":"poc-formulario","versionDefinicion":1,"versionContenido":"1.0.0",
 "registradaEn":"2026-12-24T12:00:00Z",
 "valores":{"nombre":"Prueba","edad":30,"medida":10,"motivo":"prueba","etiquetas":["a"]},
 "manifiesto":[{"id":"$A","tipo":"audio/mp4","bytes":$(bytes "$TMP/a"),"sha256":"$(sha "$TMP/a")"},
               {"id":"$B","tipo":"application/octet-stream","bytes":$(bytes "$TMP/b"),"sha256":"$(sha "$TMP/b")"}]}
JSON

R="$(curl -sS -X POST "$URL/respuestas" -H 'Content-Type: application/json' --data-binary @"$TMP/envio.json")"
echo "respuesta: $R"
[ "$(echo "$R" | campo 'd["paquete"]["estado"]')" = incompleto ] || falla "la respuesta no quedó incompleta (¿definición publicada? ¿pieza encendida?)"

R="$(curl -sS -X PUT "$URL/respuestas/$CLAVE/adjuntos/$A" -H 'Content-Type: audio/mp4' --data-binary @"$TMP/a")"
echo "primer adjunto: $R"
[ "$(echo "$R" | campo 'd["paquete"]["estado"]+" "+",".join(d["paquete"]["faltan"])')" = "incompleto $B" ] || falla "después del primero tenía que faltar sólo $B"

R="$(curl -sS "$URL/respuestas/incompletas")"
echo "incompletas: $R"
[ "$(echo "$R" | campo "[i['faltan'] for i in d if i['clave']=='$CLAVE'][0][0]")" = "$B" ] || falla "la vista de incompletos no muestra el faltante"

R="$(curl -sS -X PUT "$URL/respuestas/$CLAVE/fotos/$B" -H 'Content-Type: application/octet-stream' --data-binary @"$TMP/b")"
echo "segundo adjunto: $R"
[ "$(echo "$R" | campo 'd["paquete"]["estado"]')" = completo ] || falla "con el segundo tenía que quedar completo"

R="$(curl -sS "$URL/respuestas")"
[ "$(echo "$R" | campo "any(c['clave']=='$CLAVE' for c in d['completas'])")" = True ] || falla "GET /respuestas no la cuenta en completas"
echo "OK: incompleto → falta uno → completo, y cuenta en «completas»"
