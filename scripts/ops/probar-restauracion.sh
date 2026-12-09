#!/bin/sh
# Prueba de restauración (PT-45, D32: «respaldo diario ... con una prueba de restauración registrada»).
# Restaura un respaldo de scripts/ops/respaldo.sh en un SQL Server DESCARTABLE (contenedor sin red, borrado al
# terminar), corre DBCC CHECKDB y muestra las filas por tabla y el marcador del contenedor. No toca producción: el
# SQL Server del stack no debe tener otras bases (init se niega a arrancar si las hay).
# Necesita unos 3 GB de memoria libres mientras corre.
#
# Uso: scripts/ops/probar-restauracion.sh <BACKUP_DIR>/<fecha UTC>
set -eu
. "$(dirname "$0")/comun.sh"

requerir_comando docker sha256sum tar od tr awk
carpeta=${1:-}
[ -n "$carpeta" ] && [ -d "$carpeta" ] || fallar "indicá la carpeta de un respaldo (BACKUP_DIR/<fecha UTC>)"
(cd "$carpeta" && sha256sum -c --quiet SHA256SUMS) || fallar "las sumas de SHA256SUMS no coinciden"
set -- "$carpeta"/VisorDatosSIG-*.bak
[ "$#" = 1 ] && [ -f "$1" ] || fallar "se esperaba un único VisorDatosSIG-*.bak en $carpeta"
bak=$1
for archivo in "$carpeta"/*.tar.gz; do
    tar -tzf "$archivo" >/dev/null || fallar "archivo dañado: $archivo"
done

contenedor="visor-prueba-restauracion-$$"
# Clave aleatoria de un servidor que dura minutos y no tiene red; no se imprime.
MSSQL_SA_PASSWORD="Aa1!$(od -An -N32 -tx1 /dev/urandom | tr -d ' \n')"
export MSSQL_SA_PASSWORD
trap 'docker rm -f "$contenedor" >/dev/null 2>&1 || true' EXIT INT TERM
docker run -d --name "$contenedor" --network none --memory 3g \
    -e ACCEPT_EULA=Y -e MSSQL_PID=Express -e MSSQL_MEMORY_LIMIT_MB=2048 -e MSSQL_SA_PASSWORD \
    mcr.microsoft.com/mssql/server:2022-latest >/dev/null
unset MSSQL_SA_PASSWORD

sql_prueba() {
    docker exec "$contenedor" sh -c \
        'SQLCMDPASSWORD=$MSSQL_SA_PASSWORD; export SQLCMDPASSWORD; exec /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -b "$@"' \
        sqlcmd "$@"
}

intentos=0
until sql_prueba -Q 'SELECT 1' >/dev/null 2>&1; do
    intentos=$((intentos + 1))
    [ "$intentos" -lt 90 ] || fallar "el SQL Server descartable no arrancó"
    sleep 2
done

docker exec -i "$contenedor" sh -c 'cat > /var/opt/mssql/data/prueba.bak' < "$bak"
movimientos=$(sql_prueba -h -1 -W -s '|' -Q "SET NOCOUNT ON; RESTORE FILELISTONLY FROM DISK = N'/var/opt/mssql/data/prueba.bak';" |
    awk -F'|' -v q="'" '$3 == "D" || $3 == "L" {
        n++; ext = ($3 == "D") ? "mdf" : "ldf"
        printf "%sMOVE N%s%s%s TO N%s/var/opt/mssql/data/restaurada_%d.%s%s", (n > 1 ? ", " : ""), q, $1, q, q, n, ext, q
    }')
[ -n "$movimientos" ] || fallar "el respaldo no lista archivos de datos"
sql_prueba -Q "RESTORE DATABASE [VisorDatosSIG] FROM DISK = N'/var/opt/mssql/data/prueba.bak' WITH $movimientos, CHECKSUM, RECOVERY;"
sql_prueba -d VisorDatosSIG -Q "DBCC CHECKDB WITH NO_INFOMSGS;"

printf '\nFilas por tabla:\n'
sql_prueba -d VisorDatosSIG -W -s ' | ' -Q "SET NOCOUNT ON; SELECT t.name AS Tabla, SUM(p.rows) AS Filas FROM sys.tables t JOIN sys.partitions p ON p.object_id = t.object_id AND p.index_id IN (0, 1) GROUP BY t.name ORDER BY t.name;"
printf '\nMarcador del contenedor (dbo.ContainerDatabaseVersion):\n'
sql_prueba -d VisorDatosSIG -W -Q "SET NOCOUNT ON; SELECT Version FROM dbo.ContainerDatabaseVersion;"

printf '\nPrueba de restauración correcta: %s (%s UTC). Registrala en docs/fair/operacion/respaldos.md.\n' \
    "$bak" "$(date -u +%Y-%m-%dT%H:%M:%SZ)"
