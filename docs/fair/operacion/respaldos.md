# Respaldos y restauración (PT-45, D32)

Requisito del plan (§6, Etapa 11): «Respaldo diario de SQL Server fuera del servidor, con una **prueba de
restauración** registrada». Todo se corre en el host de Coolify con los scripts de `scripts/ops/`.

## Qué se respalda

| Parte | Cómo | Por qué |
|---|---|---|
| Base `VisorDatosSIG` | `BACKUP DATABASE ... WITH CHECKSUM` y `RESTORE VERIFYONLY` dentro del contenedor `sqlserver` | Agua y Alerta Cruceña: cuentas, incidentes, restricciones, órdenes, análisis |
| `sig-evidence-data` | `.tar.gz` | Fotos de evidencia del módulo de agua |
| `alerta-fotos-data` | `.tar.gz` | Fotos de reportes y ejecuciones (se borran a los 90 días, §14.2) |
| `alerta-grafo-data` | `.tar.gz` | Archivos de grafo que `ArchivosGrafo` referencia por nombre y SHA-256 |
| `alerta-fcm-data` | `.tar.gz` | Archivo de la cuenta de servicio de Firebase (secreto) |
| `sig-sql-password`, `sig-jwt-key`, `sig-admin-password` | `.tar.gz` | Credenciales de `secret-init` (`backend/docs/sqlserver-compose.md` pide conservarlas con la base) |

SQL Server Express no admite `COMPRESSION` en `BACKUP`; el `.bak` ocupa casi lo mismo que los datos.
Los respaldos tienen **datos personales y secretos**: `BACKUP_DIR` es solo de root (el script usa `umask 077`) y el
destino fuera del servidor debe estar cifrado y con acceso restringido.

## Respaldo diario

```sh
COMPOSE_PROJECT=<proyecto> BACKUP_DIR=<carpeta-del-host> \
  BACKUP_RSYNC_DEST=<destino-fuera-del-servidor> BACKUP_RETENTION_DAYS=<días> \
  scripts/ops/respaldo.sh
```

- Deja `BACKUP_DIR/<AAAAMMDDTHHMMSSZ>/` con `VisorDatosSIG-<fecha>.bak`, un `.tar.gz` por volumen y `SHA256SUMS`.
- Falla (código distinto de 0) si cualquier paso falla: el `.bak` no pasa `VERIFYONLY`, falta un volumen o no hay
  exactamente un contenedor `sqlserver` en ejecución. Un fallo de cron debe avisar al equipo (ver
  [monitoreo.md](monitoreo.md)).
- Programación con cron del host (hora **a definir**, fuera del horario de uso):

  ```cron
  # m h dom mon dow
  <min> <hora> * * * COMPOSE_PROJECT=<proyecto> BACKUP_DIR=<carpeta> BACKUP_RSYNC_DEST=<destino> BACKUP_RETENTION_DAYS=<días> <ruta-del-repo>/scripts/ops/respaldo.sh >> <archivo-de-log> 2>&1
  ```

### Fuera del servidor

`BACKUP_RSYNC_DEST` es cualquier destino de `rsync` (`usuario@host:/carpeta`). **A definir:** dónde (otro
servidor, almacenamiento de objetos con un montaje, etc.), quién tiene acceso y cómo se cifra. Sin esa variable el
respaldo queda solo en el servidor, lo que **no** cumple D32.

### Retención

`BACKUP_RETENTION_DAYS` borra en `BACKUP_DIR` las carpetas de respaldo (solo las de nombre con fecha UTC) más viejas
que esa cantidad de días, después de un respaldo exitoso. Sin la variable no se borra nada. **A definir:** cuántos
días localmente y cuántos fuera del servidor. Las fotos tienen retención de 90 días en la aplicación (§14.2): un
respaldo más viejo que eso conserva fotos ya borradas; la retención de respaldos debería tenerlo en cuenta.

## Prueba de restauración (registrar cada una)

```sh
scripts/ops/probar-restauracion.sh <BACKUP_DIR>/<fecha>
```

Verifica `SHA256SUMS` y cada `.tar.gz`, levanta un SQL Server 2022 Express **descartable** (sin red, borrado al
terminar), restaura el `.bak`, corre `DBCC CHECKDB` y muestra las filas por tabla y el marcador
`dbo.ContainerDatabaseVersion`. No toca producción: el SQL Server del stack no puede tener otras bases, porque
`init` se niega a arrancar si encuentra una. Necesita unos 3 GB de memoria libres.

Frecuencia: **a definir** (al menos una antes de la feria y después de cada cambio de esquema).

### Registro de pruebas

| Fecha (UTC) | Respaldo | Resultado | Quién |
|---|---|---|---|
| — | — | Ninguna prueba registrada todavía | — |

## Restauración real

Solo ante una pérdida. Antes: respaldar el estado actual (aunque esté dañado) y probar el respaldo elegido.

1. En Coolify, detener el servicio `api` (los demás siguen).
2. Base:

   ```sh
   COMPOSE_PROJECT=<proyecto> CONFIRMAR_RESTAURACION=VisorDatosSIG scripts/ops/restaurar-sqlserver.sh <BACKUP_DIR>/<fecha>
   ```

   Verifica las sumas y el `.bak`, pone la base en un solo usuario y la reemplaza (`RESTORE ... WITH REPLACE`).
3. Volúmenes de fotos o de grafo, si se perdieron (ejemplo con `alerta-fotos-data`; no borra lo que ya haya):

   ```sh
   docker run --rm -i --network none -v <proyecto>_alerta-fotos-data:/datos alpine:3.22 \
     tar -xzpf - -C /datos < <BACKUP_DIR>/<fecha>/alerta-fotos-data.tar.gz
   ```

   Un grafo suelto con su manifiesto también se puede volver a poner con `scripts/ops/publicar-grafo.sh`.
4. Iniciar `api` y revisar [monitoreo.md](monitoreo.md).

### Servidor nuevo (pérdida total)

1. Desplegar el recurso en el servidor nuevo: `secret-init` genera credenciales nuevas e `init` crea una base vacía.
   La clave de `sa` vive en el servidor (`master`), no en la base, así que no hace falta restaurar los volúmenes de
   credenciales; la clave JWT nueva solo obliga a iniciar sesión de nuevo.
2. Detener `api`, restaurar la base con `restaurar-sqlserver.sh` (el `.bak` trae su propio marcador) y los volúmenes
   de fotos, grafo y Firebase como en el paso 3.
3. Iniciar `api`. La cuenta `sig-admin` y sus claves son las de la base restaurada, no las del archivo nuevo de
   `init`.

Esta secuencia no se probó todavía en un servidor real: **a verificar** con la primera prueba de restauración.
