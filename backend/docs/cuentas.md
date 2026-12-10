# Cuentas de Alerta Cruceña (Etapa 3: PT-13, PT-14, PT-44)

Cuentas propias de Alerta Cruceña, separadas de las cuentas locales del módulo
de agua (`dbo.Usuarios`). Plan: secciones 5.3, 7.2, 8 y 14 de
`docs/fair/PLAN_IMPLEMENTACION_FERIA.md`.

## Tablas (`ScriptDatabase/13_cuentas.sql`)

Idempotente; `--migrate-database` lo ejecuta después de `11_Red_Vial.sql` y `12_Ruteo.sql` (ver `ruteo.md`) y antes de `14_Incidentes.sql` (ver `incidentes.md`), `15_Notificaciones.sql` (ver `notificaciones.md`), `16_Idempotencia_Incidentes.sql` y `17_Cuadrillas.sql` (ver `cuadrillas.md`).

| Tabla | Notas |
|---|---|
| `Cuentas` | `GoogleSub` e `IdUsuarioLocal` son únicos solo cuando no son NULL (índices filtrados). Una cuenta `Eliminada` no tiene `GoogleSub`, `IdUsuarioLocal`, `Email` ni `Nombre` (restricción `CK_Cuentas_Eliminada`). |
| `CuentaRoles` | `Ciudadano`, `Validador`, `Cuadrilla`, `Administrador`. `AsignadoPor` es la cuenta administradora (NULL para el `Ciudadano` inicial y para el `Administrador` asignado por configuración; el historial dice cuál). |
| `CuentaRolesHistorial` | Auditoría: una fila por cada rol asignado o retirado (`Accion` = `Asignado` o `Retirado`), con `AsignadoPor` = `IdCuenta` de la administradora, `configuracion` (administradores iniciales) o `sistema` (`Ciudadano` inicial; retiro de todos los roles al eliminar la cuenta) y `Fecha` (UTC). Se conserva al eliminar la cuenta. |
| `LugaresGuardados` | `Geom` es `geometry` POINT en SRID 4326 (X = longitud, Y = latitud), como todas las columnas espaciales del plan (§7); `CK_LugaresGuardados_Srid` exige SRID 4326. `CeldaH3` es el índice H3 como `BIGINT`. |
| `DispositivosPush`, `SuscripcionesZona`, `NotificacionesEnviadas` | Se borran al eliminar la cuenta. `14_Incidentes.sql` agrega `FK_NotificacionesEnviadas_Incidente`; `15_Notificaciones.sql` agrega `DispositivosPush.AvisosPendientes` y la unicidad por tipo, cuenta e incidente de `NotificacionesEnviadas`. Uso y endpoints en `notificaciones.md`. |

### Migración de `LugaresGuardados.Geom` (geography → geometry)

La primera versión del script creaba `Geom` como `geography`. El script actual lo
detecta (`sys.columns` + `sys.types`) y, en una sola transacción, agrega
`GeomPlano geometry`, copia cada punto con
`geometry::STGeomFromWKB(Geom.STAsBinary(), 4326)` (mismo X = longitud,
Y = latitud), borra la columna vieja, renombra `GeomPlano` a `Geom`, la deja
`NOT NULL` y después agrega `CK_LugaresGuardados_Srid`. Si `Geom` ya es
`geometry` no hace nada. No hace falta ningún paso manual: basta
`--migrate-database`. Probado en CI (`SqlCuentaRepositoryTests`).

### Primera persona administradora: `ADMIN_EMAIL` y `ADMIN_PASSWORD` (T35, S12)

Ningún script crea cuentas (ni de Alerta Cruceña ni del módulo de agua; las precargadas `admin`, `Juan` y `Pedro` se
quitaron). En una base nueva, **esta es la forma** de tener la primera cuenta administradora:

- Variables del recurso (o del `.env` local): `ADMIN_EMAIL` y `ADMIN_PASSWORD`, o `ADMIN_PASSWORD_FILE` (ruta a un
  archivo con la contraseña; gana sobre `ADMIN_PASSWORD`). Se leen con la configuración normal de .NET.
