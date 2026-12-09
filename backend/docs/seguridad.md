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
`Connection.RemoteIpAddress`: detrás de Traefik hace falta `UseForwardedHeaders`
(pendiente). Detalle y configuración en `cuentas.md`.
