#!/bin/sh
# Restauración REAL de la base VisorDatosSIG de producción desde un respaldo de scripts/ops/respaldo.sh.
# REEMPLAZA la base actual: se usa solo ante una pérdida, después de respaldar el estado actual y con el servicio api
# detenido en Coolify. Antes, probá el mismo respaldo con scripts/ops/probar-restauracion.sh.
# Los volúmenes (fotos, grafo) se restauran aparte: docs/fair/operacion/respaldos.md.
#
# Uso: COMPOSE_PROJECT=<proyecto> CONFIRMAR_RESTAURACION=VisorDatosSIG scripts/ops/restaurar-sqlserver.sh <carpeta>
set -eu
. "$(dirname "$0")/comun.sh"

requerir_comando docker sha256sum
requerir_proyecto
[ "${CONFIRMAR_RESTAURACION:-}" = VisorDatosSIG ] ||
    fallar "esto reemplaza la base de producción; para seguir definí CONFIRMAR_RESTAURACION=VisorDatosSIG"
carpeta=${1:-}
[ -n "$carpeta" ] && [ -d "$carpeta" ] || fallar "indicá la carpeta de un respaldo (BACKUP_DIR/<fecha UTC>)"
(cd "$carpeta" && sha256sum -c --quiet SHA256SUMS) || fallar "las sumas de SHA256SUMS no coinciden"
set -- "$carpeta"/VisorDatosSIG-*.bak
[ "$#" = 1 ] && [ -f "$1" ] || fallar "se esperaba un único VisorDatosSIG-*.bak en $carpeta"
bak=$1
if servicio_activo api; then
    fallar "detené primero el servicio api del recurso en Coolify"
fi

sql=$(contenedor_de sqlserver)
ruta=/var/opt/mssql/backup/restaurar.bak
trap 'docker exec "$sql" rm -f "$ruta" >/dev/null 2>&1 || true' EXIT INT TERM
docker exec "$sql" mkdir -p /var/opt/mssql/backup
docker exec -i "$sql" sh -c 'cat > /var/opt/mssql/backup/restaurar.bak' < "$bak"
sql_en "$sql" -Q "RESTORE VERIFYONLY FROM DISK = N'$ruta' WITH CHECKSUM;"
sql_en "$sql" -Q "IF DB_ID(N'VisorDatosSIG') IS NOT NULL ALTER DATABASE [VisorDatosSIG] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; RESTORE DATABASE [VisorDatosSIG] FROM DISK = N'$ruta' WITH REPLACE, CHECKSUM, RECOVERY; ALTER DATABASE [VisorDatosSIG] SET MULTI_USER;"

printf 'Base restaurada desde %s. Volvé a iniciar el servicio api en Coolify y revisá docs/fair/operacion/monitoreo.md.\n' "$bak"
