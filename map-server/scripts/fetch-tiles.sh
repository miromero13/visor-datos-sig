#!/usr/bin/env bash
# Fetch the vector base map (PMTiles), fonts and sprites into map-server/data/tiles.
#
# Usage:
#   scripts/fetch-tiles.sh SOURCE
#   MAP_TILES_SOURCE=SOURCE scripts/fetch-tiles.sh
#
# SOURCE is an rsync source: a remote "user@host:/path/to/maps/" or a local
# directory. It is required; there is no default.
# Only the files the styles need are copied: bolivia.pmtiles, sprite/, sprite-dark/
# and the three Noto Sans font stacks.
# --copy-links copies the real content when font folders are symlinks.
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
SOURCE="${1:-${MAP_TILES_SOURCE:-}}"
if [[ -z "$SOURCE" ]]; then
  echo "usage: scripts/fetch-tiles.sh SOURCE   (or set MAP_TILES_SOURCE)" >&2
  echo "  SOURCE: rsync source, e.g. user@host:/path/to/maps/ or /local/dir/" >&2
  exit 2
fi
DEST="${MAP_DATA_DIR:-$ROOT/data}/tiles/"

# rsync needs a trailing slash to copy the directory contents.
[[ "$SOURCE" == */ ]] || SOURCE="$SOURCE/"

mkdir -p "$DEST"
echo "Fetching tiles from $SOURCE into $DEST"

rsync -av --copy-links --progress --prune-empty-dirs \
  --include='/bolivia.pmtiles' \
  --include='/sprite/***' \
  --include='/sprite-dark/***' \
  --include='/fonts/' \
  --include='/fonts/README.md' \
  --include='/fonts/Noto Sans Regular/***' \
  --include='/fonts/Noto Sans Bold/***' \
  --include='/fonts/Noto Sans Italic/***' \
  --exclude='*' \
  "$SOURCE" "$DEST"

echo "Done. Validate with: python3 -I $ROOT/scripts/verify-data.py tiles"
