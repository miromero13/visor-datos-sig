#!/bin/sh
# Entrypoint for the map-server Nginx image.
# Renders the Nginx config and the styles for MAP_BASE_URL with the same
# renderer used locally (scripts/render-config.sh), then runs the command
# (by default: nginx -g 'daemon off;').
set -eu

: "${MAP_BASE_URL:?MAP_BASE_URL is required (e.g. https://maps.devhooh.com)}"

CONF_DIR=/etc/nginx/conf.d

# The stock default.conf would also listen on port 80; only our server block stays.
rm -f "$CONF_DIR/default.conf"

# Writes $CONF_DIR/map-server.conf (included by nginx.conf in the http context)
# and $CONF_DIR/styles/{bright,dark}.json.
/opt/map-server/scripts/render-config.sh "$CONF_DIR"

if [ ! -f "${TILES_DIR:-/srv/map/tiles}/bolivia.pmtiles" ]; then
  echo "WARNING: ${TILES_DIR:-/srv/map/tiles}/bolivia.pmtiles not found;" \
    "upload the tiles (scripts/upload-data.sh) and check the tiles bind mount." >&2
fi

if [ "${1:-}" = "nginx" ]; then
  nginx -t
fi

exec "$@"