- Al arrancar la API (también en `--container-api`, después de que `init` aplicó los scripts), si no existe un
  usuario local con ese login ni una cuenta con ese correo (sin distinguir mayúsculas), crea **en una sola
  transacción** (bloqueo de aplicación + lectura serializable: varias instancias que arrancan juntas crean una sola):
  - el usuario local `dbo.Usuarios` con login = el correo (en minúsculas), la contraseña con el mismo hash que todo
    usuario local (`UserManagementService.HashPassword`: PBKDF2-SHA256, sal aleatoria, 100000 iteraciones), el rol
    `Administrador` del módulo de agua y todos los menús activos;
  - la cuenta de Alerta Cruceña vinculada a ese usuario (D30) con ese correo, sin Google, y el rol `Administrador`
    (historial `AsignadoPor = 'configuracion'`).
  - Log `AdministradorInicialCreado` (`login = cuenta:<id>`, `reason = usuario:<id>`), sin correo ni contraseña.
- La persona entra con el correo y la contraseña en el panel (`POST /api/auth/alerta/local`, «Ingresar con usuario
  local» en `/panel`) y en el módulo de agua (`POST /api/auth/login`). Si después entra con Google con el **mismo
  correo verificado**, llega a la misma cuenta: `UpsertGoogleAsync` le asigna esa identidad de Google a la cuenta
  activa sin Google cuyo correo coincide (solo la crea este arranque).
- **Nunca cambia una cuenta existente**: si el login o el correo ya existen (de un arranque anterior, de Google o de
  la web), no toca contraseña, roles ni estado y escribe una sola línea: «Administrador inicial: ya existe una cuenta
  con ADMIN_EMAIL; no se modificó.». Reiniciar la API es un no-op.
- **La API no arranca** (código 1, una línea fija en la salida de error, sin la contraseña ni su largo) si hay solo
  una de las dos variables, si `ADMIN_EMAIL` no es un correo de hasta 50 caracteres (`dbo.Usuarios.Login`), si la
  contraseña no tiene al menos 16 caracteres con mayúscula, minúscula, dígito y símbolo (la misma política que
  `--container-bootstrap`), si `ADMIN_PASSWORD_FILE` no se puede leer o si la base no permite crear la cuenta.
- Sin ninguna de las dos no se crea nada; si la base no tiene una cuenta administradora activa, la API lo advierte
  en el log y arranca igual.
- **Después del primer ingreso**: cambiar la contraseña en la web («Cambiar contraseña» del perfil del módulo de agua;
  vale para el panel, que usa el mismo usuario local) y borrar `ADMIN_PASSWORD` del `.env` o de Coolify. Dejarla no
  cambia nada (la cuenta ya existe), pero el valor viejo seguiría guardado en la configuración del recurso.
- Bases que todavía tienen las cuentas precargadas `admin`, `Juan` y `Pedro`: desactivarlas con el procedimiento de
  `ScriptDatabase/03_Crear_Usuario.md`; `ADMIN_EMAIL` no las toca.

Prueban esto `AdministradorEntornoTests` (en memoria) y `ContainerDatabaseSqlTests` (SQL Server, solo CI: una sola
cuenta con cuatro arranques simultáneos, ingreso local, mismo id al entrar con Google).

### Otras administradoras por correo de Google (configuración)

Además de la anterior, otras administradoras pueden salir de la configuración:

- `AlertaCrucena__AdministradoresIniciales`: correos de Google separados por comas
  (sin distinguir mayúsculas; se ignoran espacios y entradas vacías).
- Al entrar con Google, si el correo del token está **verificado** y está en la
  lista, la cuenta (nueva o existente, activa) recibe `Administrador`. Queda en
  `CuentaRolesHistorial` con `AsignadoPor = 'configuracion'` y en el log
  `AlertaRolesAssigned` con `login = configuracion`. Un correo sin verificar nunca
  la recibe (Google ya rechaza el ingreso con `401`). Una cuenta suspendida no
  recibe nada.
- **Quitar un correo de la lista no retira el rol**: la cuenta sigue siendo
  administradora. Para retirarlo, otra administradora usa
  `PUT /api/admin/cuentas/{id}/roles`.

