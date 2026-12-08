#!/bin/sh
# Build the OSRM car routing graph for Bolivia (MLD algorithm).
#
# Usage:
#   scripts/prepare-osrm.sh [--force]
#
# Steps: download bolivia-latest.osm.pbf from Geofabrik (MD5 verified),
# osrm-extract (car profile) -> osrm-partition -> osrm-customize.
# The graph is built in data/osrm.new and swapped into data/osrm only when it
# is complete, so a running osrm-routed keeps working until it is restarted.
# Without --force the step is skipped when data/osrm/.prepare-complete exists.
#
# Environment (all optional):
#   MAP_DATA_DIR   data directory              (default: map-server/data)
#   OSM_PBF_URL    OSM extract                 (default: Geofabrik Bolivia)
#   OSRM_PROFILE   car.lua path                (default: Homebrew or /opt/car.lua)
#   OSRM_THREADS   threads for extract/partition (default: all CPUs)
# Runs with POSIX sh so the same script works on macOS and in the Docker image.
set -eu

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
DATA_DIR="${MAP_DATA_DIR:-$ROOT/data}"
OSM_PBF_URL="${OSM_PBF_URL:-https://download.geofabrik.de/south-america/bolivia-latest.osm.pbf}"
NAME="bolivia-latest"
TARGET="$DATA_DIR/osrm"
WORK="$DATA_DIR/osrm.new"

if [ "${1:-}" != "--force" ] && [ -f "$TARGET/.prepare-complete" ]; then
  echo "OSRM graph already prepared in $TARGET (use --force to rebuild)."
  exit 0
fi

if [ -z "${OSRM_PROFILE:-}" ]; then
  if command -v brew >/dev/null 2>&1 && [ -f "$(brew --prefix osrm-backend)/share/osrm/profiles/car.lua" ]; then
    OSRM_PROFILE="$(brew --prefix osrm-backend)/share/osrm/profiles/car.lua"
  elif [ -f /opt/car.lua ]; then
    OSRM_PROFILE=/opt/car.lua
  else
    echo "ERROR: car.lua profile not found; set OSRM_PROFILE." >&2
    exit 1
  fi
fi
THREADS="${OSRM_THREADS:-$(getconf _NPROCESSORS_ONLN 2>/dev/null || echo 2)}"

for tool in curl osrm-extract osrm-partition osrm-customize; do
  command -v "$tool" >/dev/null 2>&1 || { echo "ERROR: $tool not found." >&2; exit 1; }
done

md5_of() {
  if command -v md5sum >/dev/null 2>&1; then md5sum "$1" | cut -d' ' -f1; else md5 -q "$1"; fi
}

rm -rf "$WORK"
mkdir -p "$WORK"
cd "$WORK"

echo "==> Downloading $OSM_PBF_URL"
curl -fL --retry 3 --retry-delay 5 -o "$NAME.osm.pbf.part" "$OSM_PBF_URL"
expected="$(curl -fsSL --retry 3 "$OSM_PBF_URL.md5" | cut -d' ' -f1)"
actual="$(md5_of "$NAME.osm.pbf.part")"
if [ "$expected" != "$actual" ]; then
  echo "ERROR: MD5 mismatch for OSM extract (expected $expected, got $actual)." >&2
  exit 1
fi
mv "$NAME.osm.pbf.part" "$NAME.osm.pbf"
echo "    MD5 OK ($actual)"

echo "==> osrm-extract (profile: $OSRM_PROFILE, threads: $THREADS)"
osrm-extract -p "$OSRM_PROFILE" -t "$THREADS" "$NAME.osm.pbf"
echo "==> osrm-partition"
osrm-partition -t "$THREADS" "$NAME.osrm"
echo "==> osrm-customize"
osrm-customize -t "$THREADS" "$NAME.osrm"

rm -f "$NAME.osm.pbf"
date -u +%Y-%m-%dT%H:%M:%SZ > .prepare-complete

# Swap the finished graph into place.
rm -rf "$DATA_DIR/osrm.old"
[ -d "$TARGET" ] && mv "$TARGET" "$DATA_DIR/osrm.old"
mv "$WORK" "$TARGET"
rm -rf "$DATA_DIR/osrm.old"

echo "OSRM graph ready in $TARGET. Restart osrm-routed to load it."
