# Seguridad de la API (Etapa 1, hallazgos S1–S7)

Correcciones de los hallazgos de la sección 4.3 del plan
(`docs/fair/PLAN_IMPLEMENTACION_FERIA.md`). Cada una tiene pruebas en
`VisorDatosSig.Api.Tests` o en `backend/scripts/test-container-secrets.sh`.

## S1 — `ejecutar-corte` solo para el operador asignado

`POST /api/mobile/ejecutar-corte` pasa la identidad del token al servicio. La
consulta filtra por `IdAsignacionDetalle` **y** por `Asignaciones.IdUsuario`.
Una tarea ajena o inexistente responde `404` («La tarea no existe o no está
asignada a tu usuario.») sin tocar la base ni guardar la foto. Antes, una tarea
inexistente respondía `200` con `succeeded: false`.

## S2 — Evidencias

- Solo JPEG, PNG y WebP, reconocidos por la estructura del archivo (no por el
  nombre ni por el tipo declarado). HTML, SVG y cualquier otro contenido: `400`
  («La foto de evidencia debe ser una imagen JPEG, PNG o WebP.»). Máximo 20 MB.
- Se reescriben sin metadatos: EXIF (GPS, dispositivo), XMP, comentarios y
  bloques de texto. En JPEG se conserva solo la orientación.
- Se guardan en `Evidence:StoragePath` (por defecto
  `{ContentRoot}/uploads/evidencias`, el volumen `sig-evidence-data`). Ya no hay
  estático `/uploads`.
- Descarga: `GET /api/evidencias/{archivo}`, con sesión, `nosniff` y el tipo del
  contenido real. Los archivos antiguos que no sean imagen no se sirven.
- Las URLs guardadas como `/uploads/evidencias/...` se devuelven como
  `/api/evidencias/...` en los detalles de asignación y en `mis-asignaciones`.

## S3 — Errores de SQL

Las rutas `/api/asignaciones/*` responden `503` con un mensaje fijo; el detalle
de SQL Server queda solo en el log.

## S4 — CORS y cookies

- Producción: orígenes permitidos solo desde `CORS_ALLOWED_ORIGINS`
  (separados por comas, p. ej. `https://alerta.devhooh.com`). Sin la variable no
  se acepta ningún origen cruzado. Ya no hay dominios por defecto en el código.
- `Development`: además `localhost` y `127.0.0.1` en cualquier puerto.
  `dotnet run` usa `Properties/launchSettings.json`, que fija `Development` y
  `http://localhost:5000`.
- Cookies de sesión: `HttpOnly`, `SameSite=Strict` y `Secure` (salvo
  `Development` por HTTP). Web y API (`alerta.devhooh.com` /
  `api-alerta.devhooh.com`) son el mismo sitio. Solo un origen configurado de
  otro sitio recibe `SameSite=None; Secure`.
- Las cuentas de Alerta Cruceña usan sus propias cookies
  (`alerta-crucena.access`, `alerta-crucena.refresh`) con las mismas opciones; ver
  `cuentas.md`.

## S5 — Solicitudes cruzadas

`CrossSiteRequestGuard` protege todo `POST`, `PUT`, `PATCH` y `DELETE`:

- Con `Origin`: debe ser el propio origen de la API o uno permitido; si no, `403`.
- Sin `Origin`, con cookies de sesión (del agua o de Alerta Cruceña) y sin
  `Authorization`: el `Referer` debe ser permitido; si no, `403`.
- Sin cookies ni `Origin` (app Android con Bearer, scripts): pasa.

Los endpoints con `.DisableAntiforgery()` (`/api/migrations/validate`,
`/api/migrations/execute`, `/api/shapefile-sources/analyze`,
`/api/mobile/ejecutar-corte`) la mantienen porque la web no envía token
antiforgery; quedan cubiertos por la guarda y por `SameSite=Strict`.

## S6 — Android

`usesCleartextTraffic` se quitó del manifiesto. `res/xml/network_security_config.xml`
de `main` rechaza HTTP; solo `src/debug` lo permite.

## S7 — Contenedor

La imagen corre como `USER 10001:10001`; `/app/uploads` pertenece a ese usuario
con modo 0750 (antes `chmod -R 777`). Ver `sqlserver-compose.md` para el
modelo de propietarios de las credenciales.

## Intentos fallidos de inicio de sesión (T10b)

