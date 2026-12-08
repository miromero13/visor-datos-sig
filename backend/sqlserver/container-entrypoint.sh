#!/bin/sh
set -eu
fail() { printf '%s\n' 'SQL secret loading refused or failed.' >&2; exit 1; }
file=${MSSQL_SA_PASSWORD_FILE:-/run/secrets/sql/password}
[ -f "$file" ] && [ ! -L "$file" ] && [ -r "$file" ] || fail
[ "$(stat -c '%a' "$file")" = 400 ] && [ "$(stat -c '%u' "$file")" = 10001 ] || fail
value=$(cat "$file") || fail
[ "${#value}" = 68 ] && [ "$(wc -c < "$file" | tr -d ' ')" = 68 ] || fail
printf '%s' "$value" | grep -Eq '^Aa1![0-9a-f]{64}$' || fail
if [ "${1:-}" = --healthcheck ]; then
    SQLCMDPASSWORD=$value
    export SQLCMDPASSWORD
    unset value
    exec /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -Q 'SELECT 1' -b > /dev/null 2>&1
fi
MSSQL_SA_PASSWORD=$value
export MSSQL_SA_PASSWORD
unset value
[ "$#" -gt 0 ] || fail
# Upstream launch entrypoint and original CMD are supplied by the image metadata.
exec "$@"
