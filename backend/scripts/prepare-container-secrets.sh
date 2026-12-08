#!/bin/sh
set -eu
umask 077
export LC_ALL=C
sql=${SQL_SECRET_DIR:-/secrets/sql}
jwt=${JWT_SECRET_DIR:-/secrets/jwt}
admin=${ADMIN_SECRET_DIR:-/secrets/admin}
state=${SQL_STATE_DIR:-/sql-state}
fail() { printf '%s\n' 'Container secret preparation refused or failed.' >&2; exit 1; }
for dir in "$sql" "$jwt" "$admin" "$state"; do
    [ -d "$dir" ] && [ ! -L "$dir" ] || fail
done
# A competing preparer fails closed, never races file replacement.
mkdir "$sql/.prepare-lock" 2>/dev/null || fail
trap 'rmdir "$sql/.prepare-lock"' EXIT
trap 'exit 1' HUP INT TERM
valid() {
    file=$1 owner=$2 mode=$3 pattern=$4 length=$5
    [ -f "$file" ] && [ ! -L "$file" ] || return 1
    [ "$(stat -c '%u' "$file")" = "$owner" ] || return 1
    [ "$(stat -c '%a' "$file")" = "$mode" ] || return 1
    [ "$(wc -c < "$file" | tr -d ' ')" = "$length" ] || return 1
    grep -Eq "$pattern" "$file"
}
if [ -e "$jwt/ready" ] || [ -L "$jwt/ready" ]; then
    [ "$(stat -c '%a' "$sql")" = 711 ] || fail
    [ "$(stat -c '%a' "$jwt")" = 700 ] || fail
    [ "$(stat -c '%a' "$admin")" = 700 ] || fail
    for dir in "$sql" "$jwt" "$admin"; do
        [ "$(stat -c '%u' "$dir")" = 0 ] || fail
    done
    valid "$sql/password" 10001 400 '^Aa1![0-9a-f]{64}$' 68 || fail
    valid "$jwt/password" 0 600 '^[0-9a-f]{64}$' 64 || fail
    valid "$admin/password" 0 600 '^Aa1![0-9a-f]{64}$' 68 || fail
    valid "$jwt/ready" 0 600 '^prepared-v1$' 11 || fail
    printf '%s\n' 'Container secrets preserved.'
    exit 0
fi
# Any partial material (including interrupted atomic writes) requires human recovery.
for dir in "$sql" "$jwt" "$admin"; do
    remaining=$(find "$dir" -mindepth 1 -maxdepth 1 ! -name .prepare-lock -print -quit) || fail
    [ -z "$remaining" ] || fail
done
# Empty SQL image-created directories are harmless; database files are not.
existing=$(find "$state" \( -iname '*.mdf' -o -iname '*.ndf' -o -iname '*.ldf' \) -print -quit) || fail
[ -z "$existing" ] || fail
write_secret() {
    dir=$1 prefix=$2 owner=$3 mode=$4
    # noclobber refuses even pre-existing empty pending files; rename is same-volume atomic.
    (set -C; { printf '%s' "$prefix"; od -An -N32 -tx1 /dev/urandom | tr -d ' \n'; } > "$dir/.pending") || fail
    [ "$(wc -c < "$dir/.pending" | tr -d ' ')" = "$((64 + ${#prefix}))" ] || fail
    chown "$owner" "$dir/.pending" || fail
    chmod "$mode" "$dir/.pending" || fail
    [ ! -e "$dir/password" ] && [ ! -L "$dir/password" ] || fail
    mv -n "$dir/.pending" "$dir/password" || fail
    [ ! -e "$dir/.pending" ] || fail
}
# mssql's inherited uid can traverse this mount, but only uid10001/root can read its file.
chmod 711 "$sql"
chmod 700 "$jwt" "$admin"
write_secret "$sql" 'Aa1!' 10001 400
write_secret "$jwt" '' 0 600
write_secret "$admin" 'Aa1!' 0 600
(set -C; printf '%s' 'prepared-v1' > "$jwt/.ready-pending") || fail
chown 0 "$jwt/.ready-pending" || fail
chmod 600 "$jwt/.ready-pending" || fail
mv -n "$jwt/.ready-pending" "$jwt/ready" || fail
[ ! -e "$jwt/.ready-pending" ] || fail
printf '%s\n' 'Container secrets prepared.'