`POST /api/auth/login`, `POST /api/auth/alerta/local` y
`POST /api/cuentas/yo/vincular-local` limitan los fallos de credenciales locales
por usuario normalizado y por IP (`LoginAttemptThrottle`): al pasar el límite
responden `429` con `Retry-After` sin verificar la contraseña. Un ingreso
correcto bajo el límite responde igual que antes. La IP es
`Connection.RemoteIpAddress`: detrás de Traefik es la del cliente solo si el proxy
está configurado como confiable (ver «Proxy inverso» más abajo). Detalle y
configuración en `cuentas.md`.

## Endurecimiento para publicar (Etapa 11, T30)

### Proxy inverso: IP y esquema del cliente

En producción la API corre detrás de Traefik (Coolify). `ProxyForwardedHeaders`
aplica `X-Forwarded-For` y `X-Forwarded-Proto` **solo** si el par TCP directo es
un proxy configurado:

- `ForwardedHeaders__KnownProxies`: IPs del proxy, separadas por comas;
- `ForwardedHeaders__KnownNetworks`: redes CIDR, separadas por comas (por ejemplo la
  red Docker de Coolify, que se ve con `docker network inspect coolify`);
- `ForwardedHeaders__ForwardLimit` (1): proxies delante de la API.

Sin ninguna de las dos listas no se agrega el middleware y las cabeceras se
ignoran, como antes; tampoco se confía en loopback (el valor por defecto de
ASP.NET Core). Una entrada inválida detiene el arranque con el nombre de la
variable. No uses `ASPNETCORE_FORWARDEDHEADERS_ENABLED`: confía en cualquier
origen.

Con el proxy configurado, `Connection.RemoteIpAddress` es la IP que vio Traefik
(se toma la última de `X-Forwarded-For`, la que agrega el proxy; lo que el cliente
escribió a la izquierda no se usa) y `Request.Scheme` es `https`. El middleware va
primero en `Program.cs`, antes de CORS, la guarda de solicitudes entre sitios, la
autenticación, `LoginAttemptThrottle`, los límites por IP y el registro de
solicitudes. Una cabecera falsificada por alguien que no es el proxy no cambia
nada (`ProxyForwardedHeadersTests`).

### Errores internos fuera de las respuestas

Ninguna respuesta HTTP devuelve el texto de una excepción interna.
`ErroresPublicos.Detalle` deja pasar solo mensajes deliberados: los que lanza el
código de la API (sus validaciones) o un `ArgumentException` exacto sin nombre de
parámetro. Todo lo demás (texto del framework, del driver de SQL Server o de una
biblioteca, por ejemplo «Keyword not supported» o «Value cannot be null.
(Parameter …)», y la falta de cadena de conexión, `ConexionNoConfiguradaException`)
se reemplaza por un mensaje fijo con el mismo código de estado y va solo al log:

- 400: «La solicitud no es válida. Revisá los datos e intentá de nuevo.»
- 409, 422 y 429 de reportes: «No se pudo completar la operación. Revisá los datos e intentá de nuevo.»
- reportes en segundo plano: «No se pudo generar el reporte. Intentá nuevamente.»

Se aplica a las rutas del módulo de agua (`/api/migrations/*`, `/api/search`,
`/api/layers/*`, `/api/users`, `/api/roles`, `/api/asignaciones/*`, `/api/exports`,
`/api/reports/*`, `/api/report-templates/*`, `/api/mobile/tracking` y `/api/mobile/ejecutar-corte`) y a la
validación de incidentes de Alerta Cruceña. La forma de las respuestas no cambia
(ProblemDetails con el mismo `title` y `status`), así la app GeoIT sigue igual
(`ErroresPublicosTests`). Las demás rutas de Alerta ya respondían con mensajes fijos.

### Límite por IP en `/api/public/*`

`GET /api/public/incidentes`, `/api/public/tipos-incidente`, `/api/public/servicios`,
`/api/public/accesibilidad` y `/api/public/clima/alerta` usan la política
`publico-por-ip`: ventana fija por IP de cliente, `RateLimits__Publico__PermitLimit`
(300) solicitudes cada `RateLimits__Publico__WindowSeconds` (60) s. Al pasarlo
responden 429 con `Retry-After` y «Hiciste demasiadas solicitudes seguidas. Esperá
un momento y volvé a intentar.». El valor es amplio a propósito: en la feria muchos
teléfonos comparten una IP. Detrás de Traefik la IP es la del cliente solo con el
proxy configurado; si no, todo el tráfico comparte la IP del proxy
(`LimitePublicoPorIpTests`).

### Token del hub fuera de los logs

