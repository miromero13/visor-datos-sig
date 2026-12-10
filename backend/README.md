# Backend SQL Server preflight

This is the initial ASP.NET Core 10 Web API slice for SIG-15. Configure the connection using the .NET configuration key `ConnectionStrings:MigrationDb`, supplied as the process environment variable `ConnectionStrings__MigrationDb` or through another normal .NET configuration provider (for example, user secrets or deployment secrets). Never commit real credentials.

Example `.env` file content (replace every placeholder; never commit real credentials):

```dotenv
ConnectionStrings__MigrationDb='Server=YOUR_SQL_SERVER;Database=VisorDatosSIG;User Id=YOUR_SQL_USER;Password=YOUR_SQL_PASSWORD;Encrypt=True;TrustServerCertificate=False'
```

## Authentication diagnostics

Login returns HTTP 401 (`Login failed.`) for invalid credentials or an inactive/missing user. HTTP 503 (`Authentication service unavailable.`) indicates SQL or configuration unavailability.

## Migration, build, test, and run locally

Commands below assume macOS/Linux and a .NET 10 SDK. ASP.NET Core does not load `.env` files automatically, so load the file into the current shell before running the API.

1. From the repository root, create your local environment file and edit it with your SQL Server values:

   ```sh
   cd backend
   cp .env.example .env
   ```

2. Load the settings into this shell. Keep `.env` local; it is ignored by Git:

   ```sh
   set -a
   source .env
   set +a
   ```

3. Confirm the .NET 10 SDK is available, then restore packages:

   ```sh
   dotnet --version
   dotnet restore VisorDatosSig.Api/VisorDatosSig.Api.csproj
   ```

4. After sourcing the environment, run the ordered scripts in `ScriptDatabase/` without starting the API:

    ```sh
    dotnet run --project VisorDatosSig.Api/VisorDatosSig.Api.csproj -- --migrate-database
    ```

    The default Command Timeout is 600 seconds (10 minutes) for heavy spatial batches. You can customize the timeout using `--timeout <seconds>` or `--command-timeout <seconds>`:

    ```sh
    # Custom timeout for slow VPS or large datasets
    dotnet run --project VisorDatosSig.Api/VisorDatosSig.Api.csproj -- --migrate-database --timeout 900

    # Run a specific script with custom timeout
    dotnet run --project VisorDatosSig.Api/VisorDatosSig.Api.csproj -- --migrate-database 05_Optimizar_Relacion_CodigoFijo_Lote.sql --timeout 900
    ```

    You can also configure the timeout via:
    - Environment variable: `MIGRATION_COMMAND_TIMEOUT=600` or `DatabaseMigration__CommandTimeout=600`
    - Connection string: `Server=...;Database=...;Command Timeout=600;...` (automatically extracted and applied)

    An alternate scripts directory can be supplied as the optional argument:

    ```sh
    dotnet run --project VisorDatosSig.Api/VisorDatosSig.Api.csproj -- --migrate-database /path/to/ScriptDatabase
    ```

    The scripts create no user account (T35). The first administrator comes from `ADMIN_EMAIL` + `ADMIN_PASSWORD` at
    API startup (see «Variables de entorno» and `docs/cuentas.md`). Without them, create a water-module administrator
    once with `--create-admin <login>`, which reads the password as one line on standard input and refuses while an active
    Administrador exists. Procedure, password rules and what to do with databases that still have the former seeded
    accounts (`admin`, `Juan`, `Pedro`): `../ScriptDatabase/03_Crear_Usuario.md`.

    ```sh
    stty -echo; IFS= read -r CLAVE; stty echo
    printf '%s\n' "$CLAVE" | dotnet run --project VisorDatosSig.Api/VisorDatosSig.Api.csproj -- --create-admin <login>
    unset CLAVE
    ```

