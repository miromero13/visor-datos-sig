#!/usr/bin/env bash
# Upload the base map tiles (data/tiles/) to the production server.
#
# Usage:
#   scripts/upload-data.sh [--delete] [--dry-run] DEST
#
# DEST is an rsync destination, normally user@host:/data/map-server/tiles/
# (the host directory bind-mounted read-only into the nginx container; see
# MAP_TILES_DIR in docker-compose.yml). The directory must exist on the server.
#
# The local tiles are validated first (scripts/verify-data.py tiles).
# Options:
#   --delete    remove files on the server that no longer exist locally
#   --dry-run   show what would be transferred without copying anything
#
# Environment (optional):
#   MAP_DATA_DIR   local data directory (default: map-server/data)
# OSRM and Photon data are NOT uploaded: they are built on the server by the
# osrm-prepare and photon-prepare services.
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
DATA_DIR="${MAP_DATA_DIR:-$ROOT/data}"
SOURCE="$DATA_DIR/tiles/"

usage() {
  sed -n '2,/^set -euo/p' "${BASH_SOURCE[0]}" | sed '$d' | sed 's/^# \{0,1\}//'
}

DELETE=0
DRY_RUN=0
DEST=""
while [[ $# -gt 0 ]]; do
  case "$1" in
    --delete) DELETE=1 ;;
    --dry-run) DRY_RUN=1 ;;
    -h | --help) usage; exit 0 ;;
    -*) echo "ERROR: unknown option: $1" >&2; usage >&2; exit 2 ;;
    *)
      if [[ -n "$DEST" ]]; then
        echo "ERROR: only one DEST is allowed." >&2
        exit 2
      fi
      DEST="$1"
      ;;
  esac
  shift
done

if [[ -z "$DEST" ]]; then
  echo "ERROR: missing DEST (e.g. user@host:/data/map-server/tiles/)." >&2
  usage >&2
  exit 2
fi

# rsync needs a trailing slash to copy into the directory, not create tiles/tiles.
[[ "$DEST" == */ ]] || DEST="$DEST/"

echo "==> Validating local tiles in $SOURCE"
python3 -I "$ROOT/scripts/verify-data.py" tiles --data-dir "$DATA_DIR"

RSYNC_ARGS=(-av --partial --progress)
[[ $DELETE -eq 1 ]] && RSYNC_ARGS+=(--delete)
[[ $DRY_RUN -eq 1 ]] && RSYNC_ARGS+=(--dry-run)

echo "==> Uploading $SOURCE -> $DEST"
rsync "${RSYNC_ARGS[@]}" "$SOURCE" "$DEST"

if [[ $DRY_RUN -eq 1 ]]; then
  echo "Dry run only: nothing was copied."
  exit 0
fi

cat <<EOF

Tiles uploaded. Next steps in Coolify (details: docs/coolify.md):
  1. Make sure MAP_TILES_DIR matches the server directory you uploaded to
     (default /data/map-server/tiles).
  2. Deploy (or Redeploy) the map-server Docker Compose resource.
  3. Verify: scripts/smoke-test.sh https://maps.devhooh.com
EOF
