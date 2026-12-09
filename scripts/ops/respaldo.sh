#!/bin/sh
# Respaldo del stack de producción (PT-45, D32). Pensado para correr una vez por día desde cron en el host de Coolify:
#   - base VisorDatosSIG: BACKUP DATABASE ... WITH CHECKSUM y RESTORE VERIFYONLY dentro del contenedor sqlserver;
#   - volúmenes: fotos del agua (sig-evidence-data), fotos de Alerta Cruceña (alerta-fotos-data), grafo publicado
#     (alerta-grafo-data), archivo de Firebase (alerta-fcm-data) y las tres credenciales (sig-sql-password,
#     sig-jwt-key, sig-admin-password), como .tar.gz.
# Todo queda en BACKUP_DIR/<fecha UTC>/ con SHA256SUMS. Opcional: copia fuera del servidor (BACKUP_RSYNC_DEST) y
# borrado de respaldos viejos (BACKUP_RETENTION_DAYS). Procedimiento completo: docs/fair/operacion/respaldos.md.
#
# Uso: COMPOSE_PROJECT=<proyecto> BACKUP_DIR=<carpeta> scripts/ops/respaldo.sh
set -eu
. "$(dirname "$0")/comun.sh"

requerir_comando docker sha256sum date find
requerir_proyecto
[ -n "${BACKUP_DIR:-}" ] || fallar "definí BACKUP_DIR (carpeta del host, solo para root)"
if [ -n "${BACKUP_RETENTION_DAYS:-}" ]; then
    case $BACKUP_RETENTION_DAYS in
        *[!0-9]* | 0) fallar "BACKUP_RETENTION_DAYS debe ser un entero de 1 o más" ;;
    esac
fi
[ -z "${BACKUP_RSYNC_DEST:-}" ] || requerir_comando rsync

# Los respaldos tienen datos personales y credenciales: solo el dueño los lee.
umask 077
fecha=$(date -u +%Y%m%dT%H%M%SZ)
destino="$BACKUP_DIR/$fecha"
mkdir -p "$destino"

sql=$(contenedor_de sqlserver)
bak="VisorDatosSIG-$fecha.bak"
ruta="/var/opt/mssql/backup/$bak"
limpiar() { docker exec "$sql" rm -f "$ruta" >/dev/null 2>&1 || true; }
trap limpiar EXIT INT TERM

# 1. Base de datos. SQL Server Express no admite COMPRESSION; CHECKSUM valida cada página al escribir y al verificar.
docker exec "$sql" mkdir -p /var/opt/mssql/backup
sql_en "$sql" -Q "BACKUP DATABASE [VisorDatosSIG] TO DISK = N'$ruta' WITH FORMAT, INIT, CHECKSUM, NAME = N'VisorDatosSIG $fecha'; RESTORE VERIFYONLY FROM DISK = N'$ruta' WITH CHECKSUM;"
docker exec "$sql" cat "$ruta" > "$destino/$bak"
limpiar

# 2. Volúmenes (lectura sola; la imagen alpine es la misma que usa secret-init).
for nombre in sig-evidence-data alerta-fotos-data alerta-grafo-data alerta-fcm-data \
    sig-sql-password sig-jwt-key sig-admin-password; do
    volumen=$(volumen_de "$nombre")
    docker run --rm --network none -v "$volumen:/datos:ro" alpine:3.22 tar -czf - -C /datos . > "$destino/$nombre.tar.gz"
done

# 3. Sumas para verificar la copia antes de restaurar.
(cd "$destino" && sha256sum -- *.bak *.tar.gz > SHA256SUMS)

# 4. Copia fuera del servidor (D32). El destino lo define el equipo (a definir); rsync no borra nada en el destino.
if [ -n "${BACKUP_RSYNC_DEST:-}" ]; then
    rsync -a "$destino" "$BACKUP_RSYNC_DEST/"
fi

# 5. Retención local: solo carpetas de respaldo con nombre de fecha UTC, más viejas que BACKUP_RETENTION_DAYS días.
if [ -n "${BACKUP_RETENTION_DAYS:-}" ]; then
    find "$BACKUP_DIR" -mindepth 1 -maxdepth 1 -type d -name '[0-9][0-9][0-9][0-9][0-9][0-9][0-9][0-9]T[0-9][0-9][0-9][0-9][0-9][0-9]Z' \
        -mtime +"$BACKUP_RETENTION_DAYS" -exec rm -rf -- {} +
fi

printf 'Respaldo completo: %s\n' "$destino"