5. Compile the API and run its tests:

   ```sh
   dotnet build VisorDatosSig.Api/VisorDatosSig.Api.csproj
   dotnet test VisorDatosSig.Api.Tests/VisorDatosSig.Api.Tests.csproj
   ```

6. Start the API:

   ```sh
   dotnet run --project VisorDatosSig.Api/VisorDatosSig.Api.csproj
   ```

   `GET /healthz` (anonymous) answers `{"estado":"ok","listo":…,"baseDatos":…,"grafo":…,"almacenamiento":…}` without any detail; inside
   the image, `dotnet VisorDatosSig.Api.dll --healthcheck` exits 0 when it answers (see `docs/seguridad.md`).

## Variables de entorno

Lista completa de lo que lee la API (`backend/VisorDatosSig.Api`) y sus pruebas, en la forma de variable de entorno de
.NET (`Seccion__Clave`; con `:` en user secrets u otro proveedor). El repositorio no versiona ningún
`appsettings*.json`: todo llega por variables de entorno u otro proveedor normal de .NET. Detalle de cada módulo en
`docs/` (`cuentas.md`, `ruteo.md`, `incidentes.md`, `notificaciones.md`, `seguridad.md`, `sqlserver-compose.md`,
`almacenamiento.md`, `alerta-lluvia.md`, `sala.md`, `cuadrillas-posicion.md`).
Los valores son ejemplos o marcadores: nunca escribas un secreto real en un archivo versionado.

