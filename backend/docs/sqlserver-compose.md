# SQL Server Express en Compose

`compose.yaml` agrupa SQL Server 2022 Express, inicializador, API y frontend en
`visor-datos-sig`. Solo frontend (`sig.devhooh.com`) y API
(`api-sig.devhooh.com`, puerto interno 8080) tienen dominio público.
`map-server` (`maps.devhooh.com`) sigue separado; Alerta Cruceña no se modifica.
No se conecta a la base anterior ni se transfieren datos.

## Requisitos y secretos automáticos de ejecución

SQL Server Linux requiere host Intel/AMD **x86-64**; no usar emulación ARM.
Verificar arquitectura antes del despliegue. Express limita cada base a **10 GB**
de datos; supervisar tamaño y espacio libre, especialmente datos geográficos.
En un host de 16 GB, SQL tiene límite de contenedor de 3 GB y memoria SQL de
2048 MB; reservar recursos para sistema, API y otros servicios.

No introducir contraseñas manualmente en Coolify ni reutilizar valores pegados en
conversaciones. El servicio de una sola ejecución `secret-init` (Alpine 3.22)
genera las tres claves mediante `/dev/urandom`, únicamente al arrancar en el
servidor y únicamente si los volúmenes de credenciales están vacíos y no hay
archivos de base de datos SQL existentes. No usa generación nativa de variables
Coolify, argumentos de compilación, archivos del host ni secretos versionados.

| Volumen privado | Archivo | Lectores de ejecución |
|---|---|---|
| `sig-sql-password` | `/run/secrets/sql/password` | SQL, init y API (uid 10001, modo 0400) |
| `sig-jwt-key` | `/run/secrets/jwt/password` | Solo API (uid 10001, modo 0600) |
| `sig-admin-password` | `/run/secrets/admin/password` | Solo init (uid 10001, modo 0600) |

La imagen de la API (también usada por `init`) corre como `USER 10001:10001`, sin
root; es el mismo uid que `mssql`. El aislamiento entre credenciales lo dan los
volúmenes: cada contenedor monta solo los suyos. `secret-preparation` sigue como
root porque asigna los propietarios.

SQL y administrador reciben un prefijo público de complejidad más 64 dígitos
hexadecimales aleatorios; JWT recibe 64 dígitos hexadecimales aleatorios. Los
valores no se imprimen. El preparador escribe con umask estricta, publica cada
archivo mediante rename atómico y escribe el marcador `ready` **al final**.
Un bloqueo exclusivo mediante `mkdir` en el volumen SQL protege toda la
inspección, generación y publicación del marcador; un competidor falla cerrado.
Solo el proceso dueño limpia su bloqueo al terminar. Un bloqueo dejado por una
interrupción abrupta no se roba ni elimina automáticamente: requiere diagnóstico
manual. Los tres directorios (dueño root) usan modo 0711 para que uid 10001 los
atraviese sin listar contenido; los archivos son 0400 (SQL) y 0600 (JWT/admin).
Volúmenes preparados antes de este cambio (JWT/admin de root en directorios 0700)
se actualizan en el siguiente despliegue: el preparador valida el contenido,
hace `chown 10001` del archivo y `chmod 711` del directorio, sin reescribir bytes.
Un conjunto completo se valida y conserva byte por byte. Un conjunto parcial,
permisos incorrectos o enlaces simbólicos bloquean el arranque, sin regeneración.
Directorios vacíos creados por la imagen SQL no bloquean la primera generación;
archivos `.mdf`, `.ndf` o `.ldf` existentes sin credenciales sí la bloquean.

Los consumidores montan solo sus volúmenes, **solo lectura**. API no recibe ni
monta la contraseña de administrador; init no recibe ni monta JWT. Las variables
`MSSQL_SA_PASSWORD_FILE`, `Jwt__SigningKey_FILE` y
`SIG_BOOTSTRAP_ADMIN_PASSWORD_FILE` contienen únicamente rutas. Los wrappers las
leen en ejecución y rechazan archivos ausentes o inválidos sin recurrir a valores
antiguos del entorno. El healthcheck SQL vuelve a leer el archivo en su propio
proceso, usando `SQLCMDPASSWORD`, nunca un argumento `-P`.

