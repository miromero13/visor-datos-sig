#!/bin/sh
# Run the Photon API on 0.0.0.0:2322 using the index imported by photon-prepare.
# Only Nginx is published; Photon is reachable on the internal compose network.
set -eu

DATA_DIR="${MAP_DATA_DIR:-/data}/photon"
if [ ! -f "$DATA_DIR/.import-complete" ]; then
  echo "ERROR: Photon index not found in $DATA_DIR (run photon-prepare first)." >&2
  exit 1
fi

# shellcheck disable=SC2086
exec java ${JAVA_OPTS:--Xmx2g} -jar "$PHOTON_JAR" serve \
  -data-dir "$DATA_DIR" \
  -listen-ip 0.0.0.0 \
  -listen-port "${PHOTON_PORT:-2322}"
