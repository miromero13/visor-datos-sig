# Almacenamiento de fotos: disco o S3 (Garage) — T47

Las fotos de reportes de incidentes y de ejecuciones de cuadrilla pasan por `IAlmacenArchivos`
(`Infrastructure/Almacenamiento/`), con dos proveedores:

| Proveedor | Dónde quedan | Cuándo |
|---|---|---|
| `Disco` (por defecto) | la carpeta `Incidentes__FotosPath` (en Compose, el volumen `alerta-fotos-data` en `/app/uploads/incidentes`), archivos 0640 creados con `CreateNew` | sin configurar, o `Almacenamiento__Proveedor=Disco` |
| `S3` | un bucket S3 compatible (Garage), claves `{Prefijo}incidentes/{clave}` | `Almacenamiento__Proveedor=S3` |

La clave de cada foto no cambia (`incidente_{id}_{guid}.jpg|png|webp`, `ejecucion_{id}_{guid}…`) y sigue en
`FotoClave` de `dbo.Incidentes` y `dbo.EjecucionesCuadrilla`: una base con fotos en disco sirve igual con S3 después
de migrar los archivos.

## Qué cubre y qué queda en disco

Pasa por el almacén (disco o S3):

- Alta de la foto de un reporte (`IncidenteService.ReportarAsync`) y su borrado cuando el reporte no se guarda
  (reintento simultáneo con la misma `Idempotency-Key`, error al insertar).
- Alta de la foto de una ejecución de cuadrilla (`CuadrillaService.EjecutarAsync`) y su borrado cuando la ejecución no
  se guarda o es un reintento.
- Lectura: `GET /api/incidentes/{id}/foto` y `GET /api/cuadrillas/ejecuciones/{id}/foto` (mismas políticas que antes;
  `nosniff`, `private, no-store`; el tipo sale de los bytes, no de lo que diga el almacén).
- Retención de 90 días (`RetencionFotosService`, `FotosDeIncidentes`, `FotosDeEjecuciones`): primero se borra el objeto
  y después se marca `FotoEliminadaEn`; si el bucket falla, la foto queda para la pasada siguiente.

La eliminación de cuenta no borra archivos: desvincula los incidentes, órdenes y ejecuciones (D19) y sus fotos siguen
la retención de 90 días.

Queda en disco, a propósito:

- Evidencias del módulo de agua (`EvidenceStore`, `/api/mobile/ejecutar-corte`, `GET /api/evidencias/{fileName}`,
  `Evidence__StoragePath`): el módulo de agua sigue sin cambios.
- Archivos de grafo (`GrafoVigenteService`, `Ruteo__DirectorioGrafo`): solo lectura, los publica la operación y los
  carga el motor nativo.
- Archivos de reportes exportados (`ReportJobs`, `Reports__JobDirectory`) y temporales de la migración de shapefiles:
  temporales del proceso, no datos de usuario que se conserven.

## Objetos privados

El proveedor S3 no manda ACL: los objetos heredan la política privada del bucket. No hay URL pública ni prefirmada; la
única forma de ver una foto es por los endpoints autorizados de la API. Al bucket no hay que darle acceso web
(`garage bucket website` queda desactivado).

## Configuración

Ver el bloque de `backend/README.md` (y el de `README.md` de la raíz para Compose). Resumen:

- `Almacenamiento__Proveedor`: `Disco` (por defecto; vacío también) o `S3`.
- `Almacenamiento__S3__Endpoint`, `Almacenamiento__S3__Bucket`, `Almacenamiento__S3__AccessKey`,
  `Almacenamiento__S3__SecretKey` (o `…AccessKey_FILE` / `…SecretKey_FILE`, que ganan): obligatorias con `S3`.
- `Almacenamiento__S3__Region` (por defecto `garage`) y `Almacenamiento__S3__Prefijo` (por defecto `alerta/`).

