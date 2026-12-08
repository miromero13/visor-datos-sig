# Servidor de mapas propio (visor-data)

Servicio aislado que entrega a visor-data, sin depender de servicios externos:

- **Mapa base vectorial de Bolivia** (PMTiles, zoom 0–14) con estilos `bright` y `dark`.
- **Rutas en auto** con [OSRM](https://project-osrm.org/) 26.11.
- **Búsqueda de direcciones y lugares** con [Photon](https://github.com/komoot/photon) 1.0.0.
- **Demo** en `/demo/` para probarlo todo desde el navegador.

## Arquitectura

```text
Navegador (visor-data o /demo/)
        │  MapLibre + PMTiles leen el mapa por rangos de bytes
        ▼
      Nginx  ── único punto de entrada
        ├── /tiles/     bolivia.pmtiles, fuentes, íconos   (archivos estáticos, HTTP 206)
        ├── /styles/    bright.json, dark.json             (con la URL del entorno)
        ├── /demo/      página de prueba
        ├── /health     estado de Nginx
        ├── /osrm/      → OSRM    (rutas)     límite 10 req/s por IP
        └── /photon/    → Photon  (búsqueda)  límite 20 req/s por IP
```

Local y producción usan **la misma plantilla de Nginx** (`nginx/map-server.conf.template`)
y **el mismo generador** (`scripts/render-config.sh`). Solo cambian los puertos y las
direcciones de OSRM y Photon.

| Componente | Local (macOS, sin Docker) | Producción (Docker en Coolify) |
|---|---|---|
| Nginx | Homebrew, `:8090` | `nginx:1.30-alpine`, `:80` (HTTPS en Coolify) |
| OSRM | `127.0.0.1:5050` | servicio `osrm:5000` (red interna) |
| Photon | `127.0.0.1:2322` | servicio `photon:2322` (red interna) |

En macOS el puerto 5000 lo usa AirPlay, por eso OSRM local escucha en el 5050.

## Estructura

```text
map-server/
├── docker-compose.yml          producción (Coolify)
├── nginx/                      plantilla, Dockerfile y entrypoint de Nginx
├── osrm/  photon/              imágenes Docker de OSRM y Photon
├── styles/                     estilos con el marcador {{MAP_BASE_URL}}
├── demo/                       demo estática (MapLibre 6.18 + PMTiles 4.5 locales, sin CDN)
├── docs/coolify.md             guía detallada de despliegue
├── scripts/                    todos los comandos (ver abajo)
├── data/                       datos (ignorado por git)
└── .run/                       estado local: config generada, logs, pids (ignorado por git)
```

## Datos

Los datos no se guardan en git: el mapa pesa 252 MB, y el grafo y el índice se generan.

| Dato | Origen | Comando | Tamaño | Tiempo aprox. |
|---|---|---|---|---|
| Mapa base, fuentes e íconos | copia propia del mapa (servidor o carpeta local) | `scripts/fetch-tiles.sh ORIGEN` | 263 MB | según la red |
| Grafo de rutas en auto | Geofabrik `bolivia-latest.osm.pbf` (MD5 verificado) | `scripts/prepare-osrm.sh` | ~1 GB | 2–3 min |
| Índice de búsqueda | GraphHopper `photon-dump-bolivia` | `scripts/prepare-photon.sh` | ~100 MB | 1 min |

`prepare-*.sh` no hacen nada si los datos ya existen; con `--force` los regeneran.
Generan los datos en un directorio aparte y los reemplazan recién al terminar.

## Correr en local (macOS, sin Docker)

Requisitos: Homebrew, Java 21, `zstd`, `curl`, `rsync`, `python3`.

```bash
cd map-server

# 1. Instalar Nginx y OSRM (una vez)
brew install nginx osrm-backend zstd

# 2. Datos (una vez)
./scripts/fetch-tiles.sh usuario@servidor:/ruta/a/maps/   # o una carpeta local
./scripts/prepare-osrm.sh
./scripts/prepare-photon.sh
python3 -I scripts/verify-data.py        # valida mapa, grafo e índice

# 3. Levantar, probar y detener
./scripts/run-local.sh start             # Nginx + OSRM + Photon en http://localhost:8090
./scripts/smoke-test.sh http://localhost:8090
open http://localhost:8090/demo/
./scripts/run-local.sh status
./scripts/run-local.sh stop
```

`fetch-tiles.sh` acepta cualquier origen de rsync (servidor por SSH o carpeta local);
también se puede pasar con la variable `MAP_TILES_SOURCE`. No tiene valor por defecto.

Variables útiles de `run-local.sh`: `MAP_PORT` (8090), `OSRM_PORT` (5050),
`PHOTON_PORT` (2322), `CORS_ORIGINS` (`*` o una lista separada por comas) y
`JAVA_OPTS` (`-Xmx1g`). Los logs quedan en `.run/logs/`.

## Desplegar en producción (Coolify)

Resumen. La guía completa, con solución de problemas, está en [`docs/coolify.md`](docs/coolify.md).

```bash
# 1. Subir el mapa base a la carpeta persistente del servidor (una vez o al actualizarlo)
./scripts/upload-data.sh usuario@servidor:/data/map-server/tiles/
```

2. En Coolify, crear un recurso **Docker Compose**:
   - Repositorio: visor-data, rama `feat/map-server` o la que corresponda.
   - Base directory: `/map-server`.
   - Archivo: `docker-compose.yml`.
3. Asignar el dominio `https://maps.devhooh.com` al servicio **`nginx`**, puerto 80.
4. Variables de entorno:

   | Variable | Valor |
   |---|---|
   | `MAP_BASE_URL` | `https://maps.devhooh.com` (obligatoria) |
   | `CORS_ORIGINS` | dominios de visor-data separados por comas (por defecto `*`) |
   | `MAP_TILES_DIR` | carpeta del mapa en el servidor (por defecto `/data/map-server/tiles`) |
   | `MAP_FORCE_REBUILD` | `true` solo para regenerar OSRM y Photon; después volver a `false` |

5. **Desplegar.** En el primer despliegue, `osrm-prepare` y `photon-prepare` generan los datos
   en volúmenes persistentes, durante unos minutos; mientras tanto `/osrm/` y `/photon/`
   responden 502. El mapa base funciona desde el primer momento.
6. Verificar:

   ```bash
   ./scripts/smoke-test.sh https://maps.devhooh.com https://<dominio-de-visor-data>
   ```

Coolify despliega desde el repositorio remoto: hace falta **push** de la rama.

## Usarlo desde visor-data

visor-data ya usa `maplibre-gl`. Solo hay que agregar el paquete `pmtiles`:

```ts
import maplibregl from 'maplibre-gl';
import { Protocol } from 'pmtiles';

maplibregl.addProtocol('pmtiles', new Protocol().tile);

const map = new maplibregl.Map({
  container: 'map',
  style: 'https://maps.devhooh.com/styles/bright.json', // o dark.json
  center: [-63.1821, -17.7834],
  zoom: 12,
});

// Rutas:    GET https://maps.devhooh.com/osrm/route/v1/driving/{lon},{lat};{lon},{lat}?overview=full&geometries=geojson
// Búsqueda: GET https://maps.devhooh.com/photon/api?q=texto&limit=5&lang=es
// Inversa:  GET https://maps.devhooh.com/photon/reverse?lon=..&lat=..
```

Hay que mostrar la atribución **© OpenMapTiles © OpenStreetMap contributors**: es obligatoria
por licencia (ODbL).

## Comandos

| Script | Para qué |
|---|---|
| `scripts/fetch-tiles.sh ORIGEN` | Trae el mapa, las 3 fuentes Noto Sans y los íconos |
| `scripts/prepare-osrm.sh [--force]` | Descarga OSM de Bolivia y genera el grafo de rutas en auto |
| `scripts/prepare-photon.sh [--force]` | Descarga e importa el índice de búsqueda |
| `python3 -I scripts/verify-data.py [tiles\|osrm\|photon\|all]` | Valida los datos |
| `scripts/render-config.sh DIR` | Genera la configuración de Nginx y los estilos de un entorno |
| `scripts/run-local.sh start\|stop\|status\|restart` | Levanta todo en local |
| `scripts/smoke-test.sh URL [ORIGIN]` | 24 comprobaciones HTTP contra local o producción |
| `scripts/upload-data.sh DESTINO [--dry-run] [--delete]` | Sube el mapa base al servidor |

## Limitaciones conocidas

- **El detalle llega hasta el zoom 14.** Por encima, el mapa se amplía sin agregar detalle nuevo.
- **Faltan 15 íconos de puntos de interés** en el sprite heredado, por ejemplo `parking_11` y `atm_11`.
  El estilo `bright` los usa, pero el sprite original de 103 íconos no los trae. Esos lugares
  se ven sin ícono y MapLibre muestra avisos en la consola. Para corregirlo hay que regenerar
  el sprite con el set completo de íconos de OpenMapTiles.
- **El mapa base es una copia de noviembre.** Para actualizarlo hay que generar un PMTiles nuevo,
  por ejemplo con Planetiler o tilemaker; este proyecto no lo genera. OSRM y Photon sí se
  actualizan con `--force`.
- **La parte de Docker y Coolify no se probó en local**, porque no hay Docker en la máquina de
  desarrollo. Ver la última sección de `docs/coolify.md`.