Las siguientes se asignan con `PUT /api/admin/cuentas/{id}/roles`.

### Siempre queda una administradora activa

Ningún cambio puede dejar cero cuentas activas con `Administrador`, lo haga quien
lo haga: `PUT /api/admin/cuentas/{id}/roles` responde `409` («No puede quedar
Alerta Cruceña sin una persona administradora activa…») y
`DELETE /api/cuentas/yo` de la última administradora activa responde `409`
(«Sos la única persona administradora activa…») sin borrar ningún dato. El
repositorio lo verifica dentro de la transacción (`UPDLOCK, HOLDLOCK` sobre las
demás administradoras). Hoy no hay endpoint de suspensión; cuando exista debe
aplicar la misma regla.

## Sesiones y tipos de identidad

- `POST /api/auth/google` (`{ "idToken": "...", "rememberMe": false }`) valida el ID
  token de Google: firma RS256 contra el JWKS de Google
  (`https://www.googleapis.com/oauth2/v3/certs`, en caché según `max-age`, con una
  descarga extra como máximo por minuto ante un `kid` desconocido), emisor
  `accounts.google.com` o `https://accounts.google.com`, audiencia en
  `GoogleAuth:ClientIds`, vencimiento (2 min de tolerancia) y
  `email_verified = true`. Crea la cuenta con el rol `Ciudadano` o la encuentra por
  `sub`.
- La API emite su propia sesión con la misma clave (`Jwt:SigningKey`), la misma
  duración y el mismo registro de sesiones que el módulo de agua, pero con
  audiencia `AlertaCrucena.Api`, `sub` = `IdCuenta` y `principal_type = cuenta`.
  El esquema por defecto (agua) rechaza estos tokens y el esquema `Alerta`
  rechaza los del agua: un ciudadano no llega a ningún endpoint del módulo de agua.
- Android usa `Authorization: Bearer`; la web, las cookies
  `alerta-crucena.access` y `alerta-crucena.refresh` (mismas opciones que las del
  agua, ver `seguridad.md` S4). `CrossSiteRequestGuard` también las considera.
- `POST /api/auth/alerta/refresh` (cookie o `{ "refreshToken": "..." }`) vuelve a
  leer la cuenta: los roles nuevos se aplican al renovar (como máximo 15 minutos
  después del cambio). Una cuenta suspendida o eliminada no renueva.
- `POST /api/auth/alerta/logout` revoca la sesión y borra las cookies. Acepta un cuerpo JSON
  opcional `{ "refreshToken"?: "...", "idDispositivo"?: "<id>" }`: el dispositivo push
  queda `Activo = 0` solo si pertenece a la cuenta de una sesión activa que esta llamada
  cerró. Un id de otra cuenta, un id mal formado o una sesión ya cerrada no cambian nada y la
  respuesta es siempre 204 sin cuerpo (ver `notificaciones.md`). Si falla el almacenamiento
  de dispositivos, la sesión igual se cierra (queda en el log `AlertaLogout`).

## Equipo: Google o cuenta local (D30, V31)

"El equipo entra al panel con Google o con su cuenta local." Cuatro caminos al vínculo:

1. **La propia persona (con Google):** entra con Google, una administradora le
   asigna un rol del equipo y ella llama `POST /api/cuentas/yo/vincular-local` con
   su usuario y contraseña locales (verificados con `AuthService`).
2. **Una administradora vincula una cuenta existente:**
   `PUT /api/admin/cuentas/{id}/usuario-local` con `{ "login": "..." }`. La cuenta
   debe tener un rol del equipo.
3. **Una administradora crea la cuenta de alguien sin Google:**
   `POST /api/admin/cuentas/local` con `{ "login": "...", "roles": ["Cuadrilla"] }`.
   Crea una cuenta sin `GoogleSub` ni correo, con el nombre del usuario local,
   vinculada y con esos roles (al menos uno del equipo). Si esa persona entra
   después con Google obtiene otra cuenta (ciudadana); no se fusionan.
