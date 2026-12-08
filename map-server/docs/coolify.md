# Despliegue en producción con Coolify (maps.devhooh.com)

Esta guía despliega el servidor de mapas (`map-server/`) como un recurso
**Docker Compose** en Coolify v4. Coolify gestiona el dominio
`maps.devhooh.com` y el certificado HTTPS con su proxy; el contenedor `nginx`
es el único servicio al que se enruta tráfico. No se publican puertos en el
host.

| Servicio         | Imagen / origen                                   | Función                                                  |
|------------------|---------------------------------------------------|----------------------------------------------------------|
| `osrm-prepare`   | `osrm/Dockerfile` (OSRM 26.11.0)                  | Una sola vez: descarga Bolivia (Geofabrik) y construye el grafo OSRM (perfil coche) en el volumen `osrm-data`. |
| `osrm`           | misma imagen                                      | API de rutas (`osrm-routed --algorithm mld`) en `osrm:5000`. |
| `photon-prepare` | `photon/Dockerfile` (Photon 1.0.0, Java 21)       | Una sola vez: descarga el dump de Bolivia e importa el índice en el volumen `photon-data`. |
| `photon`         | misma imagen                                      | API de búsqueda en `photon:2322`.                         |
| `nginx`          | `nginx/Dockerfile` (nginx 1.30 alpine)            | Sirve teselas, estilos, demo y hace de proxy a `/osrm/` y `/photon/` con límites de peticiones. |

> **Importante:** Coolify despliega desde el repositorio Git, así que la rama
> `feat/map-server` (con estos archivos) tiene que estar **subida (push)** al
> remoto antes del primer despliegue. Hacer commit y push es **decisión tuya**;
> ninguna herramienta lo hace automáticamente.

## 1. Requisitos previos

