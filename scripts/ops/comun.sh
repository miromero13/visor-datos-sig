# Funciones comunes de scripts/ops (POSIX sh). Cada script las incluye con «. "$(dirname "$0")/comun.sh"».
# Se corren en el host de Coolify, con el Docker del servidor de producción; nunca en una máquina local (S7).

fallar() {
    printf 'Error: %s\n' "$*" >&2
    exit 1
}

requerir_comando() {
    for comando in "$@"; do
        command -v "$comando" >/dev/null 2>&1 || fallar "falta el comando $comando"
    done
}

# COMPOSE_PROJECT: nombre del proyecto Compose del recurso visor-datos-sig en Coolify (etiqueta
# com.docker.compose.project de sus contenedores; ver docs/fair/operacion/respaldos.md).
requerir_proyecto() {
    [ -n "${COMPOSE_PROJECT:-}" ] || fallar "definí COMPOSE_PROJECT (proyecto Compose del recurso en Coolify)"
    case $COMPOSE_PROJECT in
        *[!A-Za-z0-9_.-]*) fallar "COMPOSE_PROJECT tiene caracteres no válidos" ;;
    esac
}

# Id del único contenedor en ejecución de un servicio del proyecto.
contenedor_de() {
    ids=$(docker ps -q \
        --filter "label=com.docker.compose.project=$COMPOSE_PROJECT" \
        --filter "label=com.docker.compose.service=$1")
    cantidad=$(printf '%s\n' "$ids" | grep -c . || true)
    [ "$cantidad" = 1 ] || fallar "se esperaba un contenedor en ejecución del servicio $1 en $COMPOSE_PROJECT y hay $cantidad"
    printf '%s' "$ids"
}

# true si hay algún contenedor en ejecución del servicio.
servicio_activo() {
    [ -n "$(docker ps -q \
        --filter "label=com.docker.compose.project=$COMPOSE_PROJECT" \
        --filter "label=com.docker.compose.service=$1")" ]
}

# Nombre real de un volumen del proyecto (Compose lo prefija con el nombre del proyecto).
volumen_de() {
    volumen="${COMPOSE_PROJECT}_$1"
    docker volume inspect "$volumen" >/dev/null 2>&1 || fallar "no existe el volumen $volumen (revisá con docker volume ls)"
    printf '%s' "$volumen"
}

# Nombre de archivo simple (sin barras ni espacios), para usarlo dentro de un contenedor.
validar_nombre() {
    case $1 in
        '' | .* | *[!A-Za-z0-9._-]*) fallar "nombre de archivo no válido: $1" ;;
    esac
}

# sqlcmd dentro del contenedor sqlserver. La clave de sa se lee del archivo que ya monta ese contenedor
# (MSSQL_SA_PASSWORD_FILE de compose.yaml) y nunca sale de él ni aparece en la línea de comandos.
sql_en() {
    contenedor=$1
    shift
    docker exec "$contenedor" sh -c \
        'SQLCMDPASSWORD=$(cat "$MSSQL_SA_PASSWORD_FILE"); export SQLCMDPASSWORD; exec /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -b "$@"' \
        sqlcmd "$@"
}