`SIG_BOOTSTRAP_ADMIN_USERNAME` es opcional y público, predeterminado `sig-admin`;
no usar el nombre reservado `admin` ni nombres semilla. El operador puede consultar
su propia contraseña inicial directamente en la consola de Coolify del servicio
`init`, leyendo `/run/secrets/admin/password`. Hacerlo solo en su propia sesión;
no copiarla a chats, logs, tickets ni entregársela al asistente. El asistente nunca
consulta el valor.

No hace falta `ConnectionStrings__MigrationDb` ni
`ConnectionStrings__DefaultConnection`: ambos se reemplazan en los modos de
contenedor por una conexión construida internamente a `sqlserver,1433`, catálogo
fijo `VisorDatosSIG`, usuario SA, cifrado habilitado, certificado interno confiado
y timeout de conexión de 60 segundos. Tampoco argumentos CLI pueden sustituirla.
El catálogo es fijo porque los scripts contienen `USE VisorDatosSIG`.

La compilación no necesita ni genera secretos. El orden de ejecución es
`secret-init` exitoso → SQL saludable → init exitoso → API; el frontend sigue
independiente. Un fallo en cualquier guarda de credenciales impide iniciar SQL/API.
Las variables antiguas de Coolify no se interpolan en el Compose de producción.
Los comandos directos `dotnet` y los modos manuales sin variables `*_FILE`
conservan el soporte de entorno existente, pero no son la ruta de producción.

## Orden y persistencia

1. `secret-init` monta las tres credenciales en escritura y el volumen SQL solo en
   lectura para detectar bases existentes antes de generar claves. Sus logs son
   únicamente estados genéricos. `sqlserver` monta el volumen dedicado `sig-sqlserver-data` en `/var/opt/mssql`.
   Solo expone 1433 dentro de Docker: no publica puerto del host.
2. Su healthcheck usa `sqlcmd` tools18 con `-C`, `SELECT 1` y `-b`.
   `SQLCMDPASSWORD` se carga del archivo SQL en ese proceso, sin imprimirlo.
3. `init` ejecuta `--container-bootstrap` tras el healthcheck, sin reinicio
   automático. Mantiene un `sp_getapplock` exclusivo de sesión en `master` durante
   comprobaciones, scripts, seguridad y marcador. Inicializadores concurrentes
   esperan y vuelven a comprobar el estado bajo ese bloqueo.
4. API ejecuta `--container-api` solo después de init exitoso. El frontend es
   independiente y puede mostrar el login mientras se prepara la API.
5. `sig-evidence-data` conserva `/app/uploads/evidencias` en los redeploys.
   No se montan datos de sistemas remotos ni rutas del host. Ese directorio ya
   no se sirve como estático: las fotos se descargan solo con sesión por
   `GET /api/evidencias/{archivo}`. Un volumen nuevo hereda dueño 10001 y modo
   0750 de la imagen; uno creado con la imagen anterior era 0777 y sigue
   aceptando escrituras, pero conviene ajustarlo una vez con
   `chown -R 10001:10001` y `chmod 0750` sobre el directorio del volumen.

## Inicialización única y cuentas semilla

Solo si falta `VisorDatosSIG` **y** no existen otras bases de usuario, init usa
el `DatabaseScriptRunner` existente con `/app/ScriptDatabase` y timeout de
**600 segundos por comando** (`MIGRATION_COMMAND_TIMEOUT=600`). La imagen incluye
los scripts originales, sin cambios para volverlos idempotentes.

El script 07 contiene dos cuentas activas con hashes/salts estáticos versionados:
no son credenciales seguras para producción. En la base recién creada, antes del
marcador y antes de habilitar API, init desactiva **todas** las cuentas creadas por
los scripts. Luego crea un único administrador con el servicio existente
`UserManagementService` (PBKDF2-SHA256, sal aleatoria, 100000 iteraciones), rol
`Administrador` y todos los permisos de menú activos. Si el nombre elegido ya
existe como semilla, la validación de unicidad falla de forma segura: no se
reactiva esa cuenta ni se reemplaza su contraseña. No reutilizar nombres semilla.

