#!/bin/sh
set -eu
fail() { printf '%s\n' 'Container secret loading refused or failed.' >&2; exit 1; }
read_secret() {
    [ -f "$1" ] && [ ! -L "$1" ] && [ -r "$1" ] || fail
    [ "$(stat -c '%a' "$1")" = "$2" ] || fail
    value=$(cat "$1") || fail
    [ -n "$value" ] && [ "$(printf '%s' "$value" | wc -c | tr -d ' ')" = "$(wc -c < "$1" | tr -d ' ')" ] || fail
}
case "${1:-}" in
    --container-api)
        unset SIG_BOOTSTRAP_ADMIN_PASSWORD SIG_BOOTSTRAP_ADMIN_PASSWORD_FILE
        if [ "${MSSQL_SA_PASSWORD_FILE+x}" ]; then read_secret "$MSSQL_SA_PASSWORD_FILE" 400; MSSQL_SA_PASSWORD=$value; export MSSQL_SA_PASSWORD; fi
        if [ "${Jwt__SigningKey_FILE+x}" ]; then read_secret "$Jwt__SigningKey_FILE" 600; Jwt__SigningKey=$value; export Jwt__SigningKey; fi
        ;;
    --container-bootstrap)
        unset Jwt__SigningKey Jwt__SigningKey_FILE
        if [ "${MSSQL_SA_PASSWORD_FILE+x}" ]; then read_secret "$MSSQL_SA_PASSWORD_FILE" 400; MSSQL_SA_PASSWORD=$value; export MSSQL_SA_PASSWORD; fi
        if [ "${SIG_BOOTSTRAP_ADMIN_PASSWORD_FILE+x}" ]; then read_secret "$SIG_BOOTSTRAP_ADMIN_PASSWORD_FILE" 600; SIG_BOOTSTRAP_ADMIN_PASSWORD=$value; export SIG_BOOTSTRAP_ADMIN_PASSWORD; fi
        ;;
esac
unset value
exec dotnet VisorDatosSig.Api.dll "$@"