- Servidor gestionado por Coolify v4 con 16 GB de RAM (suficiente; ver
  [Recursos](#10-recursos)) y unos **10 GB libres** en disco (teselas, grafo
  OSRM, índice Photon, imágenes Docker).
- El DNS de `maps.devhooh.com` apunta (registro A/AAAA) a la IP del servidor.
- Acceso SSH al servidor desde tu Mac (para subir las teselas).
- En tu Mac, las teselas descargadas y validadas:

  ```sh
  cd map-server
  scripts/fetch-tiles.sh
  python3 -I scripts/verify-data.py tiles
  ```

- El repositorio conectado a Coolify (GitHub App, deploy key o repositorio
  público).

## 2. Subir las teselas al servidor (una sola vez)

Las teselas (`bolivia.pmtiles`, `fonts/`, `sprite/`, `sprite-dark/`) no están
en Git. Se suben una vez a un directorio del servidor que el contenedor `nginx`
monta en solo lectura (`MAP_TILES_DIR`, por defecto `/data/map-server/tiles`).

1. Crea el directorio en el servidor (cambia `usuario` y `servidor`):

   ```sh
   ssh usuario@servidor 'sudo mkdir -p /data/map-server/tiles && sudo chown "$USER" /data/map-server/tiles'
   ```

2. Desde tu Mac, valida y sube:

   ```sh
   cd map-server
   scripts/upload-data.sh usuario@servidor:/data/map-server/tiles/
   ```

   - `--dry-run` muestra qué se copiaría sin copiar nada.
   - `--delete` borra en el servidor archivos que ya no existen en local (no se
     usa por defecto).
   - La subida es reanudable (`--partial`): si se corta, vuelve a ejecutar el
     mismo comando.

3. Los archivos deben ser legibles por todos (el proceso de nginx no es root).
   Si hace falta: `ssh usuario@servidor 'chmod -R a+rX /data/map-server/tiles'`.

El grafo OSRM y el índice Photon **no** se suben: los construyen en el servidor
los servicios `osrm-prepare` y `photon-prepare`.

## 3. Crear el recurso en Coolify

1. En Coolify: **Projects → (tu proyecto) → + New → Resource**.
2. Elige el origen del repositorio (**Private Repository (GitHub App / Deploy
   Key)** o **Public Repository**) y selecciona este repositorio.
3. Configura:
   - **Branch:** `feat/map-server` (o la rama donde hayas integrado el cambio).
   - **Build Pack:** `Docker Compose`.
   - **Base Directory:** `/map-server`
   - **Docker Compose Location:** `/docker-compose.yml`
4. Guarda. Coolify lee el `docker-compose.yml` y muestra los cinco servicios.

## 4. Dominio

En la configuración del servicio **`nginx`** (sección *Domains*), asigna:

```
https://maps.devhooh.com
```

El contenedor escucha en el puerto 80, que es el que Coolify usa por defecto.
Si tu versión de Coolify pide el puerto explícitamente, usa
`https://maps.devhooh.com:80` (el `:80` indica el puerto interno del
contenedor; el público sigue siendo 443 con HTTPS).

No asignes dominio a `osrm`, `photon` ni a los servicios `*-prepare`: solo son
accesibles a través de nginx (`/osrm/`, `/photon/`).

## 5. Variables de entorno

En la pestaña **Environment Variables** del recurso:

| Variable                   | Obligatoria | Valor recomendado                 | Descripción |
|----------------------------|-------------|-----------------------------------|-------------|
| `MAP_BASE_URL`             | **Sí**      | `https://maps.devhooh.com`        | URL pública; se escribe en los estilos (`/styles/*.json`). Sin ella el despliegue falla con un mensaje claro. |
| `CORS_ORIGINS`             | No          | `*` o `https://app1.ejemplo.com,https://app2.ejemplo.com` | Orígenes permitidos (lista separada por comas o `*`). |
| `MAP_TILES_DIR`            | No          | `/data/map-server/tiles`          | Directorio del servidor con las teselas subidas. |
| `MAP_FORCE_REBUILD`        | No          | `false`                           | `true` reconstruye OSRM y Photon en el siguiente despliegue (ver [Actualizar datos OSM](#8-actualizar-los-datos-osm)). |
| `OSRM_THREADS`             | No          | vacío (todas las CPU)             | Hilos para construir el grafo OSRM. |
| `PHOTON_LANGUAGES`         | No          | `es,en`                           | Idiomas indexados por Photon. |
| `PHOTON_JAVA_OPTS`         | No          | `-Xmx2g`                          | Memoria JVM del servidor Photon. |
| `PHOTON_PREPARE_JAVA_OPTS` | No          | `-Xmx3g`                          | Memoria JVM durante la importación. |

## 6. Primer despliegue

Pulsa **Deploy**. Qué ocurre y cuánto tarda (aproximado):

1. Construcción de las tres imágenes (la de Photon descarga `photon-1.0.0.jar`,
   ~80 MB, y verifica su SHA-256): 2–5 min.
2. `nginx` arranca enseguida: `/health`, `/demo/`, `/styles/*.json` y
   `/tiles/...` ya funcionan.
3. `osrm-prepare`: descarga el extracto de Bolivia (MD5 verificado) y ejecuta
   `osrm-extract`, `osrm-partition`, `osrm-customize`: **varios minutos**
   (típicamente 5–15). Después arranca `osrm`.
4. `photon-prepare`: descarga el dump e importa el índice: **~1–2 min** (más
   si la descarga es lenta). Después arranca `photon`.

Mientras se preparan, `/osrm/...` y `/photon/...` responden **502**; es
normal. Los servicios `osrm-prepare` y `photon-prepare` quedan en estado
*Exited (0)* al terminar: es lo esperado. En despliegues posteriores detectan
los datos ya construidos (`.prepare-complete` / `.import-complete`) y terminan
en segundos.

> Opcional (solo Coolify): si el estado *Exited* de los servicios `*-prepare`
> hace que Coolify marque el recurso como degradado, Coolify admite la clave
> `exclude_from_hc: true` en esos servicios. No se incluye en el archivo porque
> no forma parte de la especificación de Docker Compose.

## 7. Verificación

Desde tu Mac:

```sh
cd map-server
scripts/smoke-test.sh https://maps.devhooh.com
```

Comprueba `/health`, los estilos, las teselas con `Range` (206), una ruta, una
búsqueda, CORS y que no hay referencias a dominios antiguos. Comprobaciones
manuales rápidas:

```sh
curl -fsS https://maps.devhooh.com/health
curl -fsS "https://maps.devhooh.com/osrm/route/v1/driving/-63.1821,-17.7834;-63.1560,-17.7600?overview=false"
curl -fsS "https://maps.devhooh.com/photon/api?q=cristo%20redentor&limit=3"
```

Y abre la demo en el navegador: <https://maps.devhooh.com/demo/>.

## 8. Actualizar los datos OSM

El grafo OSRM y el índice Photon se construyen una sola vez. Para cargar datos
OSM más recientes:

1. En **Environment Variables**, pon `MAP_FORCE_REBUILD=true`.
2. **Redeploy**. `osrm-prepare` y `photon-prepare` reconstruyen en
   `/data/osrm.new` y `/data/photon.new` dentro de sus volúmenes y solo al
   terminar sustituyen los datos actuales; mientras tanto, los servicios en
   marcha siguen respondiendo con los datos anteriores.
3. Cuando ambos `*-prepare` terminen (*Exited (0)* en los logs), **reinicia**
   los servicios `osrm` y `photon` (o pulsa **Restart** en el recurso) para que
   carguen los datos nuevos.
4. Vuelve a poner `MAP_FORCE_REBUILD=false`. Si se queda en `true`, cada
   despliegue reconstruirá todo de nuevo.

Para actualizar solo las teselas: vuelve a ejecutar `scripts/fetch-tiles.sh` y
`scripts/upload-data.sh ...` en tu Mac. Nginx sirve los archivos nuevos sin
reiniciar (los navegadores pueden mantener la caché hasta 1 día).

## 9. Logs, reinicio y rollback

- **Logs:** en Coolify, pestaña **Logs** del recurso y elige el servicio
  (`nginx`, `osrm`, `photon`, `osrm-prepare`, `photon-prepare`). Desde el
  servidor también: `docker ps --format '{{.Names}}'` y
  `docker logs -f <contenedor>`.
- **Reiniciar:** botón **Restart** del recurso (o del servicio).
- **Rollback de código:** en **Deployments** elige un despliegue anterior y
  pulsa **Redeploy**, o cambia la rama/commit y despliega de nuevo. Los
  volúmenes (`osrm-data`, `photon-data`) y las teselas del servidor no se
  tocan.
- **Rollback de datos:** no hay copia automática de los datos anteriores (se
  sustituyen al terminar la reconstrucción). Si una reconstrucción falla, los
  datos en uso se conservan: el script solo hace el cambio cuando todo terminó
  bien.
- **Borrar todo:** eliminar el recurso en Coolify con la opción de borrar
  volúmenes elimina el grafo y el índice (se reconstruyen en el siguiente
  despliegue). Las teselas en `/data/map-server/tiles` no las borra Coolify.

## 10. Recursos

Con 16 GB de RAM hay margen de sobra para Bolivia:

| Servicio         | Memoria aproximada |
|------------------|--------------------|
| `osrm-prepare`   | 2–4 GB solo mientras construye |
| `osrm`           | ~1 GB |
| `photon-prepare` | hasta 3 GB (`PHOTON_PREPARE_JAVA_OPTS`) solo mientras importa |
| `photon`         | ~2–3 GB (`-Xmx2g` + memoria fuera del heap) |
| `nginx`          | < 50 MB |

Disco: teselas (varios cientos de MB a ~1 GB), grafo OSRM (~1–2 GB, el doble
durante una reconstrucción), índice Photon (< 1 GB) y las imágenes.

## 11. Solución de problemas

- **502 Bad Gateway en `/osrm/` o `/photon/`:** el servicio aún se está
  preparando o arrancando. Revisa los logs de `osrm-prepare`/`photon-prepare`
  y luego de `osrm`/`photon`. Si un `*-prepare` termina con error (descarga
  fallida, MD5 incorrecto), `osrm`/`photon` no arrancan: corrige la causa y
  haz **Redeploy**.
- **Error al desplegar: `MAP_BASE_URL` requerida:** falta la variable
  `MAP_BASE_URL`; añádela (`https://maps.devhooh.com`) y despliega de nuevo.
- **404 en `/tiles/bolivia.pmtiles` o mapa en blanco:** las teselas no están en
  `MAP_TILES_DIR` o no son legibles. El log de `nginx` muestra un `WARNING`
  al arrancar si falta `bolivia.pmtiles`. Revisa la ruta y los permisos
  (paso 2).
- **429 Too Many Requests:** límite de peticiones por IP de nginx
  (`/osrm/` 10 r/s con ráfaga de 20; `/photon/` 20 r/s con ráfaga de 40). Es
  intencionado; reduce la frecuencia de peticiones del cliente (por ejemplo,
  espera a que el usuario deje de escribir antes de buscar). Si *todas* las
  peticiones comparten IP, revisa que el proxy de Coolify envíe
  `X-Forwarded-For`.
- **Errores CORS en el navegador:** el origen de tu aplicación no está en
  `CORS_ORIGINS`. Añádelo (con esquema y sin barra final, p. ej.
  `https://app.ejemplo.com`) o usa `*`, y haz **Redeploy** (nginx renderiza la
  configuración al arrancar).
- **Los estilos apuntan a otro dominio:** `MAP_BASE_URL` es incorrecta; los
  estilos se generan con ella en cada arranque de `nginx`.
- **Permisos en `photon-data`:** Photon se ejecuta con un usuario sin
  privilegios (uid 10001). Si el volumen se creó antes con otro propietario y
  `photon-prepare` falla con *Permission denied*, elimina ese volumen desde
  Coolify (se reconstruye solo) o corrige el propietario.

## Qué no se ha podido probar en local

En el Mac de desarrollo no hay Docker, así que las imágenes, el
`docker-compose.yml` y el despliegue en Coolify se validaron solo de forma
estática (sintaxis YAML/sh, etiquetas de imagen y URL del jar verificadas,
opciones de `photon serve` comprobadas con el jar). El primer despliegue real
es la primera ejecución completa: revisa los logs de cada servicio.
