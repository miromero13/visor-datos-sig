# Monitoreo (PT-46, D32)

Requisitos del plan (§6, Etapa 11): monitoreo de disponibilidad de `alerta.devhooh.com` y `api-alerta.devhooh.com`
con alertas al equipo, y registro centralizado de errores sin datos personales. La herramienta está **a definir**
(§17.8); este documento dice qué vigilar y con qué umbral, para configurarlo en la que se elija.

## Disponibilidad (desde fuera del servidor)

| Comprobación | Esperado | Qué indica |
|---|---|---|
| `GET https://alerta.devhooh.com/healthz` | 200, cuerpo `ok` | nginx de la web responde (no depende de la API) |
| `GET https://sig.devhooh.com/healthz` | 200, cuerpo `ok` | Mismo contenedor, dominio del módulo de agua |
| `GET https://api-alerta.devhooh.com/healthz` | 200, `"estado":"ok"`; `listo`, `baseDatos` y `grafo` en `true` | API viva; `baseDatos` = SQL Server responde en 3 s; `grafo` = hay grafo vial vigente. Avisar si alguno queda en `false` |
| `GET https://api-alerta.devhooh.com/api/public/tipos-incidente` | 200 con JSON | API arriba y leyendo SQL Server |
| `GET https://api-sig.devhooh.com/api/public/tipos-incidente` | 200 con JSON | Mismo servicio por el dominio del agua |
| `POST https://api-alerta.devhooh.com/hubs/operacion/negotiate?negotiateVersion=1` sin sesión | 401 o 403, nunca 404 ni 502 | El proxy llega al hub (la respuesta exacta depende de la guarda de origen; **a verificar** la primera vez) |
| Certificados TLS de los cuatro dominios | Vencen en más de 14 días | Renovación automática de Coolify |

La API tiene `GET /healthz` (anónimo, sin detalle: `backend/docs/seguridad.md`). Su imagen no trae `curl` ni `wget`;
el healthcheck de contenedor se haría con el propio binario, `dotnet /app/VisorDatosSig.Api.dll --healthcheck`
(bloque propuesto en `backend/docs/sqlserver-compose.md`; todavía no está en `compose.yaml`, **a verificar** con
Docker). Intervalo y canal de aviso: **a definir** (por ejemplo, cada 1–5 minutos con aviso después de 2 fallos
seguidos).

## Contenedores (Coolify)

- `sqlserver` y `frontend` tienen `healthcheck`; `secret-init` e `init` terminan con código 0 y no se reinician.
- Activar las notificaciones de Coolify del recurso (contenedor detenido, despliegue fallido). Canal: **a definir**.
- `init` que termina con «Container database initialization refused or failed.» deja la API sin arrancar a
  propósito: diagnóstico manual, nunca borrar volúmenes (`backend/docs/sqlserver-compose.md`).

## Logs de la API: qué alerta

La API escribe en la salida estándar (Coolify la muestra en «Logs»). Se alerta sobre cualquier línea de nivel
`fail` o `crit` y, en particular, sobre estos prefijos:

| Prefijo / texto | Significado | Acción |
|---|---|---|
| `AlertaGrafo:` (`fail`) | No se pudo leer o verificar el grafo vigente (archivo ausente, tamaño o SHA-256 distinto) | Revisar `alerta-grafo-data` y `ArchivosGrafo`; `scripts/ops/publicar-grafo.sh` |
| `AlertaGrafo: no hay ningún archivo de grafo vigente` | Rutas en 503 | Cargar el grafo ([despliegue.md](despliegue.md), paso 5) |
| `AlertaRuta: el motor falló` / `AlertaRestricciones:` | Error del motor de rutas o de lectura de restricciones | Revisar el log completo |
| `Notificaciones: FCM no está configurado` | Los push se registran sin enviarse | Paso 7 del runbook (PT-40) |
| `Notificaciones: no se pudo obtener el token de acceso de FCM` / `FCM no respondió` | Firebase rechaza la credencial o no responde | Revisar el archivo de `alerta-fcm-data` y el proyecto |
| `Notificaciones: la cola está llena` | Se descartó un aviso | Revisar carga y errores previos |
| `AlertaLluvia: falló el sondeo programado de Open-Meteo` | Sin lectura nueva de lluvia | Revisar salida a internet; la lectura pública se marca desactualizada después de `AlertaLluvia__DesactualizadoHoras` |
| `Retención:` (`fail`) | No se borraron fotos vencidas (§14.2) | Revisar permisos de `alerta-fotos-data` |

Los mensajes de la API no incluyen tokens, correos ni contenido de los avisos. Si se centralizan los logs, la
herramienta no debe agregar datos personales (D32, D37).

## Traefik y Coolify

- **Token del hub en los registros de acceso.** Un cliente que no puede mandar cabeceras en el WebSocket se
  autentica en `/hubs/operacion` con `?access_token=<JWT>`. Si se activan los *access logs* de Traefik, esa URL
  queda escrita con el token. Mantenerlos desactivados (por defecto en Coolify) o descartar el campo de la ruta
  (`--accesslog.fields.names.RequestPath=drop` en el proxy de Coolify) y restringir quién lee esos archivos. La web
  usa la cookie de sesión (`withCredentials`), no el parámetro.
- El Traefik de Coolify reenvía WebSocket sin configuración extra. SignalR manda *keep-alive* cada 15 s, así que
  un tiempo de inactividad del proxy menor a eso cortaría la Sala: no reducirlo.
- La IP del cliente llega a la API por `X-Forwarded-For` de Traefik; que la API lo use para los límites por IP
  depende de su configuración de cabeceras reenviadas (ver `backend/docs/seguridad.md`).

## Capacidad

| Qué | Cómo | Umbral |
|---|---|---|
| Tamaño de la base (límite de 10 GB de Express) | `EXEC sp_spaceused;` en `VisorDatosSIG` con `sqlcmd` dentro del contenedor (función `sql_en` de `scripts/ops/comun.sh`) | **A definir** |
| Disco del host (volúmenes y `BACKUP_DIR`) | `df -h` y `docker system df -v` | **A definir** |
| Resultado del respaldo diario | Código de salida de `scripts/ops/respaldo.sh` en cron | Avisar ante cualquier fallo |

## Métricas operativas (D37)

Reportes por categoría y zona, tiempo hasta validar, hasta resolver o derivar, y rutas pedidas salen de las tablas
propias (`Incidentes`, `RutasSolicitadas`), sin SDK de analítica de terceros. El tablero que las muestre está
pendiente (Etapa 11/12).
