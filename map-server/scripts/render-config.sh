#!/bin/sh
# Render the nginx config and the map styles for one environment.
#
# Usage:
#   scripts/render-config.sh OUTPUT_DIR
#
# Outputs:
#   OUTPUT_DIR/map-server.conf        nginx http-context include
#   OUTPUT_DIR/styles/bright.json     styles with {{MAP_BASE_URL}} replaced
#   OUTPUT_DIR/styles/dark.json
#
# Environment:
#   MAP_BASE_URL     required; public base URL, http(s)://host[:port][/path]
#                    (a trailing slash is removed)
#   CORS_ORIGINS     `*` or comma-separated http(s) origins   (default: *)
#   LISTEN_PORT      nginx listen port                       (default: 8090)
#   TILES_DIR        tiles directory                         (default: map-server/data/tiles)
#   DEMO_DIR         demo directory                          (default: map-server/demo)
#   OSRM_UPSTREAM    OSRM host:port                          (default: 127.0.0.1:5050)
#   PHOTON_UPSTREAM  Photon host:port                        (default: 127.0.0.1:2322)
#   RESOLVER         DNS resolver for upstream names, e.g. 127.0.0.11 in Docker
#                    (default: empty = no resolver directive)
#   TEMPLATE_DIR     directory with map-server.conf.template (default: map-server/nginx)
#   STYLES_SRC_DIR   directory with style templates          (default: map-server/styles)
# POSIX sh + sed only (busybox compatible) so it also runs in nginx:alpine.
set -eu

ROOT="$(cd "$(dirname "$0")/.." && pwd)"

die() {
  echo "render-config: ERROR: $*" >&2
  exit 1
}

[ $# -eq 1 ] && [ -n "$1" ] || die "usage: render-config.sh OUTPUT_DIR"
OUT="$1"

NL='
'
# Reject newlines and characters that could break nginx syntax or sed.
check_safe() { # name value
  # shellcheck disable=SC1003
  case "$2" in
    *"$NL"* | *'"'* | *"'"* | *'\'* | *'$'* | *';'* | *'{'* | *'}'* | *'|'* | *'&'* | *'#'* | *'`'*)
      die "$1 contains unsafe characters: $2" ;;
  esac
}

matches() { # value ERE
  printf '%s\n' "$1" | grep -Eq "$2"
}

abs_path() { # path -> absolute path (not required to exist)
  case "$1" in
    /*) printf '%s' "$1" ;;
    *) printf '%s/%s' "$(pwd)" "$1" ;;
  esac
}

# --- MAP_BASE_URL -----------------------------------------------------------
MAP_BASE_URL="${MAP_BASE_URL:-}"
[ -n "$MAP_BASE_URL" ] || die "MAP_BASE_URL is required (e.g. http://localhost:8090)"
check_safe MAP_BASE_URL "$MAP_BASE_URL"
while :; do
  case "$MAP_BASE_URL" in
    */) MAP_BASE_URL="${MAP_BASE_URL%/}" ;;
    *) break ;;
  esac
done
matches "$MAP_BASE_URL" '^https?://[A-Za-z0-9]([A-Za-z0-9.-]*[A-Za-z0-9])?(:[0-9]{1,5})?(/[A-Za-z0-9._~%/-]*)?$' \
  || die "MAP_BASE_URL must be an http(s) URL like https://maps.example.com (got: $MAP_BASE_URL)"

# --- CORS_ORIGINS -----------------------------------------------------------
CORS_ORIGINS="${CORS_ORIGINS:-*}"
check_safe CORS_ORIGINS "$CORS_ORIGINS"
CORS_ORIGINS="$(printf '%s' "$CORS_ORIGINS" | tr -d ' \t')"
if [ "$CORS_ORIGINS" = "*" ]; then
  CORS_MAP_ENTRIES='    default "*";'
else
  [ -n "$CORS_ORIGINS" ] || die "CORS_ORIGINS must be '*' or a comma-separated list of origins"
  CORS_MAP_ENTRIES='    default "";'
  old_ifs="$IFS"
  IFS=','
  set -f # no pathname expansion of entries such as '*'
  for origin in $CORS_ORIGINS; do
    origin="${origin%/}"
    matches "$origin" '^https?://[A-Za-z0-9]([A-Za-z0-9.-]*[A-Za-z0-9])?(:[0-9]{1,5})?$' \
      || die "CORS_ORIGINS entry must be an origin like https://app.example.com (got: '$origin')"
    CORS_MAP_ENTRIES="$CORS_MAP_ENTRIES$NL    \"$origin\" \"$origin\";"
  done
  IFS="$old_ifs"
  set +f
fi