```bash
# --- Entorno de ASP.NET Core ---
# Entorno de ejecución. Opcional; por defecto Production (launchSettings.json usa Development).
# En Development, CORS acepta además cualquier origen de loopback (localhost, 127.0.0.1). No es secreto.
export ASPNETCORE_ENVIRONMENT=Development
# Direcciones en que escucha Kestrel. Opcional; launchSettings.json usa http://localhost:5000 y la imagen http://+:8080.
# No es secreto.
export ASPNETCORE_URLS=http://localhost:5000

# --- Base de datos ---
# Cadena ADO.NET de SQL Server que usan la API y --migrate-database. Obligatoria fuera de los modos de contenedor;
# sin valor por defecto. Secreto (lleva la contraseña).
export ConnectionStrings__MigrationDb='Server=<servidor>;Database=VisorDatosSIG;User Id=<usuario>;Password=<secreto>;Encrypt=True;TrustServerCertificate=False'
# Cadena que prefieren asignaciones, seguimiento y la red vial del módulo de agua. Opcional; si falta se usa
# ConnectionStrings__MigrationDb. Secreto.
export ConnectionStrings__DefaultConnection='<cadena-ado-net-con-secreto>'
# Tiempo máximo en segundos de cada lote de --migrate-database. Opcional; por defecto 600. Prioridad: --timeout,
# DatabaseMigration__CommandTimeoutSeconds, DatabaseMigration__CommandTimeout, Migration__CommandTimeoutSeconds,
# Migration__CommandTimeout, MIGRATION_COMMAND_TIMEOUT y por último «Command Timeout» dentro de la cadena.
# Alcanza con una. No es secreto.
export DatabaseMigration__CommandTimeoutSeconds=600
export DatabaseMigration__CommandTimeout=600
export Migration__CommandTimeoutSeconds=600
export Migration__CommandTimeout=600
export MIGRATION_COMMAND_TIMEOUT=600

# --- Sesión y seguridad ---
# Clave HMAC de los JWT (web y Alerta Cruceña). Obligatoria, de 32 bytes UTF-8 o más; sin valor por defecto. Secreto.
export Jwt__SigningKey='<secreto-de-al-menos-32-bytes>'
# Orígenes web permitidos (CORS y guarda de solicitudes entre sitios), separados por comas. Opcional; sin valor por
# defecto (en Production, sin esto no se acepta ningún origen de navegador). No es secreto.
export CORS_ALLOWED_ORIGINS=https://sig.devhooh.com,https://alerta.devhooh.com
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
# Solicitudes por IP de cliente a /api/public/* en cada ventana (amplio a propósito: en la feria muchos teléfonos
# comparten una IP). Opcional; por defecto 300. No es secreto.
export RateLimits__Publico__PermitLimit=300
# Ventana en segundos del límite público por IP. Opcional; por defecto 60. No es secreto.
export RateLimits__Publico__WindowSeconds=60

# --- Proxy inverso (Traefik de Coolify; ver docs/seguridad.md) ---
# IPs del proxy en las que se confía para X-Forwarded-For y X-Forwarded-Proto, separadas por comas. Opcional; sin
# valor por defecto (sin esta ni KnownNetworks se ignoran las cabeceras y la IP es la del par TCP). Una IP inválida
# detiene el arranque. No es secreto.
export ForwardedHeaders__KnownProxies=<ip-del-proxy>
# Redes CIDR del proxy en las que se confía (por ejemplo la red Docker de Coolify), separadas por comas. Opcional;
# sin valor por defecto. Una red inválida detiene el arranque. No es secreto.
export ForwardedHeaders__KnownNetworks=<red-cidr-del-proxy>
# Cantidad de proxies delante de la API (1 a 10). Opcional; por defecto 1. No es secreto.
export ForwardedHeaders__ForwardLimit=1

# --- Cuentas de Alerta Cruceña (Google) ---
# IDs de cliente OAuth (Android y web) aceptados como audiencia del ID token de Google: separados por comas en
# GoogleAuth__ClientIds o como arreglo (GoogleAuth__ClientIds__0, __1, …); se juntan ambas formas. Opcional; sin valor
# por defecto (sin él, POST /api/auth/google responde 503). No es secreto (identificador público).
export GoogleAuth__ClientIds=<id-cliente-android>,<id-cliente-web>
export GoogleAuth__ClientIds__0=<id-cliente-android>
export GoogleAuth__ClientIds__1=<id-cliente-web>
# Correos de Google verificados que reciben el rol Administrador al entrar, separados por comas. Opcional; sin valor
# por defecto. No es secreto, pero es dato personal: va solo en la configuración del despliegue.
export AlertaCrucena__AdministradoresIniciales=<correo-1>,<correo-2>

# --- Administrador inicial (T35; ver docs/cuentas.md) ---
# Correo de la primera cuenta administradora: al arrancar, la API crea una sola cuenta con este correo como usuario
# local (dbo.Usuarios, rol Administrador del módulo de agua) vinculada a una cuenta de Alerta Cruceña con rol
# Administrador; nunca cambia una cuenta que ya exista. Opcional; sin valor por defecto (sin él no se crea nada). Si se
# da solo una de las dos, la API no arranca. Hasta 50 caracteres. No es secreto, pero es dato personal.
export ADMIN_EMAIL=<correo-de-la-administradora>
# Contraseña inicial de esa cuenta (al menos 16 caracteres con mayúscula, minúscula, dígito y símbolo; si no, la API no
# arranca). Opcional; sin valor por defecto. Secreto: cambiarla en la web al primer ingreso y quitar la variable.
export ADMIN_PASSWORD=<secreto>
# Ruta a un archivo con esa contraseña; gana sobre ADMIN_PASSWORD. Opcional; sin valor por defecto. No es secreto (el
# archivo sí lo es).
export ADMIN_PASSWORD_FILE=<ruta-al-archivo>

# --- Ruteo (red vial, alerta-core) ---
# Carpeta con los archivos de grafo publicados (ArchivosGrafo.Ruta se resuelve por nombre de archivo). Opcional; sin
# valor por defecto (la imagen usa /app/grafo); sin ella no se carga el grafo y las rutas responden 503. No es secreto.
export Ruteo__DirectorioGrafo=<ruta-a-la-carpeta-del-grafo>
# Tolerancia en metros para decidir que una ruta cruza un tramo restringido. Opcional; por defecto 15. No es secreto.
export Ruteo__ToleranciaMetros=15
# Distancia máxima en metros para ajustar un punto a la red. Opcional; por defecto 250. No es secreto.
export Ruteo__MaxAjusteMetros=250
# Segundos entre recargas del grafo vigente y de las restricciones. Opcional; por defecto 60. No es secreto.
export Ruteo__IntervaloRecargaSegundos=60
# Tramos por GET /api/tramos y por re-validación (1 a 5000). Opcional; por defecto 200. No es secreto.
export Ruteo__MaxTramosPorConsulta=200

# --- Incidentes ---
# Carpeta privada de las fotos de incidentes y ejecuciones (proveedor Disco; origen de --migrar-archivos-a-s3).
# Opcional; por defecto {ContentRoot}/uploads/incidentes. No es secreto.
export Incidentes__FotosPath=<ruta-a-la-carpeta-de-fotos>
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
# Reportes permitidos por cuenta en cada ventana. Opcional; por defecto 5. No es secreto.
export RateLimits__Incidentes__PermitLimit=5
# Ventana en segundos del límite de reportes. Opcional; por defecto 300. No es secreto.
export RateLimits__Incidentes__WindowSeconds=300

# --- Almacenamiento de fotos de incidentes y ejecuciones (T47; ver docs/almacenamiento.md) ---
# Dónde se guardan las fotos de reportes y de ejecuciones de cuadrilla: Disco (la carpeta Incidentes__FotosPath) o S3
# (un bucket S3 compatible, por ejemplo Garage). Opcional; por defecto Disco (vacío también es Disco). Con S3 y la
# configuración incompleta o inválida la API no arranca (una línea fija, sin valores). No es secreto.
export Almacenamiento__Proveedor=Disco
# URL del API S3 (http o https), por ejemplo la red interna de Docker hacia Garage. Obligatoria con S3; sin valor por
# defecto. No es secreto.
export Almacenamiento__S3__Endpoint=<url-del-api-s3>
# Región con la que se firman las peticiones. Opcional; por defecto garage. No es secreto.
export Almacenamiento__S3__Region=garage
# Bucket privado de las fotos. Obligatoria con S3; sin valor por defecto. No es secreto.
export Almacenamiento__S3__Bucket=<nombre-del-bucket>
# Prefijo de las claves; las fotos van en {Prefijo}incidentes/. Opcional; por defecto alerta/. No es secreto.
export Almacenamiento__S3__Prefijo=alerta/
# Id de la clave de acceso S3. Obligatoria con S3 (o su variante _FILE); sin valor por defecto. Secreto.
export Almacenamiento__S3__AccessKey=<secreto>
# Ruta a un archivo con el id de la clave; gana sobre Almacenamiento__S3__AccessKey. Opcional; sin valor por defecto.
# No es secreto (el archivo sí lo es).
export Almacenamiento__S3__AccessKey_FILE=<ruta-al-archivo>
# Clave secreta S3. Obligatoria con S3 (o su variante _FILE); sin valor por defecto. Secreto.
export Almacenamiento__S3__SecretKey=<secreto>
# Ruta a un archivo con la clave secreta; gana sobre Almacenamiento__S3__SecretKey. Opcional; sin valor por defecto.
# No es secreto (el archivo sí lo es).
export Almacenamiento__S3__SecretKey_FILE=<ruta-al-archivo>

# --- Lugares guardados y notificaciones (FCM) ---
# Lugares guardados por cuenta (1 a 1000). Opcional; por defecto 10. No es secreto.
export Lugares__MaxPorCuenta=10
# Anillos H3 alrededor del incidente para avisar a un lugar (0 a 5). Opcional; por defecto 1. No es secreto.
export Notificaciones__AnillosH3=1
# Cuentas por lote al armar los avisos (1 a 1000). Opcional; por defecto 500. No es secreto.
export Notificaciones__LoteCuentas=500
# Intentos de cada aviso de la bandeja antes de marcarlo Fallido (1 a 50). Opcional; por defecto 8. No es secreto.
export Notificaciones__Outbox__MaxIntentos=8
# Espera en segundos antes del primer reintento; se duplica en cada intento hasta 1 h (1 a 3600). Opcional; por
# defecto 30. No es secreto.
export Notificaciones__Outbox__RetrasoBaseSegundos=30
# Segundos entre revisiones de la bandeja cuando nadie la despierta (1 a 3600). Opcional; por defecto 15. No es secreto.
export Notificaciones__Outbox__IntervaloSegundos=15
# Días que se conservan los avisos terminados antes de borrarlos (1 a 365). Opcional; por defecto 7. No es secreto.
export Notificaciones__Outbox__DiasConservacion=7
# Ruta del JSON de la cuenta de servicio de Firebase, montado como archivo. Opcional; sin valor por defecto (sin él o
# sin Fcm__ProjectId no se envían avisos push). La ruta no es secreta; el archivo sí.
export Fcm__CredentialsFile=<ruta-al-archivo>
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

# --- Análisis espacial (accesibilidad, Gi*, susceptibilidad; ver docs/analisis.md) ---
# Minutos al servicio más cercano por encima de los cuales la población de un hexágono cuenta en el indicador.
# Opcional; sin valor por defecto (sin él, o sin justificación, el indicador es null). No es secreto.
export Analisis__UmbralMinutos=<minutos>
# Fuente o razón del umbral, que devuelve la API. Opcional; sin valor por defecto; el umbral solo se aplica con ella. No es secreto.
export Analisis__UmbralJustificacion=<fuente-del-umbral>
# Anillos H3 de la vecindad de Gi* (1..10). Opcional; por defecto 1. No es secreto.
export Analisis__GiAnillos=1
# Nivel de significación de las celdas Gi* informadas (0 < α ≤ 0,5). Opcional; por defecto 0.05. No es secreto.
export Analisis__GiAlfa=0.05
# Segundos que servicios, población y susceptibilidad leídos de SQL quedan en memoria. Opcional; por defecto 300. No es secreto.
export Analisis__RecargaDatosSegundos=300
# Máximo de tramos por consulta de susceptibilidad. Opcional; por defecto 5000. No es secreto.
export Analisis__MaxTramosSusceptibilidad=5000
# Máximo de escenarios guardados que lista GET /api/analisis/escenarios. Opcional; por defecto 100. No es secreto.
export Analisis__MaxEscenarios=100

# --- Alerta de lluvia (Open-Meteo, E9.4; ver docs/alerta-lluvia.md) ---
# URL base del endpoint de pronóstico horario de Open-Meteo (D35). Opcional; por defecto https://api.open-meteo.com/v1/forecast. No es secreto.
export AlertaLluvia__BaseUrl=https://api.open-meteo.com/v1/forecast
# Latitud del punto de referencia para Santa Cruz de la Sierra (-90 a 90). Opcional; por defecto -17.7833. No es secreto.
export AlertaLluvia__Latitud=-17.7833
# Longitud del punto de referencia para Santa Cruz de la Sierra (-180 a 180). Opcional; por defecto -63.1821. No es secreto.
export AlertaLluvia__Longitud=-63.1821
# Segundos entre sondeos programados a Open-Meteo (0 desactiva el sondeo; 0 a 86400). Opcional; por defecto 1800. No es secreto.
export AlertaLluvia__IntervaloSondeoSegundos=1800
# Horas pasadas que se suman como lluvia observada (1 a 72). Opcional; por defecto 24. No es secreto.
export AlertaLluvia__HorasObservadas=24
# Horas futuras que se suman como precipitación pronosticada y vigencia de la lectura (1 a 72). Opcional; por defecto 24. No es secreto.
export AlertaLluvia__HorasPronostico=24
# Segundos de espera por solicitud HTTP a Open-Meteo (1 a 120). Opcional; por defecto 15. No es secreto.
export AlertaLluvia__TimeoutSegundos=15
# Horas tras las cuales la lectura pública se marca como desactualizada (1 a 48). Opcional; por defecto 3. No es secreto.
export AlertaLluvia__DesactualizadoHoras=3
# Radio en metros para asociar sumideros/canales con tramos de alta susceptibilidad (10 a 2000). Opcional; por defecto 100. No es secreto.
export AlertaLluvia__RadioDrenajeMetros=100
# Días que se guarda cada hora de dbo.LluviaHoraria antes de que el trabajo horario la borre (1 a 3650; un valor
# fuera de rango usa el de por defecto). Opcional; por defecto 30. No es secreto.
export AlertaLluvia__RetencionHorariaDias=30

# --- Sala de situación (historial de eventos del hub; ver docs/sala.md) ---
# Horas que se guarda cada evento del hub en dbo.EventosOperacion antes de que el trabajo horario lo borre (6 a 8760;
# un valor fuera de rango usa el de por defecto). Opcional; por defecto 48. No es secreto.
export Sala__RetencionEventosHoras=48

# --- Catálogo externo de servicios (Overpass / Nominatim) y expansión H3 ---
# URL del intérprete de Overpass API para sincronizar servicios desde OpenStreetMap. Opcional; por defecto https://overpass-api.de/api/interpreter. No es secreto.
export CatalogoExterno__OverpassUrl=https://overpass-api.de/api/interpreter
# URL base de Nominatim para geocodificación inversa de direcciones. Opcional; por defecto https://nominatim.openstreetmap.org. No es secreto.
export CatalogoExterno__NominatimUrl=https://nominatim.openstreetmap.org
# Identificador User-Agent enviado a Overpass y Nominatim (exigido por política de uso de OSM). Opcional; por defecto AlertaCrucena-VisorDatosSIG/1.0. No es secreto.
export CatalogoExterno__UserAgent=AlertaCrucena-VisorDatosSIG/1.0
# Segundos de espera por solicitud HTTP a Overpass o Nominatim (5 a 120). Opcional; por defecto 45. No es secreto.
export CatalogoExterno__TimeoutSegundos=45
# Cantidad máxima de hexágonos H3 permitidos por operación de expansión desde el panel (1 a 50000). Opcional; por defecto 25000. No es secreto.
export CatalogoExterno__MaxHexagonosPorExpansion=25000

# --- Retención de fotos ---
# Segundos entre pasadas de borrado de fotos vencidas (1 a 604800). Opcional; por defecto 3600. No es secreto.
export Retencion__IntervaloSegundos=3600
# Fotos por lote de borrado (1 a 10000). Opcional; por defecto 200. No es secreto.
export Retencion__LoteMaximo=200

# --- Posición GPS de las cuadrillas (C7; ver docs/cuadrillas-posicion.md) ---
# Horas que se conservan las posiciones GPS de las cuadrillas antes de borrarlas (entero de 1 a 720; dato personal, C7). Opcional; por defecto 24. No es secreto.
export Cuadrillas__RetencionPosicionesHoras=24

# --- Módulo de agua: evidencias y reportes ---
# Carpeta privada de las fotos de evidencia. Opcional; por defecto {ContentRoot}/uploads/evidencias. No es secreto.
export Evidence__StoragePath=<ruta-a-la-carpeta-de-evidencias>
# Filas máximas de un reporte o exportación. Opcional; por defecto 50000. No es secreto.
export Reports__MaxRows=50000
# Filas desde las que un reporte se genera en segundo plano. Opcional; por defecto 5000. No es secreto.
export Reports__AsyncThreshold=5000
# Nombre de la empresa en el encabezado de los reportes. Opcional; por defecto VisorDatosSIG. No es secreto.
export Reports__CompanyName=VisorDatosSIG
# Zona horaria de las fechas de los reportes. Opcional; por defecto America/La_Paz. No es secreto.
export Reports__TimeZone=America/La_Paz
# Trabajos de reporte activos por usuario. Opcional; por defecto 3. No es secreto.
export Reports__MaxActiveJobsPerUser=3
# Minutos que se conserva un reporte generado. Opcional; por defecto 60. No es secreto.
export Reports__JobRetentionMinutes=60
# Carpeta base de los reportes generados. Opcional; por defecto la carpeta temporal del sistema. No es secreto.
export Reports__JobDirectory=<ruta-a-una-carpeta-temporal>
# Plantillas de reporte por usuario. Opcional; por defecto 50. No es secreto.
export Reports__MaxTemplatesPerUser=50

# --- Modos de contenedor (--container-api / --container-bootstrap; ver docs/sqlserver-compose.md) ---
# Contraseña de sa del SQL Server interno; arma ConnectionStrings__* y los reemplaza. Obligatoria en ambos modos; sin
# valor por defecto. Secreto. En compose llega como archivo por MSSQL_SA_PASSWORD_FILE (lo lee container-entrypoint.sh).
export MSSQL_SA_PASSWORD='<secreto>'
export MSSQL_SA_PASSWORD_FILE=<ruta-al-archivo>
# En --container-api, Jwt__SigningKey también puede llegar como archivo. Opcional; sin valor por defecto.
# La ruta no es secreta; el archivo sí.
export Jwt__SigningKey_FILE=<ruta-al-archivo>
# Contraseña de la primera cuenta Administrador (16+ caracteres con mayúscula, minúscula, dígito y símbolo).
# Obligatoria en --container-bootstrap; sin valor por defecto. Secreto. En compose llega por SIG_BOOTSTRAP_ADMIN_PASSWORD_FILE.
export SIG_BOOTSTRAP_ADMIN_PASSWORD='<secreto>'
export SIG_BOOTSTRAP_ADMIN_PASSWORD_FILE=<ruta-al-archivo>
# Usuario de esa cuenta. Opcional; por defecto sig-admin (admin, Juan y Pedro están reservados). No es secreto.
export SIG_BOOTSTRAP_ADMIN_USERNAME=sig-admin
# Carpetas de los volúmenes que prepara scripts/prepare-container-secrets.sh (servicio secret-init de compose).
# Opcionales; por defecto /secrets/sql, /secrets/jwt, /secrets/admin y /sql-state (las que monta compose.yaml).
# No son secretas (los archivos que contienen sí).
export SQL_SECRET_DIR=<ruta-volumen-sql>
export JWT_SECRET_DIR=<ruta-volumen-jwt>
export ADMIN_SECRET_DIR=<ruta-volumen-admin>
export SQL_STATE_DIR=<ruta-estado-sql>

# --- Compilación ---
# Carpeta con libalerta_ffi.{so,dylib} / alerta_ffi.dll que se copia junto a la API (propiedad de MSBuild; también
# -p:AlertaNativeDir=…). Opcional; por defecto engine/target/release/. No es secreto.
export AlertaNativeDir=<ruta-a-engine/target/release/>

# --- Pruebas ---
# Habilitan las pruebas contra SQL Server real con Testcontainers (necesitan Docker: solo CI, S7). Opcionales; sin
# valor por defecto (localmente se saltan). No son secretas.
export CI=true
export VISOR_SQL_CONTAINER_TESTS=1
# Archivo de grafo real de Santa Cruz para la prueba V20 por P/Invoke. Opcional; sin valor por defecto (se omite).
# No es secreto.
export ALERTA_SMOKE_GRAPH=<ruta-al-archivo.graph>
# Puerto local de scripts/docker-smoke-test.sh (solo con Docker). Opcional; por defecto 18080. No es secreto.
export SMOKE_PORT=18080
```
