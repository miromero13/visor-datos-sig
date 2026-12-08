#!/bin/sh
# Container entrypoint for the osrm-prepare service.
# Builds the OSRM graph once; set MAP_FORCE_REBUILD=true to rebuild it
# (e.g. to load fresh OSM data), then set it back to false.
set -eu

case "${MAP_FORCE_REBUILD:-false}" in
  true | TRUE | 1 | yes) set -- --force ;;
  *) set -- ;;
esac

exec /opt/map-server/scripts/prepare-osrm.sh "$@"
