# Cuentas de Alerta Cruceña (Etapa 3: PT-13, PT-14, PT-44)

Cuentas propias de Alerta Cruceña, separadas de las cuentas locales del módulo
de agua (`dbo.Usuarios`). Plan: secciones 5.3, 7.2, 8 y 14 de
`docs/fair/PLAN_IMPLEMENTACION_FERIA.md`.

## Tablas (`ScriptDatabase/13_cuentas.sql`)

Idempotente; `--migrate-database` lo ejecuta después de `10_Asignaciones_Tracking.sql`.

| Tabla | Notas |
|---|---|
| `Cuentas` | `GoogleSub` e `IdUsuarioLocal` son únicos solo cuando no son NULL (índices filtrados). Una cuenta `Eliminada` no tiene `GoogleSub`, `IdUsuarioLocal`, `Email` ni `Nombre` (restricción `CK_Cuentas_Eliminada`). |
| `CuentaRoles` | `Ciudadano`, `Validador`, `Cuadrilla`, `Administrador`. `AsignadoPor` es la cuenta administradora (NULL para el `Ciudadano` inicial). |
| `LugaresGuardados` | `Geom` es `geography` POINT en SRID 4326; `CeldaH3` es el índice H3 como `BIGINT`. |
| `DispositivosPush`, `SuscripcionesZona`, `NotificacionesEnviadas` | Se borran al eliminar la cuenta. `NotificacionesEnviadas.IdIncidente` no tiene FK hasta que exista `dbo.Incidentes` (Etapa 5). |

El script no crea cuentas. La primera persona administradora se asigna a mano
después de su primer ingreso con Google:

```sql
INSERT dbo.CuentaRoles (IdCuenta, Rol, AsignadoPor, FechaAsignacion)
SELECT IdCuenta, 'Administrador', NULL, SYSUTCDATETIME()
FROM dbo.Cuentas WHERE Email = N'<correo verificado de la persona>' AND Estado = 'Activa';
```

Las siguientes se asignan con `PUT /api/admin/cuentas/{id}/roles`.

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
- `POST /api/auth/alerta/logout` revoca la sesión y borra las cookies.

## Equipo: Google o cuenta local (D30, V31)

1. La persona entra con Google y una administradora le asigna un rol del equipo.
2. Con ese rol llama `POST /api/cuentas/yo/vincular-local` con su usuario y
   contraseña locales (verificados con `AuthService`). Una cuenta local solo se
   vincula a una cuenta (`409` si ya está vinculada a otra).
3. Desde entonces `POST /api/auth/alerta/local` con las credenciales locales abre
   la sesión de la misma cuenta, con los mismos roles. Sin vínculo responde `403`.

`POST /api/auth/login` y el resto del módulo de agua no cambiaron: la cuenta
local sigue entrando con sus roles del agua, esté vinculada o no.

## Endpoints

| Método y ruta | Acceso | Respuestas |
|---|---|---|
| `POST /api/auth/google` | Anónimo | 200 sesión; 400 sin token; 401 token inválido o correo sin verificar; 403 cuenta suspendida; 503 sin `GoogleAuth:ClientIds` o sin acceso a Google. |
| `POST /api/auth/alerta/local` | Anónimo | 200 sesión; 401 credenciales; 403 sin vínculo o suspendida. |
| `GET /api/cuentas/yo` | Cuenta | Datos propios y roles (nunca el `sub` de Google). |
| `DELETE /api/cuentas/yo` | Cuenta | 204; 503 si falla un paso (la cuenta sigue activa y se puede reintentar). |
| `POST /api/cuentas/yo/vincular-local` | Validador, Cuadrilla o Administrador; límite por cuenta | 200; 400 credenciales; 409 ya vinculada. |
| `GET /api/admin/cuentas?q=&page=&pageSize=` | Administrador | Cuentas no eliminadas, más nuevas primero. |
| `PUT /api/admin/cuentas/{id}/roles` | Administrador | `{ "roles": [...] }` reemplaza los roles; 400 rol inválido o lista vacía; 404 cuenta inexistente o eliminada; 409 si la persona se quita a sí misma `Administrador`. Queda registrado quién asignó (`AsignadoPor` y el log `AlertaRolesAssigned`). |

## Eliminación de cuenta (D19, §14, V21)

`CuentaEliminacionService` ejecuta cada `ICuentaDatosEliminables` registrado y
después `MarcarEliminadaAsync` (quita roles, vínculo local, `GoogleSub`, correo y
nombre; `Estado = Eliminada`, `FechaEliminacion`), y revoca todas las sesiones.
Cada paso es idempotente.

- Hoy: `SqlDatosDeCuenta` borra `SuscripcionesZona`, `LugaresGuardados`,
  `DispositivosPush` y `NotificacionesEnviadas` de la cuenta.
- Etapa 5 (punto de extensión): registrar un paso que ponga
  `IdCuentaReportante = NULL` y `CuentaDesvinculadaEn` en los incidentes de la
  cuenta; los incidentes se conservan, anónimos.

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
- Opcionales: `RateLimits__PorCuenta__PermitLimit`, `RateLimits__PorCuenta__WindowSeconds`.
- Web: `VITE_GOOGLE_CLIENT_ID` (ver `frontend/docs/deployment.md`).

## Pruebas

- Sin SQL Server: `GoogleAuthEndpointTests`, `CuentaEndpointTests`,
  `LocalLoginRegressionTests`, `GoogleSigningKeysTests`, `CuentasScriptTests`
  (JWKS falso y repositorio en memoria).
- Con SQL Server en contenedor: `SqlCuentaRepositoryTests` (Testcontainers). Solo
  corren con `CI=true` (GitHub Actions) o `VISOR_SQL_CONTAINER_TESTS=1`; en local se
  informan como omitidas y no necesitan Docker.