4. **Una administradora crea un integrante nuevo en un paso (T51, S27):**
   `POST /api/admin/cuentas/equipo` con
   `{ "email": "...", "nombre": "...", "login": "...", "password": "...", "roles": ["Cuadrilla"] }`.
   En una sola transacción crea el usuario local (`dbo.Usuarios`, activo, sin roles ni
   menús del módulo de agua, contraseña con el mismo hash PBKDF2 de todo usuario local) y
   la cuenta de Alerta vinculada a él, con el correo en minúsculas (no verificado), el
   nombre y los roles, asignados por la administradora (`CuentaRoles.AsignadoPor`,
   `CuentaRolesHistorial` y el log `AlertaTeamMemberCreated`, que nunca lleva la
   contraseña). Sin `login`, el usuario local es el correo; sin `roles`, `Cuadrilla`.
   La persona entra con ese usuario y contraseña (`POST /api/auth/alerta/local`) o con
   Google usando el mismo correo verificado: Google toma una cuenta por correo **solo**
   si está vinculada a un usuario local y todavía no tiene identidad de Google (la regla
   de a7ea17d, sin cambios), y esta lo está. Al entrar con Google, el correo y el nombre
   pasan a ser los de su cuenta de Google.
   Validación (400, mensaje exacto): «Indicá un correo válido.»; «Indicá el nombre de la
   persona (hasta 120 caracteres).»; «El usuario local debe tener de 1 a 50 caracteres y
   no puede ser admin, Juan ni Pedro. Si lo dejás vacío se usa el correo.» (un correo de
   más de 50 caracteres necesita un `login`); «La contraseña inicial necesita al menos 16
   caracteres, con mayúscula, minúscula, número y símbolo.» (la misma política que
   `ADMIN_PASSWORD` y `--create-admin`); rol inválido o sin rol del equipo, como en
   `POST /api/admin/cuentas/local`. Duplicados (409, no cambia nada): «Ya existe un
   usuario local con ese nombre de usuario. Elegí otro o vinculá ese usuario a una cuenta
   existente.» y «Ya existe una cuenta de Alerta Cruceña con ese correo. Buscala en la
   lista y asignale los roles desde ahí.» (sin distinguir mayúsculas). Para alguien que ya
   entró con Google, el camino es asignarle el rol con `PUT /api/admin/cuentas/{id}/roles`.

