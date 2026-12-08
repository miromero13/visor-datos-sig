#!/bin/sh
# Container entrypoint for the photon-prepare service.
# Imports the Photon index once; set MAP_FORCE_REBUILD=true to re-import it
# (e.g. to load a fresh dump), then set it back to false.
set -eu

case "${MAP_FORCE_REBUILD:-false}" in
  true | TRUE | 1 | yes) set -- --force ;;
  *) set -- ;;
esac

exec /opt/map-server/scripts/prepare-photon.sh "$@"
