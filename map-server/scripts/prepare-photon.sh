#!/bin/sh
# Download Photon and import the Bolivia geocoding dump.
#
# Usage:
#   scripts/prepare-photon.sh [--force]
#
# The index is imported into data/photon.new and swapped into data/photon only
# when the import succeeds. Without --force the step is skipped when
# data/photon/.import-complete exists.
#
# Environment (all optional):
#   MAP_DATA_DIR       data directory        (default: map-server/data)
#   PHOTON_VERSION     Photon release        (default: 1.0.0)
#   PHOTON_JAR         jar path; downloaded to data/bin when missing
#   PHOTON_DUMP_URL    dump URL              (default: GraphHopper Bolivia dump)
#   PHOTON_LANGUAGES   languages to index    (default: es,en)
#   JAVA_OPTS          JVM options           (default: -Xmx2g)
# Runs with POSIX sh so the same script works on macOS and in the Docker image.
set -eu

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
DATA_DIR="${MAP_DATA_DIR:-$ROOT/data}"
PHOTON_VERSION="${PHOTON_VERSION:-1.0.0}"
PHOTON_JAR="${PHOTON_JAR:-$DATA_DIR/bin/photon-$PHOTON_VERSION.jar}"
PHOTON_JAR_URL="https://github.com/komoot/photon/releases/download/$PHOTON_VERSION/photon-$PHOTON_VERSION.jar"
PHOTON_DUMP_URL="${PHOTON_DUMP_URL:-https://download1.graphhopper.com/public/south-america/bolivia/photon-dump-bolivia-1.0-latest.jsonl.zst}"
PHOTON_LANGUAGES="${PHOTON_LANGUAGES:-es,en}"
JAVA_OPTS="${JAVA_OPTS:--Xmx2g}"
TARGET="$DATA_DIR/photon"
WORK="$DATA_DIR/photon.new"
DUMP="$DATA_DIR/downloads/photon-dump-bolivia.jsonl.zst"

if [ "${1:-}" != "--force" ] && [ -f "$TARGET/.import-complete" ]; then
  echo "Photon index already imported in $TARGET (use --force to rebuild)."
  exit 0
fi

for tool in curl java zstd; do
  command -v "$tool" >/dev/null 2>&1 || { echo "ERROR: $tool not found." >&2; exit 1; }
done

if [ ! -f "$PHOTON_JAR" ]; then
  echo "==> Downloading Photon $PHOTON_VERSION"
  mkdir -p "$(dirname "$PHOTON_JAR")"
  curl -fL --retry 3 --retry-delay 5 -o "$PHOTON_JAR.part" "$PHOTON_JAR_URL"
  mv "$PHOTON_JAR.part" "$PHOTON_JAR"
fi

echo "==> Downloading $PHOTON_DUMP_URL"
mkdir -p "$(dirname "$DUMP")"
curl -fL --retry 3 --retry-delay 5 -o "$DUMP.part" "$PHOTON_DUMP_URL"
zstd -t "$DUMP.part"
mv "$DUMP.part" "$DUMP"

echo "==> Importing (languages: $PHOTON_LANGUAGES)"
rm -rf "$WORK"
mkdir -p "$WORK"
# shellcheck disable=SC2086
# Photon creates the index in <data-dir>/photon_data.
zstd --stdout -d "$DUMP" | java $JAVA_OPTS -jar "$PHOTON_JAR" import \
  -import-file - \
  -data-dir "$WORK" \
  -languages "$PHOTON_LANGUAGES"

rm -f "$DUMP"
date -u +%Y-%m-%dT%H:%M:%SZ > "$WORK/.import-complete"

rm -rf "$DATA_DIR/photon.old"
[ -d "$TARGET" ] && mv "$TARGET" "$DATA_DIR/photon.old"
mv "$WORK" "$TARGET"
rm -rf "$DATA_DIR/photon.old"

echo "Photon index ready in $TARGET. Restart Photon to load it."
