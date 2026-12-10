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

El stack de `compose.yaml` (producción en Coolify; en local no se usa Docker). Este bloque es la lista completa de
lo que el stack desplegado recibe: las variables del host que `compose.yaml` interpola (se cargan en el recurso de
Coolify), las que fija `compose.yaml`, las de los scripts de operación (`scripts/ops/`,
[docs/fair/operacion/](docs/fair/operacion/README.md)) y las de CI. Cada componente documenta todas sus variables
en su README, en la sección «Variables de entorno»:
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

Vacía o sin definir, cada variable de la API toma su valor por defecto (el que dice cada línea). `compose.yaml` no
pasa, a propósito, `ConnectionStrings__*` ni `Jwt__SigningKey` (los modos de contenedor los arman desde los archivos
de `secret-init`), ni `Evidence__StoragePath` y `Reports__*` del módulo de agua, que siguen con sus valores por
defecto (`backend/README.md`).

```bash
# --- Variables del host que interpola compose.yaml: generales ---
# Orígenes web permitidos por la API, separados por comas. Opcional; por defecto
# https://sig.devhooh.com,https://alerta.devhooh.com (sig: módulo de agua; alerta: D22). No es secreto.
export CORS_ALLOWED_ORIGINS=https://sig.devhooh.com,https://alerta.devhooh.com
# Puerto de la API en 127.0.0.1 del host. Opcional; por defecto 5000. No es secreto.
export API_PORT=5000
# Usuario de la primera cuenta Administrador del módulo de agua. Opcional; por defecto sig-admin. No es secreto.
export SIG_BOOTSTRAP_ADMIN_USERNAME=sig-admin

# --- Variables del host que interpola compose.yaml: api, sesión y límites ---
# Minutos de inactividad que cierran la sesión. Opcional; por defecto 30. No es secreto.
export Auth__InactivityMinutes=30
# Días de vida del refresh token («recordarme»). Opcional; por defecto 14. No es secreto.
export Auth__RefreshDays=14
# Fallos de inicio de sesión local por usuario antes de bloquear. Opcional; por defecto 5. No es secreto.
export RateLimits__Login__MaxFallosPorUsuario=5
# Fallos de inicio de sesión local por IP antes de bloquear. Opcional; por defecto 20. No es secreto.
export RateLimits__Login__MaxFallosPorIp=20
# Ventana en segundos del bloqueo de inicio de sesión. Opcional; por defecto 900. No es secreto.
export RateLimits__Login__VentanaSegundos=900
# Solicitudes por cuenta de Alerta Cruceña en cada ventana. Opcional; por defecto 30. No es secreto.
export RateLimits__PorCuenta__PermitLimit=30
# Ventana en segundos del límite por cuenta. Opcional; por defecto 60. No es secreto.
export RateLimits__PorCuenta__WindowSeconds=60
# Reportes permitidos por cuenta en cada ventana. Opcional; por defecto 5. No es secreto.
export RateLimits__Incidentes__PermitLimit=5
# Ventana en segundos del límite de reportes. Opcional; por defecto 300. No es secreto.
export RateLimits__Incidentes__WindowSeconds=300
# Pedidos permitidos por IP en los endpoints anónimos /api/public/*. Opcional; por defecto 300. No es secreto.
export RateLimits__Publico__PermitLimit=300
# Ventana en segundos del límite público por IP. Opcional; por defecto 60. No es secreto.
export RateLimits__Publico__WindowSeconds=60
# IP de los proxies en los que se confía para X-Forwarded-For/Proto (Traefik), separadas por coma.
# Opcional; sin valor por defecto (sin proxies ni redes no se aplica ninguna cabecera reenviada). No es secreto.
export ForwardedHeaders__KnownProxies=<ip-del-proxy>
# Redes CIDR de confianza para cabeceras reenviadas (la red de Coolify). Opcional; sin valor por defecto. No es secreto.
export ForwardedHeaders__KnownNetworks=<red-cidr-de-coolify>
# Cantidad máxima de saltos de proxy que se leen de X-Forwarded-For. Opcional; por defecto 1. No es secreto.
export ForwardedHeaders__ForwardLimit=1

# --- Variables del host que interpola compose.yaml: api, cuentas de Alerta Cruceña ---
# IDs de cliente OAuth de Google (Android y web), separados por comas. Opcional; sin valor por defecto (sin él,
# POST /api/auth/google responde 503). compose.yaml pasa solo esta forma, no GoogleAuth__ClientIds__0, __1.
# No es secreto (identificador público).
export GoogleAuth__ClientIds=<id-cliente-android>,<id-cliente-web>
# Correos de Google verificados que reciben el rol Administrador al entrar, separados por comas. Opcional; sin valor
# por defecto. No es secreto, pero es dato personal: solo en la configuración del recurso de Coolify.
export AlertaCrucena__AdministradoresIniciales=<correo-1>,<correo-2>

# --- Variables del host que interpola compose.yaml: api, administrador inicial (T35; backend/docs/cuentas.md) ---
# Correo de la primera cuenta administradora: al arrancar, la API crea una sola cuenta con este correo como usuario
# local, rol Administrador en Alerta Cruceña y en el módulo de agua; nunca cambia una cuenta que ya exista. Opcional;
# sin valor por defecto (sin él no se crea nada). Si se da solo una de las dos, la API no arranca. Hasta 50 caracteres.
# No es secreto, pero es dato personal: solo en la configuración del recurso de Coolify.
export ADMIN_EMAIL=<correo-de-la-administradora>
# Contraseña inicial de esa cuenta (al menos 16 caracteres con mayúscula, minúscula, dígito y símbolo; si no, la API no
# arranca). Opcional; sin valor por defecto. Secreto: nunca en un archivo versionado; cambiarla en la web al primer
# ingreso y después borrar la variable de Coolify.
export ADMIN_PASSWORD=<secreto>
# Ruta a un archivo con esa contraseña (gana sobre ADMIN_PASSWORD). Opcional; sin valor por defecto. No es secreto (es
# una ruta; el archivo sí lo es y tiene que estar montado en el contenedor api).
export ADMIN_PASSWORD_FILE=<ruta-al-archivo>

# --- Variables del host que interpola compose.yaml: api, ruteo ---
# Tolerancia en metros para decidir que una ruta cruza un tramo restringido. Opcional; por defecto 15. No es secreto.
export Ruteo__ToleranciaMetros=15
# Distancia máxima en metros para ajustar un punto a la red. Opcional; por defecto 250. No es secreto.
export Ruteo__MaxAjusteMetros=250
# Segundos entre recargas del grafo vigente y de las restricciones. Opcional; por defecto 60. No es secreto.
export Ruteo__IntervaloRecargaSegundos=60
# Tramos por GET /api/tramos y por re-validación (1 a 5000). Opcional; por defecto 200. No es secreto.
export Ruteo__MaxTramosPorConsulta=200

# --- Variables del host que interpola compose.yaml: api, incidentes ---
# Segundos entre pasadas que vencen incidentes Validados o Derivados. Opcional; por defecto 60. No es secreto.
export Incidentes__IntervaloExpiracionSegundos=60
# Distancia en metros para sugerir fusión con otro reporte. Opcional; por defecto 100. No es secreto.
export Incidentes__FusionDistanciaMetros=100
# Ventana en minutos para sugerir fusión. Opcional; por defecto 180. No es secreto.
export Incidentes__FusionVentanaMinutos=180
# Máximo de incidentes en el mapa público. Opcional; por defecto 1000. No es secreto.
export Incidentes__MaxPublicos=1000
# Distancia máxima en metros para ajustar un reporte a la red. Opcional; por defecto 50. No es secreto.
export Incidentes__MaxAjusteMetros=50
# Días que se recuerda cada Idempotency-Key (7 a 365). Opcional; por defecto 7. No es secreto.
export Incidentes__IdempotenciaDias=7

# --- Variables del host que interpola compose.yaml: api, almacenamiento de fotos (T47; backend/docs/almacenamiento.md) ---
# Disco (volumen alerta-fotos-data) o S3 (bucket S3 compatible, por ejemplo Garage). Opcional; por defecto Disco (vacío
# también es Disco). Con S3 y la configuración incompleta o inválida la API no arranca. No es secreto.
export Almacenamiento__Proveedor=Disco
# URL del API S3 alcanzable desde el contenedor api (http o https). Obligatoria con S3; sin valor por defecto. No es
# secreto.
export Almacenamiento__S3__Endpoint=<url-del-api-s3>
# Región de firma. Opcional; por defecto garage. No es secreto.
export Almacenamiento__S3__Region=garage
# Bucket privado de las fotos. Obligatoria con S3; sin valor por defecto. No es secreto.
export Almacenamiento__S3__Bucket=<nombre-del-bucket>
# Prefijo de las claves (las fotos van en {Prefijo}incidentes/). Opcional; por defecto alerta/. No es secreto.
export Almacenamiento__S3__Prefijo=alerta/
# Id de la clave de acceso S3. Obligatoria con S3 (o su variante _FILE); sin valor por defecto. Secreto: solo en la
# configuración del recurso de Coolify.
export Almacenamiento__S3__AccessKey=<secreto>
# Ruta a un archivo con el id de la clave (gana). Opcional; sin valor por defecto. No es secreto (el archivo sí lo es y
# tiene que estar montado en el contenedor api).
export Almacenamiento__S3__AccessKey_FILE=<ruta-al-archivo>
# Clave secreta S3. Obligatoria con S3 (o su variante _FILE); sin valor por defecto. Secreto: solo en la configuración
# del recurso de Coolify.
export Almacenamiento__S3__SecretKey=<secreto>
# Ruta a un archivo con la clave secreta (gana). Opcional; sin valor por defecto. No es secreto (el archivo sí lo es y
# tiene que estar montado en el contenedor api).
export Almacenamiento__S3__SecretKey_FILE=<ruta-al-archivo>

# --- Variables del host que interpola compose.yaml: api, lugares, notificaciones y retención ---
# Lugares guardados por cuenta (1 a 1000). Opcional; por defecto 10. No es secreto.
export Lugares__MaxPorCuenta=10
# Anillos H3 alrededor del incidente para avisar a un lugar (0 a 5). Opcional; por defecto 1. No es secreto.
export Notificaciones__AnillosH3=1
# Cuentas por lote al armar los avisos (1 a 1000). Opcional; por defecto 500. No es secreto.
export Notificaciones__LoteCuentas=500
# Intentos máximos de envío de un aviso de la bandeja persistente antes de marcarlo Fallido. Opcional; por defecto 8. No es secreto.
export Notificaciones__Outbox__MaxIntentos=8
# Retraso base en segundos del reintento exponencial (tope 1 h). Opcional; por defecto 30. No es secreto.
export Notificaciones__Outbox__RetrasoBaseSegundos=30
# Cada cuántos segundos revisa la bandeja el despachador. Opcional; por defecto 15. No es secreto.
export Notificaciones__Outbox__IntervaloSegundos=15
# Días que se conservan los avisos ya terminados antes de purgarlos. Opcional; por defecto 7. No es secreto.
export Notificaciones__Outbox__DiasConservacion=7
# Segundos entre pasadas de borrado de fotos vencidas (1 a 604800). Opcional; por defecto 3600. No es secreto.
export Retencion__IntervaloSegundos=3600
# Fotos por lote de borrado (1 a 10000). Opcional; por defecto 200. No es secreto.
export Retencion__LoteMaximo=200
# Horas que se conservan las posiciones GPS de las cuadrillas antes de borrarlas (entero de 1 a 720; dato personal, C7). Opcional; por defecto 24. No es secreto.
export Cuadrillas__RetencionPosicionesHoras=24

# --- Variables del host que interpola compose.yaml: api, Firebase Cloud Messaging ---
# Ruta, dentro del contenedor, del JSON de la cuenta de servicio de Firebase copiado al volumen alerta-fcm-data
# (montado en /app/fcm; docs/fair/operacion/despliegue.md, paso 7). Opcional; sin valor por defecto (sin él o sin
# Fcm__ProjectId no se envían avisos push). La ruta no es secreta; el archivo sí y nunca va en una variable.
export Fcm__CredentialsFile=/app/fcm/<archivo>.json
# ID del proyecto de Firebase. Opcional; sin valor por defecto. No es secreto.
export Fcm__ProjectId=<id-proyecto-firebase>
# Segundos de espera por solicitud a FCM (1 a 120). Opcional; por defecto 10. No es secreto.
export Fcm__TimeoutSegundos=10
# Reintentos ante 429, 5xx o error de red (0 a 10). Opcional; por defecto 2. No es secreto.
export Fcm__Reintentos=2
# Solicitudes simultáneas a FCM (1 a 100). Opcional; por defecto 10. No es secreto.
export Fcm__MaxParalelo=10
# Tokens por lote (1 a 10000). Opcional; por defecto 500. No es secreto.
export Fcm__TamanoLote=500
# Espera base en milisegundos del reintento exponencial (1 a 60000). Opcional; por defecto 1000. No es secreto.
export Fcm__RetrasoBaseMilisegundos=1000

# --- Variables del host que interpola compose.yaml: api, análisis espacial (backend/docs/analisis.md) ---
# Minutos al servicio más cercano por encima de los cuales la población de un hexágono cuenta en el indicador.
# Opcional; sin valor por defecto (sin él, o sin justificación, el indicador es null). No es secreto.
export Analisis__UmbralMinutos=<minutos>
# Fuente o razón del umbral, que devuelve la API. Opcional; sin valor por defecto; el umbral solo se aplica con ella.
# No es secreto.
export Analisis__UmbralJustificacion=<fuente-del-umbral>
# Anillos H3 de la vecindad de Gi* (1..10). Opcional; por defecto 1. No es secreto.
export Analisis__GiAnillos=1
# Nivel de significación de las celdas Gi* informadas (0 < α ≤ 0,5). Opcional; por defecto 0.05. No es secreto.
export Analisis__GiAlfa=0.05
# Segundos que servicios, población y susceptibilidad leídos de SQL quedan en memoria. Opcional; por defecto 300.
# No es secreto.
export Analisis__RecargaDatosSegundos=300
# Máximo de tramos por consulta de susceptibilidad. Opcional; por defecto 5000. No es secreto.
export Analisis__MaxTramosSusceptibilidad=5000
# Máximo de escenarios guardados que lista GET /api/analisis/escenarios. Opcional; por defecto 100. No es secreto.
export Analisis__MaxEscenarios=100

# --- Variables del host que interpola compose.yaml: api, alerta de lluvia (backend/docs/alerta-lluvia.md) ---
# URL base del pronóstico horario de Open-Meteo (D35). Opcional; por defecto https://api.open-meteo.com/v1/forecast.
# No es secreto.
export AlertaLluvia__BaseUrl=https://api.open-meteo.com/v1/forecast
# Latitud del punto de referencia de Santa Cruz de la Sierra (-90 a 90). Opcional; por defecto -17.7833. No es secreto.
export AlertaLluvia__Latitud=-17.7833
# Longitud del punto de referencia (-180 a 180). Opcional; por defecto -63.1821. No es secreto.
export AlertaLluvia__Longitud=-63.1821
# Segundos entre sondeos a Open-Meteo (0 desactiva el sondeo; 0 a 86400). Opcional; por defecto 1800. No es secreto.
export AlertaLluvia__IntervaloSondeoSegundos=1800
# Horas pasadas que se suman como lluvia observada (1 a 72). Opcional; por defecto 24. No es secreto.
export AlertaLluvia__HorasObservadas=24
# Horas futuras de precipitación pronosticada y vigencia de la lectura (1 a 72). Opcional; por defecto 24.
# No es secreto.
export AlertaLluvia__HorasPronostico=24
# Segundos de espera por solicitud a Open-Meteo (1 a 120). Opcional; por defecto 15. No es secreto.
export AlertaLluvia__TimeoutSegundos=15
# Horas tras las cuales la lectura pública se marca desactualizada (1 a 48). Opcional; por defecto 3. No es secreto.
export AlertaLluvia__DesactualizadoHoras=3
# Radio en metros para asociar sumideros y canales con tramos de alta susceptibilidad (10 a 2000). Opcional; por
# defecto 100. No es secreto.
export AlertaLluvia__RadioDrenajeMetros=100
# Días que se guarda cada hora de dbo.LluviaHoraria antes de que el trabajo horario la borre (1 a 3650; un valor
# fuera de rango usa el de por defecto). Opcional; por defecto 30. No es secreto.
export AlertaLluvia__RetencionHorariaDias=30

# --- Variables del host que interpola compose.yaml: api, sala de situación (backend/docs/sala.md) ---
# Horas que se guarda cada evento del hub en dbo.EventosOperacion antes de que el trabajo horario lo borre (6 a 8760;
# un valor fuera de rango usa el de por defecto). Opcional; por defecto 48. No es secreto.
export Sala__RetencionEventosHoras=48

# --- Variables del host que interpola compose.yaml: api, catálogo externo OSM y expansión H3 ---
# URL del intérprete de Overpass API para sincronizar servicios desde OpenStreetMap. Opcional; por defecto
# https://overpass-api.de/api/interpreter. No es secreto.
export CatalogoExterno__OverpassUrl=https://overpass-api.de/api/interpreter
# URL base de Nominatim para geocodificación inversa de direcciones. Opcional; por defecto
# https://nominatim.openstreetmap.org. No es secreto.
export CatalogoExterno__NominatimUrl=https://nominatim.openstreetmap.org
# Identificador User-Agent enviado a Overpass y Nominatim (política de uso de OSM). Opcional; por defecto
# AlertaCrucena-VisorDatosSIG/1.0. No es secreto.
export CatalogoExterno__UserAgent=AlertaCrucena-VisorDatosSIG/1.0
# Segundos de espera por solicitud HTTP a Overpass o Nominatim (5 a 120). Opcional; por defecto 45. No es secreto.
export CatalogoExterno__TimeoutSegundos=45
# Cantidad máxima de hexágonos H3 por operación de expansión desde el panel (1 a 50000). Opcional; por defecto 25000.
# No es secreto.
export CatalogoExterno__MaxHexagonosPorExpansion=25000

# --- Variables del host que interpola compose.yaml: argumentos de compilación de la web (frontend/Dockerfile) ---
# Se incrustan en el bundle al compilar: cambiarlas exige reconstruir la imagen. Nunca llevan un secreto.
# URL de la API. Opcional; por defecto https://api-sig.devhooh.com (api-alerta.devhooh.com llega al mismo servicio;
# elegir cuál es decisión del equipo). No es secreto.
export VITE_API_BASE_URL=https://api-sig.devhooh.com
# URL del servidor de mapas. Opcional; por defecto https://maps.devhooh.com. No es secreto.
export VITE_MAP_SERVER_URL=https://maps.devhooh.com
# ID de cliente OAuth web de Google; tiene que estar también en GoogleAuth__ClientIds. Opcional; sin valor por defecto
# (sin él no se ofrece el inicio con Google). No es secreto.
export VITE_GOOGLE_CLIENT_ID=<id-cliente-web>
# Hosts que muestran la portada de VisorDatosSIG en /, separados por comas. Opcional; por defecto
# sig.devhooh.com,sig.*. No es secreto.
export VITE_SIG_LANDING_HOSTS=sig.devhooh.com,sig.*

# --- Fijadas dentro de compose.yaml (referencia; se cambian editando compose.yaml) ---
# sqlserver: licencia, edición, memoria y contraseña de sa como archivo (lo genera el servicio secret-init).
export ACCEPT_EULA=Y
export MSSQL_PID=Express
export MSSQL_MEMORY_LIMIT_MB=2048
export MSSQL_SA_PASSWORD_FILE=<ruta-al-archivo>
# init (--container-bootstrap): tiempo de los scripts SQL y contraseña inicial como archivo (secret-init).
export MIGRATION_COMMAND_TIMEOUT=600
export SIG_BOOTSTRAP_ADMIN_PASSWORD_FILE=<ruta-al-archivo>
# api (--container-api): entorno, puerto interno, clave JWT como archivo (secret-init), carpeta del grafo (volumen
# alerta-grafo-data) y carpeta de fotos de reportes y ejecuciones (volumen alerta-fotos-data).
export ASPNETCORE_ENVIRONMENT=Production
export ASPNETCORE_URLS=http://+:8080
export Jwt__SigningKey_FILE=<ruta-al-archivo>
export Ruteo__DirectorioGrafo=/app/grafo
export Incidentes__FotosPath=/app/uploads/incidentes

# --- Scripts de operación (scripts/ops/, en el host de Coolify; docs/fair/operacion/) ---
# Proyecto Compose del recurso en Coolify (etiqueta com.docker.compose.project; prefijo de los volúmenes).
# Obligatoria en todos salvo probar-restauracion.sh; sin valor por defecto. No es secreto.
export COMPOSE_PROJECT=<proyecto-compose>
# respaldo.sh: carpeta del host donde quedan los respaldos (solo root). Obligatoria; sin valor por defecto.
# No es secreto (su contenido sí).
export BACKUP_DIR=<carpeta-de-respaldos>
# respaldo.sh: destino de rsync fuera del servidor (D32). Opcional; sin valor por defecto (sin ella el respaldo
# queda solo en el servidor). No es secreto; el acceso al destino sí.
export BACKUP_RSYNC_DEST=<usuario>@<host>:<carpeta>
# respaldo.sh: días que se conservan las carpetas de respaldo locales. Opcional; sin valor por defecto (sin ella no
# se borra nada). No es secreto.
export BACKUP_RETENTION_DAYS=<días>
# restaurar-sqlserver.sh: confirmación de que se reemplaza la base de producción; tiene que valer VisorDatosSIG.
# Obligatoria para ese script; sin valor por defecto. No es secreto.
export CONFIRMAR_RESTAURACION=VisorDatosSIG
# alerta-build-en-red.sh: carpeta del host con el .pbf (directorio de trabajo de alerta-build). Obligatoria para ese
# script; sin valor por defecto. No es secreto. El script arma ALERTA_BUILD_SQLSERVER (engine/alerta-build/README.md)
# con la clave de sa leída del contenedor sqlserver, y probar-restauracion.sh genera la clave de su SQL Server
# descartable: ninguna de las dos se define a mano.
export ALERTA_BUILD_WORKDIR=<carpeta-de-trabajo>

# --- CI (.github/workflows/*.yml) ---
# GitHub define CI=true, que habilita las pruebas de SQL Server del backend.
export CI=true
# analysis.yml: omite las pruebas con red.
export ALERTA_ANALYSIS_OFFLINE=1
# ci.yml y rust.yml: NDK que instala el workflow para cargo ndk.
export ANDROID_NDK_HOME=<ruta-al-ndk>
# ci.yml, job images: proyecto Compose con que se construyen y prueban las imágenes (visor-ci-api,
# visor-ci-frontend). Fijada en el workflow. No es secreto.
export COMPOSE_PROJECT_NAME=visor-ci
# rust.yml: salida de cargo, casos de proptest y SQL Server de prueba del job sqlserver (contraseña de un
# contenedor descartable, definida en el workflow).
export CARGO_TERM_COLOR=always
export CARGO_INCREMENTAL=0
export PROPTEST_CASES=2048
export MSSQL_SA_PASSWORD='<secreto-de-prueba>'
export ALERTA_TEST_SQLSERVER='Server=tcp:localhost,1433;User Id=sa;Password=<secreto-de-prueba>;TrustServerCertificate=true;Encrypt=true'
export ALERTA_TEST_SQLSERVER_REQUIRED=1
# ci.yml, job alerta-crusena: secretos de GitHub (Settings → Secrets) para firmar el AAB de release. Opcionales: sin
# ALERTA_RELEASE_KEYSTORE_BASE64 el AAB sale sin firmar. Los cuatro son secretos.
export ALERTA_RELEASE_KEYSTORE_BASE64=<keystore-en-base64>
export ALERTA_RELEASE_STORE_PASSWORD=<secreto>
export ALERTA_RELEASE_KEY_ALIAS=<alias>
export ALERTA_RELEASE_KEY_PASSWORD=<secreto>
# ci.yml, job alerta-crusena: versionCode del AAB; el workflow usa github.run_number. No es secreto.
export ALERTA_VERSION_CODE=<numero-de-corrida>

```

---

## 👤 Author

Developed by **María Ilse Romero Saavedra** ([@miromero13](https://github.com/miromero13)).
