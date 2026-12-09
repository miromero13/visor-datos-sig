# Usuarios del módulo de agua: primer administrador y cuentas precargadas

Ningún script de `ScriptDatabase/` crea usuarios (T35, S11). Los scripts `01` y `07` solo cargan el catálogo de roles
(`Administrador`, `Catastro`, `Lecturador`, `Cortador`, `Reconexion`) y el `08`, el de menús. Las contraseñas se
guardan con PBKDF2-SHA256, sal aleatoria de 32 bytes y 100.000 iteraciones (`UserManagementService`).

**La forma de tener el primer administrador es `ADMIN_EMAIL` + `ADMIN_PASSWORD`** (o `ADMIN_PASSWORD_FILE`): al
arrancar, la API crea una sola cuenta con ese correo como usuario local, con rol `Administrador` en el módulo de agua y
en Alerta Cruceña, y nunca cambia una cuenta que ya exista. Detalle, política de contraseña y qué hacer después del
primer ingreso: `backend/docs/cuentas.md`. Sin esas variables quedan los dos caminos de abajo, según cómo se preparó la
base. Los demás usuarios (operadores
de GeoIT, lecturadores, cortadores) los crea ese administrador desde la web: **Administración → Usuarios**
(`POST /api/users`). Las cuentas de Alerta Cruceña son otra cosa (Google y `AlertaCrucena__AdministradoresIniciales`):
ver `backend/docs/cuentas.md`.

## Con Docker Compose (producción): `--container-bootstrap`

El servicio `init` corre `--container-bootstrap` sobre una base nueva: aplica los scripts, crea la cuenta
`SIG_BOOTSTRAP_ADMIN_USERNAME` (por defecto `sig-admin`) con la clave aleatoria que generó `secret-init`, le da el rol
`Administrador` y todos los menús, y escribe el marcador. La clave solo la lee el operador en la consola de Coolify del
servicio `init` (`/run/secrets/admin/password`). Detalle: `backend/docs/sqlserver-compose.md`.

## Sin Compose (`--migrate-database`, desarrollo local): `--create-admin`

Después de `--migrate-database`, una sola vez:

```sh
export ConnectionStrings__MigrationDb='<cadena-de-conexión-a-VisorDatosSIG>'
# La clave va por la entrada estándar (nunca como argumento ni variable de entorno) y no se muestra al escribirla.
stty -echo; IFS= read -r CLAVE; stty echo
printf '%s\n' "$CLAVE" | dotnet run --project backend/VisorDatosSig.Api -- --create-admin <login>
unset CLAVE
```

- Crea el usuario activo `<login>` con el rol `Administrador` y todos los menús activos, reutilizando
  `UserManagementService` (misma normalización, unicidad y hash que la web).
- Se niega (código 1, sin tocar la base) si ya hay un usuario activo con rol `Administrador`, si el login está vacío,
  tiene más de 50 caracteres o es `admin`, `Juan` o `Pedro` (los nombres de las cuentas precargadas de versiones
  anteriores), si el login ya existe, o si la clave no tiene al menos 16 caracteres con mayúscula, minúscula, dígito y
  símbolo.
- Nunca imprime la clave ni el detalle de un error de SQL Server.

## Bases que ya tienen las cuentas precargadas (`admin`, `Juan`, `Pedro`)

Las versiones anteriores de los scripts `01` y `07` creaban `admin`, `Juan` y `Pedro` con contraseñas publicadas en
este repositorio. Los scripts actuales **no** las borran ni las cambian (nunca borran filas existentes). En una base
creada por `--container-bootstrap` ya quedaron desactivadas al inicializarla; en una base creada con
`--migrate-database` siguen activas. Procedimiento manual, una sola vez:

1. Hacer un respaldo probado de la base ([respaldos](../docs/fair/operacion/respaldos.md)).
2. Ver en qué estado están:

   ```sql
   SELECT u.IdUsuario, u.Login, u.Activo, r.NombreRol
   FROM dbo.Usuarios u
   LEFT JOIN dbo.UsuariosRoles ur ON ur.IdUsuario = u.IdUsuario
   LEFT JOIN dbo.Roles r ON r.IdRol = ur.IdRol
   WHERE u.Login IN (N'admin', N'Juan', N'Pedro');
   ```

3. Desactivarlas (no se borran: las asignaciones, recorridos y ejecuciones que las referencian se conservan, y una
   cuenta desactivada no puede iniciar sesión en la web ni en GeoIT):

   ```sql
   UPDATE dbo.Usuarios SET Activo = 0 WHERE Login IN (N'admin', N'Juan', N'Pedro');
   ```

4. Si `admin` era el único administrador, crear el nuevo con `--create-admin` (arriba); con Compose, el
   administrador es la cuenta de `--container-bootstrap`. Si una persona real usaba `Juan` o `Pedro`, el
   administrador le crea un usuario propio desde **Administración → Usuarios** y le reasigna el trabajo pendiente;
   no reactivar las cuentas precargadas.
5. Si una de esas cuentas tiene que seguir activa por un motivo que el equipo decida, su titular cambia la clave en
   cuanto entra (`POST /api/auth/change-password`, «Cambiar contraseña» en la web) por una nueva que nadie más conozca.
   Hasta ese cambio, cualquiera que lea el historial del repositorio puede entrar con ella.