Con `S3` y alguna obligatoria vacía, un endpoint que no es URL http/https o un archivo `_FILE` ilegible, la API no
arranca y escribe una sola línea con los nombres que faltan, nunca valores. El cliente es el SDK oficial de AWS para .NET
(`AWSSDK.S3`) con direcciones de ruta (`ForcePathStyle`), el endpoint propio, la región de firma configurada, sumas de
verificación solo cuando la operación las exige y subidas sin codificación por bloques (compatibilidad con Garage).

`GET /healthz` agrega `almacenamiento` (ver `seguridad.md`): con `S3`, un listado de a lo sumo una clave bajo el prefijo.

## Migración de las fotos que ya están en disco

```sh
dotnet /app/VisorDatosSig.Api.dll --migrar-archivos-a-s3
```

Lee `Incidentes__FotosPath` y `Almacenamiento__S3__*` (no hace falta que `Almacenamiento__Proveedor` sea `S3`). Copia
cada foto con clave válida; si la clave ya está en el bucket con el mismo tamaño la salta; verifica el tamaño de cada
copia; nunca borra archivos del disco. Imprime solo conteos:

```text
Migración de fotos a S3: <n> copiadas, <n> ya estaban, <n> fallidas, <n> ignorados.
```

Sale con `0` si todo quedó en el bucket y con `1` si hubo fallidas, faltó configuración (una línea con los nombres que
faltan) o el bucket no respondió (una línea con el tipo de error, sin mensaje).

## Pasos del operador (Coolify + Garage)

Valores entre `<…>` son marcadores: nunca se escriben en el repositorio.

1. En el contenedor de Garage (Coolify → servicio garage-s3 → Terminal, o `docker exec` en el host), crear un bucket
   y una clave solo para Alerta y darle lectura y escritura sobre ese bucket:

   ```sh
   /garage bucket create <nombre-del-bucket>
   /garage key create <nombre-de-la-clave>          # muestra el Key ID y la Secret key una sola vez
   /garage bucket allow --read --write <nombre-del-bucket> --key <nombre-de-la-clave>
   /garage bucket info <nombre-del-bucket>          # comprobar: sin website, la clave con RW
   ```

2. Red: el contenedor `api` tiene que alcanzar el API S3 de Garage (puerto 3900). Con los dos recursos en la red
   predefinida de Coolify, el endpoint es `http://<contenedor-o-alias-de-garage>:3900`; si no, la URL pública del API
   S3 de Garage por HTTPS.
3. En el recurso de Alerta en Coolify, cargar `Almacenamiento__S3__Endpoint`, `Almacenamiento__S3__Bucket`,
   `Almacenamiento__S3__AccessKey` y `Almacenamiento__S3__SecretKey` (estas dos como secretos), dejando
   `Almacenamiento__Proveedor` vacío o en `Disco`, y desplegar.
4. Copiar lo que ya hay en disco: en el contenedor `api`, `dotnet /app/VisorDatosSig.Api.dll --migrar-archivos-a-s3`.
5. Poner `Almacenamiento__Proveedor=S3` y volver a desplegar. Comprobar `GET /healthz` (`almacenamiento: true`), subir
   un reporte con foto y verla desde el panel.
6. Volver a correr el paso 4 para copiar las fotos subidas entre el paso 4 y el 5 (las que ya estén se saltan).
7. Las copias en el volumen `alerta-fotos-data` no las borra nadie: la retención de 90 días con `S3` borra solo en el
   bucket. Una vez verificado, vaciar a mano ese volumen para no conservar fotos más allá de la retención.

## Pruebas

`AlmacenamientoTests.cs` (sin red): proveedor de disco, proveedor S3 contra un cliente en memoria (prefijo, tipo de
contenido, no encontrado, borrado, listado, salud), configuración (S3 incompleto, `Disco` por defecto, `_FILE`, sin
secretos en mensajes ni en `ToString`), configuración del cliente AWS (ruta, endpoint, región, sin ACL), fotos de
incidentes y de ejecuciones por los endpoints con S3, retención con S3 y la migración (idempotente, verificación de
tamaño, no toca el disco). `SaludTests` cubre `almacenamiento` en `/healthz` y el comando con configuración incompleta.