Solo tras completar scripts, endurecimiento de cuentas y verificación del esquema
se crea `dbo.ContainerDatabaseVersion` con una única fila de versión 1.
Cualquier fallo de seguridad impide el marcador y el inicio de API.
Una base existente con marcador válido y esquema requerido se acepta sin volver
a ejecutar scripts ni modificar usuarios, contraseñas, roles o menús. Cambiar el
secreto inicial en un redeploy **no restablece** el administrador; gestionar
contraseñas existentes mediante la funcionalidad normal de la aplicación.
Las claves siguen siendo necesarias para init y se cargan automáticamente desde
sus archivos. No hay rotación automática: la contraseña SA también está persistida
en SQL y no se puede cambiar simplemente regenerando el archivo.

La imagen SQL derivada conserva el usuario `mssql` y, después de cargar el archivo,
ejecuta el entrypoint público observado `/opt/mssql/bin/launch_sqlservr.sh` con el
CMD original `/opt/mssql/bin/sqlservr`; no sustituye sus comprobaciones de permisos
por un arranque root. Confirmar estos metadatos si cambia la imagen upstream.

## Fallos y recuperación manual

Una base existente sin marcador válido (incluida inicialización parcial), esquema
incompleto u otra base de usuario hace fallar init con salida no cero. No hay
DROP, TRUNCATE, reset ni reintento automático de scripts. Un fallo parcial deja
la base para diagnóstico humano y mantiene API bloqueada.

**Antes de cualquier recuperación, respaldar la base, las evidencias y los TRES
volúmenes privados de credenciales como un conjunto coherente, preservar sus
propietarios/permisos y comprobar la restauración. Nunca borrar volúmenes ni
ejecutar `down -v` para solucionar un fallo.** La pérdida o generación parcial de
credenciales requiere recuperación manual; no se sobrescriben archivos existentes
ni se generan claves nuevas contra una base SQL ya inicializada. Un operador debe diagnosticar el estado y acordar una recuperación
explícita fuera del bootstrap. No insertar marcadores manualmente para saltarse
controles ni usar el comando de migración manual como supuesto reintento seguro.

## Comandos y ayuda

Desde la raíz, en un entorno con Docker (no ejecutado como parte de esta implementación):

```sh
docker compose -f compose.yaml config --quiet
docker compose -f compose.yaml build
docker compose -f compose.yaml up -d
docker compose -f compose.yaml ps
```

No volcar la configuración expandida con secretos a logs. La ayuda no necesita
secretos y puede consultarse con `dotnet VisorDatosSig.Api.dll --container-api --help`
o `dotnet VisorDatosSig.Api.dll --container-bootstrap --help` dentro de la imagen.
El comando existente `--migrate-database [directorio] [archivo.sql] [--timeout 600]`
conserva su comportamiento y configuración anteriores; **no** tiene las protecciones
de inicialización única y no debe sustituir `--container-bootstrap`.

Verificación local desde la raíz:

```sh
sh -n backend/scripts/prepare-container-secrets.sh backend/scripts/test-container-secrets.sh backend/container-entrypoint.sh backend/sqlserver/container-entrypoint.sh
shellcheck backend/scripts/prepare-container-secrets.sh backend/scripts/test-container-secrets.sh backend/container-entrypoint.sh backend/sqlserver/container-entrypoint.sh
sh backend/scripts/test-container-secrets.sh
```

El último comando usa Ruby y directorios temporales con teardown. Comprueba
creación/preservación, permisos, rechazos, wrappers y estructura Compose; no
imprime credenciales aleatorias. En hosts sin privilegios simula únicamente
`chown` y el propietario devuelto por `stat`; los bits de permisos y archivos son
reales. Por ello no prueba el acceso real de uid 10001 dentro de Docker.
Las pruebas unitarias .NET verifican guardas, decisiones y preservación del CLI;
no prueban SQL real. Sigue pendiente validar con Docker autorizado: healthcheck,
bloqueo concurrente, inicialización fresca, login del nuevo administrador,
rechazo de cuentas semilla, redeploy sin cambios, fallos parciales, backups y
persistencia de evidencias. No considerar este documento evidencia de despliegue.
