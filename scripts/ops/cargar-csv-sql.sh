#!/bin/sh
# Carga un CSV de analysis/ en SQL Server de producción con su script de analysis/sql/ (BULK INSERT lee del disco
# del motor): copia el CSV y el script a /var/opt/mssql/carga dentro del contenedor sqlserver, corre sqlcmd con
# RutaCsv y las variables que se agreguen, y borra la copia al terminar.
# Las variables (SumaPbf, FechaModelo, Fuente) son las que imprime «python -m alerta_analysis carga-sql ...».
#
# Uso:
#   COMPOSE_PROJECT=<proyecto> scripts/ops/cargar-csv-sql.sh analysis/out/hexagonos_poblacion.csv analysis/sql/hexagonos.sql
#   COMPOSE_PROJECT=<proyecto> scripts/ops/cargar-csv-sql.sh analysis/out/susceptibilidad_tramo.csv \
#     analysis/sql/susceptibilidad_tramo.sql SumaPbf=<sha256> FechaModelo=<AAAA-MM-DD> 'Fuente=<fuente>'
set -eu
. "$(dirname "$0")/comun.sh"

requerir_comando docker basename
requerir_proyecto
csv=${1:-}
script=${2:-}
[ -n "$csv" ] && [ -f "$csv" ] || fallar "indicá el CSV"
[ -n "$script" ] && [ -f "$script" ] || fallar "indicá el script .sql de analysis/sql/"
shift 2
for variable in "$@"; do
    case $variable in
        [A-Za-z]*=*) ;;
        *) fallar "las variables van como Nombre=valor: $variable" ;;
    esac
done
nombre=$(basename "$csv")
validar_nombre "$nombre"

sql=$(contenedor_de sqlserver)
carpeta=/var/opt/mssql/carga
trap 'docker exec "$sql" rm -f "$carpeta/$nombre" "$carpeta/carga.sql" >/dev/null 2>&1 || true' EXIT INT TERM
docker exec "$sql" mkdir -p "$carpeta"
docker exec -i "$sql" sh -c 'cat > "/var/opt/mssql/carga/$1"' sh "$nombre" < "$csv"
docker exec -i "$sql" sh -c 'cat > /var/opt/mssql/carga/carga.sql' < "$script"
sql_en "$sql" -d VisorDatosSIG -v "RutaCsv=$carpeta/$nombre" "$@" -i "$carpeta/carga.sql"
printf 'Carga terminada: %s con %s. La API la ve en Analisis__RecargaDatosSegundos (300 s por defecto).\n' "$nombre" "$script"