El hub `/hubs/operacion` acepta la sesión como `?access_token=` (los WebSockets del
navegador no mandan cabeceras). Las líneas de solicitud de ASP.NET Core
(`Microsoft.AspNetCore.Hosting.Diagnostics`) escriben la URL con la query, así que
esa categoría se corta por debajo de Warning en el código (`RegistroSolicitudes`),
después de las reglas de configuración: `Logging__LogLevel__*` no la vuelve a
encender. En su lugar la API escribe su propia línea, solo con la ruta:
«HTTP {método} {ruta} respondió {estado} en {ms} ms» (`RegistroSolicitudesTests`).

**Advertencia para el despliegue:** el registro de acceso de Traefik (fuera de la
API) guarda la URL completa si está activado. Antes de publicar, en Coolify, dejalo
desactivado o configurá Traefik para no guardar la query
(por ejemplo `--accesslog.fields.names.RequestPath=drop`; a verificar contra la
versión de Traefik que usa Coolify); si no, el token
del hub queda en ese log. El token vence con la sesión de acceso (minutos), pero el
log no debe guardarlo.

## Sin cuentas precargadas ni simulaciones (T35, S11)

- Ningún script de `ScriptDatabase/` crea usuarios. Versiones anteriores de los scripts `01` y `07` creaban `admin`,
  `Juan` y `Pedro` con contraseñas publicadas en el repositorio; ya no, y `03_Crear_Usuario.md` no publica ninguna
  contraseña.
- La primera cuenta administradora sale de `ADMIN_EMAIL` + `ADMIN_PASSWORD` (o `ADMIN_PASSWORD_FILE`) al arrancar la
  API (S12, `cuentas.md`): una sola cuenta, con rol `Administrador` en Alerta Cruceña y en el módulo de agua, que nunca
  se sobrescribe. La contraseña cumple la misma política que la de `--container-bootstrap` (16 caracteres con
  mayúscula, minúscula, dígito y símbolo); no se escribe en logs ni en mensajes, tampoco su largo. Es un secreto en la
  configuración del recurso: cambiarla en la web al primer ingreso y quitar la variable. Alternativas sin variables:
  `--container-bootstrap` (clave aleatoria, Compose) y `--create-admin <login>` (clave por la entrada estándar, una
  sola vez, se niega si ya hay un administrador activo). `admin`, `Juan` y `Pedro` quedan reservados en esos dos.
- Los scripts nunca borran ni desactivan filas existentes. Una base que todavía tiene esas cuentas se arregla con el
  procedimiento manual de `ScriptDatabase/03_Crear_Usuario.md` (respaldo, `UPDATE dbo.Usuarios SET Activo = 0 …`,
  nuevo administrador).
- Se quitó `POST /api/migrations/codigos-fijos/simulate-states` (y `CodigoFijoSimulationService`): cambiaba al azar
  el estado de los códigos fijos de la base real. Ahora responde `404` como cualquier ruta inexistente.

## Salud de la API: `GET /healthz` (T35)

Anónimo, sin límite de tasa y con `Cache-Control: no-store`. Responde siempre `200` mientras el proceso vive:

```json
{ "estado": "ok", "listo": true, "baseDatos": true, "grafo": true, "almacenamiento": true }
```

- `baseDatos`: `ISqlConnectionProbe` abre una conexión a SQL Server en a lo sumo 3 segundos; si falla, tarda más o
  falta la cadena de conexión, `false`. El motivo no sale en la respuesta (solo en el log, como metadatos del proveedor).
- `grafo`: hay un grafo vial vigente cargado (`GrafoVigenteService`); sin él, las rutas responden 503.
- `almacenamiento` (T47): el almacén de fotos responde. Con `Disco`, siempre `true`; con `S3`, un listado de a lo sumo
  una clave bajo el prefijo en a lo sumo 3 segundos (endpoint, clave y bucket); el motivo de un fallo no sale.
- `listo`: las tres anteriores.

No devuelve versión, nombre de servidor, cadena de conexión, mensaje de excepción ni cuentas. Para el healthcheck del
contenedor (la imagen no trae `curl` ni `wget`): `dotnet /app/VisorDatosSig.Api.dll --healthcheck [url]` pide
`http://127.0.0.1:8080/healthz` (o la URL dada), sale con `0` ante un `2xx` en 5 segundos y con `1` y la línea fija
«Health check failed.» si no (`SaludTests`). El bloque de Compose propuesto está en `sqlserver-compose.md`.
