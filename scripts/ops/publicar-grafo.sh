#!/bin/sh
# Copia un archivo de grafo de alerta-build (con su manifiesto) al volumen alerta-grafo-data, que la API monta solo
# lectura en /app/grafo. Sirve para volver a poner un grafo ya registrado en ArchivosGrafo, por ejemplo al restaurar
# desde un respaldo o al recrear el volumen. La carga normal la hace alerta-build-en-red.sh con --output /grafo/...
# Comprueba el SHA-256 contra el manifiesto y no pisa un archivo existente con otro contenido (la API verifica la
# suma de ArchivosGrafo y no carga un archivo distinto).
#
# Uso: COMPOSE_PROJECT=<proyecto> scripts/ops/publicar-grafo.sh <archivo.graph> [<archivo.graph>.manifest.json]
set -eu
. "$(dirname "$0")/comun.sh"

requerir_comando docker sha256sum grep cut basename
requerir_proyecto
archivo=${1:-}
[ -n "$archivo" ] && [ -f "$archivo" ] || fallar "indicá el archivo de grafo"
manifiesto=${2:-$archivo.manifest.json}
[ -f "$manifiesto" ] || fallar "falta el manifiesto $manifiesto"
nombre=$(basename "$archivo")
validar_nombre "$nombre"
suma=$(sha256sum "$archivo" | cut -d' ' -f1)
grep -qi "$suma" "$manifiesto" || fallar "el SHA-256 del archivo no aparece en $manifiesto"

volumen=$(volumen_de alerta-grafo-data)
existente=$(docker run --rm --network none -v "$volumen:/grafo:ro" alpine:3.22 \
    sh -c 'if [ -f "/grafo/$1" ]; then sha256sum "/grafo/$1" | cut -d" " -f1; fi' sh "$nombre")
if [ -n "$existente" ]; then
    [ "$existente" = "$suma" ] || fallar "ya hay otro /app/grafo/$nombre con distinto contenido; publicá con otro nombre"
    printf 'Ya estaba publicado: %s (%s)\n' "$nombre" "$suma"
    exit 0
fi

docker run --rm -i --network none -v "$volumen:/grafo" alpine:3.22 \
    sh -c 'set -e; cat > "/grafo/.$1.tmp"; chmod 0644 "/grafo/.$1.tmp"; mv "/grafo/.$1.tmp" "/grafo/$1"' sh "$nombre" < "$archivo"
copiado=$(docker run --rm --network none -v "$volumen:/grafo:ro" alpine:3.22 sh -c 'sha256sum "/grafo/$1" | cut -d" " -f1' sh "$nombre")
[ "$copiado" = "$suma" ] || fallar "la copia en el volumen no coincide con el archivo"

docker run --rm -i --network none -v "$volumen:/grafo" alpine:3.22 \
    sh -c 'set -e; cat > "/grafo/.$1.tmp"; chmod 0644 "/grafo/.$1.tmp"; mv "/grafo/.$1.tmp" "/grafo/$1"' sh "$nombre.manifest.json" < "$manifiesto"

printf 'Publicado %s (%s). La API lo toma en la próxima recarga si es el vigente de ArchivosGrafo.\n' "$nombre" "$suma"