Una cuenta local solo se vincula a una cuenta (`409` si ya está vinculada a otra).
Desde entonces `POST /api/auth/alerta/local` con las credenciales locales abre la
sesión de la misma cuenta, con los mismos roles (`/panel` ofrece "Ingresá con tu
cuenta local del equipo"). Sin vínculo responde `403` con «Tu cuenta local todavía
no está vinculada a Alerta Cruceña. Ingresá con Google y vinculala desde tu cuenta,
o pedile a una persona administradora que la vincule.»

`POST /api/auth/login` y el resto del módulo de agua no cambiaron: la cuenta
local sigue entrando con sus roles del agua, esté vinculada o no. La única
diferencia es el límite de intentos fallidos (abajo), compartido por los tres
endpoints que verifican credenciales locales.

## Intentos fallidos con credenciales locales

`POST /api/auth/login`, `POST /api/auth/alerta/local` y
`POST /api/cuentas/yo/vincular-local` comparten `LoginAttemptThrottle`
(en memoria, por instancia de la API):

- Cuenta los fallos de credenciales en una ventana fija, por usuario normalizado
  (sin espacios, sin distinguir mayúsculas) y por IP del cliente.
- Al llegar al límite de cualquiera de las dos claves, responde `429` con
  `Retry-After` y «Demasiados intentos fallidos de inicio de sesión. Esperá unos
  minutos y volvé a intentar.» sin verificar la contraseña, hasta que termina la
  ventana.
- Un ingreso correcto reinicia el contador de ese usuario; el de la IP sigue
  (una cuenta válida no sirve para reiniciar el contador de una dirección).
- Los campos vacíos y los errores de infraestructura (`503`) no cuentan.
- Configuración: `RateLimits__Login__MaxFallosPorUsuario` (5),
  `RateLimits__Login__MaxFallosPorIp` (20), `RateLimits__Login__VentanaSegundos` (900).
- La IP es `Connection.RemoteIpAddress`. Detrás de Traefik es la IP del cliente
  cuando el proxy está configurado como confiable (`ForwardedHeaders__KnownProxies` o
  `ForwardedHeaders__KnownNetworks`, T30; ver `seguridad.md`). Sin esa configuración
  es la IP del proxy y el límite por IP actúa como límite global de fallos; el
  límite por usuario funciona igual.

## Endpoints

| Método y ruta | Acceso | Respuestas |
|---|---|---|
| `POST /api/auth/google` | Anónimo | 200 sesión; 400 sin token; 401 token inválido o correo sin verificar; 403 cuenta suspendida; 503 sin `GoogleAuth:ClientIds` o sin acceso a Google. |
| `POST /api/auth/alerta/local` | Anónimo | 200 sesión; 401 credenciales; 403 sin vínculo o suspendida; 429 demasiados intentos fallidos. |
| `GET /api/cuentas/yo` | Cuenta | Datos propios y roles (nunca el `sub` de Google). |
| `DELETE /api/cuentas/yo` | Cuenta | 204; 409 si es la última administradora activa; 503 si falla un paso (la cuenta sigue activa y se puede reintentar). |
| `POST /api/cuentas/yo/vincular-local` | Validador, Cuadrilla o Administrador; límite por cuenta | 200; 400 credenciales; 409 ya vinculada; 429 demasiados intentos fallidos. |
| `GET /api/admin/cuentas?q=&rol=&page=&pageSize=` | Administrador | Cuentas no eliminadas, más nuevas primero (incluye `codigoCuadrilla`). `rol` (T51; `Cuadrilla`, `Validador`, `Administrador` o `Ciudadano`, sin distinguir mayúsculas) deja solo las cuentas con ese rol; un rol inválido responde 400. |
| `PATCH /api/admin/cuentas/{id}` | Administrador | `{ "codigoCuadrilla"?: "C-02" \| null }` asigna o quita el código de cuadrilla (1 a 8 letras ASCII, números o guion, en mayúsculas; único entre cuentas con código; omitido mantiene). 200 con la cuenta; 400 código inválido; 404 cuenta inexistente o eliminada; 409 sin rol `Cuadrilla` (al asignar) o código duplicado. Registra `AlertaCodigoCuadrillaAssigned` solo si cambia. |
| `PUT /api/admin/cuentas/{id}/roles` | Administrador | `{ "roles": [...] }` reemplaza los roles; 400 rol inválido o lista vacía; 404 cuenta inexistente o eliminada; 409 si la persona se quita a sí misma `Administrador` o si no quedaría ninguna administradora activa. Queda registrado quién asignó (`AsignadoPor`, `CuentaRolesHistorial` y el log `AlertaRolesAssigned`). |
| `GET /api/admin/cuentas/{id}/historial-roles` | Administrador | `{ items: [{ rol, accion, asignadoPor, fecha }] }`, del más antiguo al más nuevo (también de cuentas eliminadas); 404 cuenta inexistente. |
| `PUT /api/admin/cuentas/{id}/usuario-local` | Administrador | `{ "login": "..." }` vincula un usuario local activo; 200; 400 sin usuario; 404 usuario local o cuenta inexistente; 409 la cuenta no tiene rol del equipo, ya está vinculada a otro usuario, o el usuario ya está vinculado a otra cuenta. |
| `POST /api/admin/cuentas/equipo` | Administrador | `{ "email", "nombre", "login"?, "password", "roles"? }` crea el usuario local y la cuenta vinculada en una transacción (camino 4 de arriba); 201 con la cuenta; 400 validación; 409 usuario local o correo ya usados. |
| `POST /api/admin/cuentas/local` | Administrador | `{ "login": "...", "roles": [...] }` crea una cuenta del equipo sin Google; 201; 400 sin usuario, rol inválido o sin rol del equipo; 404 usuario local inexistente; 409 el usuario ya está vinculado. |

## Eliminación de cuenta (D19, §14, V21)

`CuentaEliminacionService` primero rechaza a la última administradora activa
(`409`, sin borrar nada), ejecuta cada `ICuentaDatosEliminables` registrado y
después `MarcarEliminadaAsync` (quita roles con su fila `Retirado`/`sistema` en el historial, vínculo local, `GoogleSub`, correo y
nombre; `Estado = Eliminada`, `FechaEliminacion`), y revoca todas las sesiones.
Cada paso es idempotente.

- `SqlDatosDeCuenta` borra `SuscripcionesZona`, `LugaresGuardados`,
  `DispositivosPush` y `NotificacionesEnviadas` de la cuenta. Cubre también lo que
  escribe la Etapa 8 (`notificaciones.md`); probado en CI
  (`SqlNotificacionRepositoryTests`).
- `IncidentesDeCuenta` (Etapa 5) pone `IdCuentaReportante = NULL` y
  `CuentaDesvinculadaEn` en los incidentes de la cuenta; los incidentes se
  conservan, anónimos (ver `incidentes.md`).
- `OrdenesDeCuenta` (Etapa 7, T22) cancela las órdenes de cuadrilla abiertas de la
  cuenta (`Asignada` u `Observada` → `Cancelada`, con `FechaCierre`) y pone
  `IdCuenta = NULL` y `CuentaDesvinculadaEn` en todas sus órdenes y ejecuciones. Las
  filas, resultados, observaciones y fotos se conservan, anónimas; las fotos siguen la
  retención de 90 días. El incidente de una orden cancelada puede recibir una orden
  nueva para otra cuadrilla (ver `cuadrillas.md`).

Si la persona vuelve a entrar con la misma cuenta de Google, empieza una cuenta
nueva, sin datos ni roles anteriores.

## Límites por cuenta

`AccountRateLimits.PorCuenta` (`"por-cuenta"`): ventana fija por cuenta,
`RateLimits:PorCuenta:PermitLimit` (30) solicitudes cada
`RateLimits:PorCuenta:WindowSeconds` (60). Excedido: `429` con `Retry-After`.
Los endpoints lo activan con `.RequireRateLimiting(AccountRateLimits.PorCuenta)`;
otros presupuestos se agregan con `AddPorCuentaPolicy`. `UseRateLimiter()` va
después de `UseAuthorization()`. No limita solicitudes sin cuenta.

## Configuración en producción (solo nombres)

- `GoogleAuth__ClientIds`: IDs de cliente OAuth de Android y de la web, separados por comas.
- `Jwt__SigningKey` (ya existente).
- `CORS_ALLOWED_ORIGINS` (ya existente; `https://alerta.devhooh.com`).
- `AlertaCrucena__AdministradoresIniciales`: correos de Google verificados de las primeras administradoras, separados por comas.
- `ADMIN_EMAIL` y `ADMIN_PASSWORD` (o `ADMIN_PASSWORD_FILE`): primera cuenta administradora con usuario local (arriba).
- Opcionales: `RateLimits__PorCuenta__PermitLimit`, `RateLimits__PorCuenta__WindowSeconds`,
  `RateLimits__Login__MaxFallosPorUsuario`, `RateLimits__Login__MaxFallosPorIp`, `RateLimits__Login__VentanaSegundos`.
- Web: `VITE_GOOGLE_CLIENT_ID` (ver `frontend/docs/deployment.md`).

## Pruebas

- Sin SQL Server: `GoogleAuthEndpointTests`, `CuentaEndpointTests`,
  `AdministradoresInicialesTests`, `AdministradorEntornoTests`, `AdminCuentaLocalTests`, `AdminIntegranteEquipoTests`, `UltimoAdministradorTests`,
  `LogoutDispositivoTests`,
  `LoginThrottleTests`, `LocalLoginRegressionTests`, `GoogleSigningKeysTests`,
  `CuentasScriptTests`, `CodigoCuadrillaScriptTests`, `CodigoCuadrillaTests` (JWKS falso y repositorio en memoria).
- Con SQL Server en contenedor: `SqlCuentaRepositoryTests` (Testcontainers). Solo
  corren con `CI=true` (GitHub Actions) o `VISOR_SQL_CONTAINER_TESTS=1`; en local se
  informan como omitidas y no necesitan Docker.