# --- Listen port, directories, upstreams --------------------------------------
LISTEN_PORT="${LISTEN_PORT:-8090}"
matches "$LISTEN_PORT" '^[0-9]{1,5}$' && [ "$LISTEN_PORT" -ge 1 ] && [ "$LISTEN_PORT" -le 65535 ] \
  || die "LISTEN_PORT must be a port number 1-65535 (got: $LISTEN_PORT)"

TILES_DIR="${TILES_DIR:-$ROOT/data/tiles}"
DEMO_DIR="${DEMO_DIR:-$ROOT/demo}"
val=""
for var in TILES_DIR DEMO_DIR; do
  eval "val=\${$var}"
  check_safe "$var" "$val"
done
TILES_DIR="$(abs_path "${TILES_DIR%/}")"
DEMO_DIR="$(abs_path "${DEMO_DIR%/}")"
[ -d "$TILES_DIR" ] || echo "render-config: WARN: TILES_DIR does not exist yet: $TILES_DIR" >&2
[ -d "$DEMO_DIR" ] || echo "render-config: WARN: DEMO_DIR does not exist yet: $DEMO_DIR" >&2

OSRM_UPSTREAM="${OSRM_UPSTREAM:-127.0.0.1:5050}"
PHOTON_UPSTREAM="${PHOTON_UPSTREAM:-127.0.0.1:2322}"
for var in OSRM_UPSTREAM PHOTON_UPSTREAM; do
  eval "val=\${$var}"
  matches "$val" '^[A-Za-z0-9]([A-Za-z0-9.-]*[A-Za-z0-9])?:[0-9]{1,5}$' \
    || die "$var must be host:port (got: $val)"
done

RESOLVER="${RESOLVER:-}"
if [ -n "$RESOLVER" ]; then
  matches "$RESOLVER" '^[A-Za-z0-9.:]+( [A-Za-z0-9.:]+)*$' \
    || die "RESOLVER must be one or more space-separated DNS server addresses (got: $RESOLVER)"
  RESOLVER_DIRECTIVE="    resolver $RESOLVER valid=10s ipv6=off;"
else
  RESOLVER_DIRECTIVE=""
fi

TEMPLATE_DIR="${TEMPLATE_DIR:-$ROOT/nginx}"
STYLES_SRC_DIR="${STYLES_SRC_DIR:-$ROOT/styles}"
TEMPLATE="$TEMPLATE_DIR/map-server.conf.template"
[ -f "$TEMPLATE" ] || die "template not found: $TEMPLATE"
for style in bright dark; do
  [ -f "$STYLES_SRC_DIR/$style.json" ] || die "style template not found: $STYLES_SRC_DIR/$style.json"
done

# --- Render -----------------------------------------------------------------
mkdir -p "$OUT/styles" || die "cannot create $OUT/styles"
OUT="$(cd "$OUT" && pwd)"
STYLES_DIR="$OUT/styles"
check_safe OUTPUT_DIR "$OUT"

# Whole-line tokens are expanded by the shell loop (multi-line values);
# inline tokens by sed. Validated values contain no '|', '&' or '\'.
tmp="$OUT/map-server.conf.tmp"
while IFS= read -r line || [ -n "$line" ]; do
  trimmed="$(printf '%s' "$line" | tr -d ' \t')"
  case "$trimmed" in
    __CORS_MAP_ENTRIES__) printf '%s\n' "$CORS_MAP_ENTRIES" ;;
    __RESOLVER_DIRECTIVE__) [ -z "$RESOLVER_DIRECTIVE" ] || printf '%s\n' "$RESOLVER_DIRECTIVE" ;;
    *) printf '%s\n' "$line" ;;
  esac
done < "$TEMPLATE" | sed \
  -e "s|__LISTEN_PORT__|$LISTEN_PORT|g" \
  -e "s|__TILES_DIR__|$TILES_DIR|g" \
  -e "s|__DEMO_DIR__|$DEMO_DIR|g" \
  -e "s|__STYLES_DIR__|$STYLES_DIR|g" \
  -e "s|__OSRM_UPSTREAM__|$OSRM_UPSTREAM|g" \
  -e "s|__PHOTON_UPSTREAM__|$PHOTON_UPSTREAM|g" \
  > "$tmp"
if grep -q '__[A-Z_]*__' "$tmp"; then
  rm -f "$tmp"
  die "unreplaced token left in rendered config"
fi
mv "$tmp" "$OUT/map-server.conf"

for style in bright dark; do
  sed -e "s|{{MAP_BASE_URL}}|$MAP_BASE_URL|g" "$STYLES_SRC_DIR/$style.json" > "$STYLES_DIR/$style.json.tmp"
  mv "$STYLES_DIR/$style.json.tmp" "$STYLES_DIR/$style.json"
done

echo "render-config: rendered $OUT/map-server.conf and $STYLES_DIR/{bright,dark}.json (MAP_BASE_URL=$MAP_BASE_URL, CORS_ORIGINS=$CORS_ORIGINS)"
