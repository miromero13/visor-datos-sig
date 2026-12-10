# Operación de Alerta Cruceña y VisorDatosSIG en producción

Etapa 11 del plan (`docs/fair/PLAN_IMPLEMENTACION_FERIA.md`, §6 «Publicación y operación», D32; PT-45 y PT-46).
Todo corre en el recurso de Docker Compose `visor-datos-sig` de Coolify (`compose.yaml` de la raíz), detrás del
Traefik de Coolify, que termina HTTPS. Docker se usa solo en producción y en CI (S7): ninguna prueba local lo
necesita.

| Documento | Contenido |
|---|---|
| [despliegue.md](despliegue.md) | Runbook paso a paso en Coolify: dominios, variables, primer arranque, grafo, servicios, población, susceptibilidad y primera administradora |
| [respaldos.md](respaldos.md) | Respaldo diario de SQL Server y de los volúmenes, prueba de restauración, restauración real y retención |
| [monitoreo.md](monitoreo.md) | Qué vigilar, qué endpoints consultar, qué mensajes de log alertan y notas de Traefik y Coolify |
| [cobertura-metropolitana.md](cobertura-metropolitana.md) | Reconstruir grafo, servicios, lugares OSM, población y susceptibilidad para el área metropolitana (S33), con verificaciones |
| [datos-sala.md](datos-sala.md) | Cargar población, susceptibilidad y lugares OSM en la Sala |
| [pasos-humanos.md](pasos-humanos.md) | Lista de lo que solo puede hacer una persona (cuentas externas, datos a verificar, publicación) |

## Scripts (`scripts/ops/`)

Se corren en el host de Coolify, con el Docker del servidor. Ninguno imprime claves: la de `sa` se lee del archivo
que ya monta el contenedor `sqlserver`. Las variables que leen están en el bloque «Variables de entorno» del
[README de la raíz](../../../README.md#variables-de-entorno).

| Script | Para qué |
|---|---|
| `respaldo.sh` | Respaldo de la base (`BACKUP ... WITH CHECKSUM` + `RESTORE VERIFYONLY`) y de los volúmenes, con `SHA256SUMS` |
| `probar-restauracion.sh` | Restaura un respaldo en un SQL Server descartable sin red y corre `DBCC CHECKDB` |
| `restaurar-sqlserver.sh` | Restauración real de la base de producción (pide confirmación y el servicio `api` detenido) |
| `publicar-grafo.sh` | Copia un archivo de grafo al volumen `alerta-grafo-data` verificando su SHA-256 |
| `alerta-build-en-red.sh` | Corre `alerta-build` en la red del stack para `--load-db` (grafo y servicios de OSM) |
| `cargar-csv-sql.sh` | Carga población o susceptibilidad desde `analysis/` con los scripts de `analysis/sql/` |
| `comun.sh` | Funciones compartidas (no se ejecuta solo) |

## Volúmenes del stack

| Volumen | Montado en | Contenido |
|---|---|---|
| `sig-sqlserver-data` | `sqlserver:/var/opt/mssql` | Base `VisorDatosSIG` (agua y Alerta Cruceña) |
| `sig-evidence-data` | `api:/app/uploads/evidencias` | Fotos de evidencia del módulo de agua |
| `alerta-fotos-data` | `api:/app/uploads/incidentes` | Fotos de reportes y de ejecuciones de cuadrilla (se borran a los 90 días, §14.2) |
| `alerta-grafo-data` | `api:/app/grafo` (solo lectura) | Archivos de grafo publicados por `alerta-build` |
| `alerta-fcm-data` | `api:/app/fcm` (solo lectura) | Archivo JSON de la cuenta de servicio de Firebase (lo copia una persona) |
| `sig-sql-password`, `sig-jwt-key`, `sig-admin-password` | ver `backend/docs/sqlserver-compose.md` | Credenciales que genera `secret-init` |

Compose prefija cada volumen con el nombre del proyecto (`<proyecto>_alerta-fotos-data`); el nombre exacto en el
servidor se ve con `docker volume ls`.
