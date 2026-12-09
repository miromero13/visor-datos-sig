# Visor Datos SIG | Spatial GIS Data Migration & Visualization Platform

[![React](https://img.shields.io/badge/React-18-61DAFB?style=flat&logo=react&logoColor=black)](https://react.dev)
[![ASP.NET Core](https://img.shields.io/badge/ASP.NET_Core-8.0-512BD4?style=flat&logo=dotnet&logoColor=white)](https://dotnet.microsoft.com)
[![SQL Server](https://img.shields.io/badge/SQL_Server-Spatial_Geometry-CC292B?style=flat&logo=microsoftsqlserver&logoColor=white)](https://www.microsoft.com/sql-server)
[![Leaflet](https://img.shields.io/badge/Leaflet-Interactive_Maps-199900?style=flat&logo=leaflet&logoColor=white)](https://leafletjs.com)
[![Docker](https://img.shields.io/badge/Docker-Compose-2496ED?style=flat&logo=docker&logoColor=white)](https://docker.com)

Geographic Information System (GIS) designed to parse, migrate, and index Shapefile spatial datasets into Microsoft SQL Server geometry tables and query them via an interactive, responsive cartographic viewer.

---

## 🏛️ Architecture

- **`frontend/`**: Responsive map viewer built with React, Vite, Tailwind CSS, and Leaflet.
- **`backend/`**: High-performance spatial REST API built with ASP.NET Core 8.
- **`DatosSIG/`**: Sample shapefiles and geographic boundary data.
- **`ScriptDatabase/`**: Spatial SQL indexing scripts and geometry storage schemas.

---

## 🚀 Running with Docker Compose

```bash
docker compose up --build
```

---

## Variables de entorno

El stack de `compose.yaml` (producción; en local no se usa Docker). Cada componente documenta todas sus variables en
su README, en la sección «Variables de entorno»:
[backend](backend/README.md#variables-de-entorno), [frontend](frontend/README.md#variables-de-entorno),
[alerta-crusena](alerta-crusena/README.md#variables-de-entorno), [mobile](mobile/README.md#variables-de-entorno),
[analysis](analysis/README.md#variables-de-entorno), [engine](engine/README.md#variables-de-entorno)
([alerta-build](engine/alerta-build/README.md#variables-de-entorno),
[.NET](engine/bindings/dotnet/README.md#variables-de-entorno),
[Android](engine/bindings/android/README.md#variables-de-entorno),
[fixtures](engine/fixtures/equivalence/README.md#variables-de-entorno)) y
[mapas OSM](docs/fair/mapas-osm/README.md#variables-de-entorno). El servidor de mapas (`maps.devhooh.com`) se usa
tal cual: sus variables están en [map-server/README.md](map-server/README.md). Las reglas para agregar variables
están en [AGENTS.md](AGENTS.md).

```bash
# --- Variables del host que interpola compose.yaml ---
# Orígenes web permitidos por la API, separados por comas. Opcional; por defecto https://sig.devhooh.com. No es secreto.
export CORS_ALLOWED_ORIGINS=https://sig.devhooh.com,https://alerta.devhooh.com
# Puerto de la API en 127.0.0.1 del host. Opcional; por defecto 5000. No es secreto.
export API_PORT=5000
# Usuario de la primera cuenta Administrador del módulo de agua. Opcional; por defecto sig-admin. No es secreto.
export SIG_BOOTSTRAP_ADMIN_USERNAME=sig-admin
# URL de la API incrustada en la web al compilar la imagen. Opcional; por defecto https://api-sig.devhooh.com.
# No es secreto.
export VITE_API_BASE_URL=https://api-sig.devhooh.com

# --- Fijadas dentro de compose.yaml (referencia; se cambian editando compose.yaml) ---
# sqlserver: licencia, edición, memoria y contraseña de sa como archivo (lo genera el servicio secret-init).
export ACCEPT_EULA=Y
export MSSQL_PID=Express
export MSSQL_MEMORY_LIMIT_MB=2048
export MSSQL_SA_PASSWORD_FILE=<ruta-al-archivo>
# init (--container-bootstrap): tiempo de los scripts SQL y contraseña inicial como archivo (secret-init).
export MIGRATION_COMMAND_TIMEOUT=600
export SIG_BOOTSTRAP_ADMIN_PASSWORD_FILE=<ruta-al-archivo>
# api (--container-api): entorno, puerto interno, clave JWT como archivo (secret-init) y carpeta del grafo.
export ASPNETCORE_ENVIRONMENT=Production
export ASPNETCORE_URLS=http://+:8080
export Jwt__SigningKey_FILE=<ruta-al-archivo>
export Ruteo__DirectorioGrafo=/app/grafo

# --- Que compose.yaml todavía no pasa ---
# La API las lee (ver backend/README.md) y hacen falta para Alerta Cruceña en producción: agregarlas en environment
# del servicio api. Opcionales para arrancar; sin valor por defecto.
# IDs de cliente OAuth de Google (Android y web). No es secreto.
export GoogleAuth__ClientIds=<id-cliente-android>,<id-cliente-web>
# Correos de las primeras administradoras. Dato personal, no secreto.
export AlertaCrucena__AdministradoresIniciales=<correo-1>,<correo-2>
# Firebase Cloud Messaging: la ruta no es secreta; el archivo montado sí.
export Fcm__CredentialsFile=<ruta-al-archivo>
export Fcm__ProjectId=<id-proyecto-firebase>
# Argumentos de compilación de frontend/Dockerfile que compose.yaml no pasa (quedan en sus valores por defecto:
# https://maps.devhooh.com, vacío y sig.devhooh.com,sig.*). No son secretos.
export VITE_MAP_SERVER_URL=https://maps.devhooh.com
export VITE_GOOGLE_CLIENT_ID=<id-cliente-web>
export VITE_SIG_LANDING_HOSTS=sig.devhooh.com,sig.*

# --- CI (.github/workflows/*.yml) ---
# Los workflows no usan secretos de GitHub. GitHub define CI=true, que habilita las pruebas de SQL Server del backend.
export CI=true
# analysis.yml: omite las pruebas con red.
export ALERTA_ANALYSIS_OFFLINE=1
# ci.yml y rust.yml: NDK que instala el workflow para cargo ndk.
export ANDROID_NDK_HOME=<ruta-al-ndk>
# rust.yml: salida de cargo, casos de proptest y SQL Server de prueba del job sqlserver (contraseña de un
# contenedor descartable, definida en el workflow).
export CARGO_TERM_COLOR=always
export CARGO_INCREMENTAL=0
export PROPTEST_CASES=2048
export MSSQL_SA_PASSWORD='<secreto-de-prueba>'
export ALERTA_TEST_SQLSERVER='Server=tcp:localhost,1433;User Id=sa;Password=<secreto-de-prueba>;TrustServerCertificate=true;Encrypt=true'
export ALERTA_TEST_SQLSERVER_REQUIRED=1
```

---

## 👤 Author

Developed by **María Ilse Romero Saavedra** ([@miromero13](https://github.com/miromero13)).
