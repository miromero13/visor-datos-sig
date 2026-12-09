# Entorno de desarrollo local de la API. Cargalo en tu shell (no lo ejecutes):
#   . scripts/dev/entorno-local.sh
# Lee la contraseña de sa que generó scripts/dev/sqlserver-local.sh, sin imprimirla.
# ADMIN_EMAIL y ADMIN_PASSWORD (o ADMIN_PASSWORD_FILE) los definís vos antes de levantar la API.

_visor_dir="${VISOR_DEV_DIR:-$HOME/.config/visor-datos-sig}"
if [ ! -s "$_visor_dir/sa-password" ]; then
  echo "No encuentro $_visor_dir/sa-password: corré primero scripts/dev/sqlserver-local.sh" >&2
  return 1 2>/dev/null || exit 1
fi

export ASPNETCORE_ENVIRONMENT=Development
export ASPNETCORE_URLS="http://localhost:5000"
export ConnectionStrings__MigrationDb="Server=127.0.0.1,${VISOR_SQL_PORT:-1433};Database=${VISOR_SQL_DATABASE:-VisorDatosSIG};User Id=sa;Password=$(cat "$_visor_dir/sa-password");Encrypt=True;TrustServerCertificate=True"
export CORS_ALLOWED_ORIGINS="http://localhost:5173,http://127.0.0.1:5173"
# Carpeta donde alerta-build deja el grafo de Santa Cruz (caché de OSM del sistema).
export Ruteo__DirectorioGrafo="${Ruteo__DirectorioGrafo:-$(getconf DARWIN_USER_TEMP_DIR)alerta-osm-cache}"
export Incidentes__FotosPath="${Incidentes__FotosPath:-$_visor_dir/fotos}"
mkdir -p "$Incidentes__FotosPath"
export PATH="/opt/homebrew/opt/rustup/bin:$HOME/.cargo/bin:$PATH"
unset _visor_dir

if [ -z "${ADMIN_EMAIL:-}" ]; then
  echo "Recordá definir ADMIN_EMAIL y ADMIN_PASSWORD (o ADMIN_PASSWORD_FILE) para crear el administrador inicial." >&2
fi
echo "Entorno local listo: API en http://localhost:5000, base ${VISOR_SQL_DATABASE:-VisorDatosSIG} en 127.0.0.1:${VISOR_SQL_PORT:-1433}."
