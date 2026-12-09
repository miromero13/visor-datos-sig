#!/bin/sh
# SQL Server local en Docker, SOLO para levantar las apps en desarrollo (excepción acordada a la regla
# "sin Docker en local"; las pruebas no lo usan).
#
# Uso:
#   scripts/dev/sqlserver-local.sh            # crea o arranca el contenedor y espera a que acepte conexiones
#   scripts/dev/sqlserver-local.sh stop       # lo detiene (los datos quedan en el volumen)
#   scripts/dev/sqlserver-local.sh status
#
# La contraseña de sa se genera la primera vez en $VISOR_DEV_DIR/sa-password (permisos 600) y nunca se imprime.
# Variables (todas opcionales; ver README.md, «Variables de entorno»): VISOR_DEV_DIR, VISOR_SQL_CONTAINER,
# VISOR_SQL_PORT, VISOR_SQL_IMAGE.
set -eu

DIR="${VISOR_DEV_DIR:-$HOME/.config/visor-datos-sig}"
NOMBRE="${VISOR_SQL_CONTAINER:-visor-sql-local}"
PUERTO="${VISOR_SQL_PORT:-1433}"
IMAGEN="${VISOR_SQL_IMAGE:-mcr.microsoft.com/mssql/server:2022-latest}"
CLAVE="$DIR/sa-password"

command -v docker >/dev/null 2>&1 || { echo "Falta docker (por ejemplo: brew install colima docker && colima start --vm-type vz --vz-rosetta)." >&2; exit 1; }

case "${1:-start}" in
  stop) docker stop "$NOMBRE" >/dev/null && echo "SQL Server local detenido ($NOMBRE)."; exit 0 ;;
  status) docker ps -a --filter "name=^${NOMBRE}$" --format '{{.Names}} {{.Status}} {{.Ports}}'; exit 0 ;;
  start) ;;
  *) echo "Uso: $0 [start|stop|status]" >&2; exit 2 ;;
esac

mkdir -p "$DIR"
chmod 700 "$DIR"
if [ ! -s "$CLAVE" ]; then
  umask 077
  # Cumple la política de SQL Server: mayúsculas, minúsculas, dígitos y símbolo.
  printf 'Vs1!%s' "$(LC_ALL=C tr -dc 'A-Za-z0-9' </dev/urandom | head -c 28)" >"$CLAVE"
  echo "Contraseña de sa generada en $CLAVE (no se muestra)."
fi

if docker ps -a --format '{{.Names}}' | grep -qx "$NOMBRE"; then
  docker start "$NOMBRE" >/dev/null
else
  # La contraseña entra por archivo de entorno temporal, no por la línea de comandos.
  ENVF="$(mktemp)"
  trap 'rm -f "$ENVF"' EXIT INT TERM
  { printf 'ACCEPT_EULA=Y\nMSSQL_PID=Developer\nMSSQL_SA_PASSWORD='; cat "$CLAVE"; printf '\n'; } >"$ENVF"
  docker run -d --name "$NOMBRE" --platform linux/amd64 \
    --env-file "$ENVF" \
    -p "127.0.0.1:${PUERTO}:1433" \
    -v visor-sql-local-data:/var/opt/mssql \
    "$IMAGEN" >/dev/null
fi

printf 'Esperando a SQL Server en 127.0.0.1:%s' "$PUERTO"
i=0
while [ $i -lt 90 ]; do
  if docker exec "$NOMBRE" /bin/sh -c '/opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P "$MSSQL_SA_PASSWORD" -Q "SELECT 1" >/dev/null 2>&1'; then
    echo " listo."
    echo "Siguiente paso: . scripts/dev/entorno-local.sh  (exporta la cadena de conexión sin mostrar la clave)"
    exit 0
  fi
  printf '.'
  i=$((i + 1))
  sleep 2
done
echo
echo "SQL Server no respondió en 180 s. Revisá: docker logs $NOMBRE" >&2
exit 1
