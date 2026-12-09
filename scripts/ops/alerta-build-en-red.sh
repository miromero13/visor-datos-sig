#!/bin/sh
# Corre engine/alerta-build (importador de la red vial y de servicios de OSM) dentro de la red Docker del stack, para
# que --load-db llegue al SQL Server interno (sqlserver:1433 no se publica en el host). Usa la misma imagen de Rust
# que las imágenes del stack y el Cargo.lock del repositorio. La cadena de conexión va por la variable de entorno
# ALERTA_BUILD_SQLSERVER (nunca en la línea de comandos) y la clave de sa se lee del contenedor sqlserver.
# ALERTA_BUILD_WORKDIR es la carpeta del host con el .pbf (directorio de trabajo, /trabajo); ahí queda el GeoJSON de
# servicios. El volumen alerta-grafo-data se monta en /grafo: con --output /grafo/<nombre> el grafo y su manifiesto
# quedan publicados ANTES de que --load-db los marque vigentes (alerta-build escribe el archivo y después carga SQL).
#
# Uso (los argumentos van tal cual a alerta-build; las rutas relativas son de ALERTA_BUILD_WORKDIR):
#   COMPOSE_PROJECT=<proyecto> ALERTA_BUILD_WORKDIR=<carpeta> scripts/ops/alerta-build-en-red.sh \
#     --input bolivia-latest.osm.pbf --output /grafo/santa-cruz-AAAAMMDD.graph --osrm-snapshot AAAA-MM-DD \
#     --load-db --published-path santa-cruz-AAAAMMDD.graph
#   COMPOSE_PROJECT=<proyecto> ALERTA_BUILD_WORKDIR=<carpeta> scripts/ops/alerta-build-en-red.sh \
#     servicios --input bolivia-latest.osm.pbf --output servicios.geojson --load-db
set -eu
. "$(dirname "$0")/comun.sh"

requerir_comando docker
requerir_proyecto
[ -n "${ALERTA_BUILD_WORKDIR:-}" ] && [ -d "$ALERTA_BUILD_WORKDIR" ] ||
    fallar "definí ALERTA_BUILD_WORKDIR (carpeta del host con el .pbf)"
raiz=$(cd "$(dirname "$0")/../.." && pwd)
[ -f "$raiz/engine/Cargo.lock" ] || fallar "no encuentro engine/Cargo.lock en $raiz"
trabajo=$(cd "$ALERTA_BUILD_WORKDIR" && pwd)

grafo=$(volumen_de alerta-grafo-data)
sql=$(contenedor_de sqlserver)
red=$(docker inspect -f '{{range $nombre, $v := .NetworkSettings.Networks}}{{println $nombre}}{{end}}' "$sql" | head -n 1)
[ -n "$red" ] || fallar "no encuentro la red del contenedor sqlserver"

clave=$(docker exec "$sql" sh -c 'cat "$MSSQL_SA_PASSWORD_FILE"')
ALERTA_BUILD_SQLSERVER="Server=tcp:sqlserver,1433;Database=VisorDatosSIG;User Id=sa;Password=$clave;Encrypt=true;TrustServerCertificate=true"
unset clave
export ALERTA_BUILD_SQLSERVER

# alerta-build-target: caché de compilación entre corridas (volumen propio, fuera del stack).
docker run --rm --network "$red" -e ALERTA_BUILD_SQLSERVER \
    -e CARGO_TARGET_DIR=/target -v alerta-build-target:/target \
    -v "$raiz/engine:/src/engine:ro" -v "$trabajo:/trabajo" -v "$grafo:/grafo" -w /trabajo \
    rust:1.100.1-bookworm \
    cargo run --release --locked --manifest-path /src/engine/Cargo.toml -p alerta-build -- "$@"
