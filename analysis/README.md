# analysis — Análisis de Alerta Cruceña (Etapas 9 y 10)

Cadena fuera de línea en Python para Santa Cruz de la Sierra. Produce:

| Salida | Datos | Método | Uso (plan) |
|---|---|---|---|
| `alerta-s2-construido` | Sentinel-2 L2A, temporada seca | Compuesto de mediana con máscara SCL; NDBI con máscaras NDVI y MNDWI | Impermeabilidad: variable de susceptibilidad y capa de análisis (E10, PT-35) |
| `alerta-s1-agua-nueva` | Sentinel-1 RTC (VV), par anterior/posterior | Cambio de retrodispersión en dB con umbral de Otsu (con control de plausibilidad) | Agua tras una tormenta, para contrastar con reportes de Agua y drenaje (E10, PT-35) |
| `hexagonos_poblacion` | WorldPop R2025A 100 m | Agregación a H3 resolución 9 | `dbo.Hexagonos`: población por hexágono para la accesibilidad (E9.1, PT-30) |
| `susceptibilidad_tramo` | Red vial de `alerta-build`, OSM `waterway`, Sentinel-2 (T17), Copernicus GLO-30 | Evaluación multicriterio con pesos AHP | `dbo.SusceptibilidadTramo`: índice por tramo (E9.3, PT-33) |

Las capas raster salen como COG de datos, COG de clases y PMTiles raster en EPSG:3857, más un JSON de metadatos
(escenas, fechas, fuente, licencia, parámetros, estadísticas, software, sumas SHA-256 y atribución). Las salidas
de la Etapa 9 salen como CSV (compatible con `BULK INSERT`), GeoJSON de vista previa y el mismo JSON de metadatos.
Nada se sube ni se carga desde aquí: la publicación sigue D12 (ver «Publicación») y la carga en SQL Server la
hace el equipo (ver «Carga en SQL Server»).

Sin Docker (S7): un entorno virtual de Python alcanza.

## Instalación y pruebas

```bash
cd analysis
python3.15 -m venv .venv            # 3.12 o más nuevo; los requisitos están fijados para 3.15
.venv/bin/python -m pip install -r requirements-dev.txt
.venv/bin/python -m pip install --no-deps -e .
.venv/bin/python -m pytest -q        # las pruebas marcadas `network` consultan los STAC reales
ALERTA_ANALYSIS_OFFLINE=1 .venv/bin/python -m pytest -q -m "not network"   # lo que corre en CI
.venv/bin/ruff check . && .venv/bin/ruff format --check .
```

CI: `.github/workflows/analysis.yml` corre solo lint y pruebas unitarias, sin red ni descargas. La prueba que lee
el archivo de grafo real (`tests/test_red.py::test_real_graph_matches_manifest_if_cached`) se omite si no está la
caché de `alerta-build`.

## Corrida

```bash
.venv/bin/python -m alerta_analysis sources                      # fuentes, licencias, atribución
.venv/bin/python -m alerta_analysis s2 --s2-source planetary-computer
.venv/bin/python -m alerta_analysis s1 --evento-fecha AAAA-MM-DD --evento-fuente "<fuente con fecha>" \
  --pre-date AAAA-MM-DD --post-date AAAA-MM-DD                   # solo con un evento real documentado
.venv/bin/python -m alerta_analysis s1 --tecnica                 # prueba de la cadena, NO publicable
.venv/bin/python -m alerta_analysis all --help
.venv/bin/python -m alerta_analysis poblacion                    # PT-30: WorldPop -> H3 res. 9 (--worldpop-year)
.venv/bin/python -m alerta_analysis susceptibilidad              # PT-33: índice AHP por tramo
.venv/bin/python -m alerta_analysis carga-sql poblacion --ruta-csv /ruta/en/el/servidor/hexagonos_poblacion.csv
.venv/bin/python -m alerta_analysis carga-sql susceptibilidad --ruta-csv /ruta/en/el/servidor/susceptibilidad_tramo.csv
```

`carga-sql` (T25) **no carga nada**: valida que el CSV tenga las columnas del script de carga e imprime la
línea `sqlcmd` con las variables tomadas del JSON de la salida (ver «Carga en SQL Server»). `--out` elige la
carpeta de salidas y `--servidor` el valor de `-S` (por defecto un marcador `tcp:HOST,1433`).

`susceptibilidad` lee el archivo de grafo y el `.osm.pbf` de la caché de `alerta-build` (solo lectura):
`$ALERTA_OSM_CACHE`, o en macOS `$(getconf DARWIN_USER_TEMP_DIR)alerta-osm-cache/` (L16: `TMPDIR` cambia por
sesión), o `--graph` / `--pbf`. Usa `out/alerta-s2-construido-clases.tif` (T17); si no existe, corre antes
`s2 --no-pmtiles` con los límites de la tabla de abajo. Las descargas de WorldPop y Kontur quedan en
`out/fuentes/<fuente>/` (cada una en su carpeta, con su SHA-256 y los encabezados HTTP en `*.fuente.json`); el
DEM se lee por rangos HTTP (solo la ventana del área), de todas las teselas Copernicus GLO-30 de 1° que tocan el
área más el margen del TPI (`susceptibilidad.dem_urls`): el centro cabe en `S18_00_W064_00`; el área metropolitana
necesita `S18_00_W064_00`, `S18_00_W063_00`, `S19_00_W064_00` y `S19_00_W063_00`. `--dem-url` (repetible) reemplaza
esa lista.

Escala con el área metropolitana (S33), medida o calculada el 2026-12-10 con el mismo extracto
(`bolivia-latest.osm.pbf`, instantánea 2026-12-07T21:21:35Z):

| Magnitud | Centro | Área metropolitana |
|---|---:|---:|
| Grafo (`alerta-build`) | 44 402 tramos, 30 056 nodos, 74 871 aristas, 2 781 608 bytes | 137 428 tramos, 93 841 nodos, 252 944 aristas, 10 647 988 bytes (5,2 s, 150 MB de memoria) |
| Hexágonos H3 res. 9 (`poblacion`) | 2257 | 110 853 (CSV ≈ 36 MB) |
| Cuadrícula de 20 m (`s2`, impermeabilidad) | 744 × 776 px | 4144 × 6842 px (28,4 millones) |
| Cuadrícula de 30 m (DEM) | 256 928 px | 12,6 millones de px |

Con el área metropolitana, `s2` con 6 escenas guarda unos 450 MB por escena (4 bandas en `float32`) y la
impermeabilidad de `susceptibilidad` usa del orden de 1,5–2 GB en `box_mean` (`float64`): correr en una máquina con
16 GB o más. El área abarca varias teselas MGRS de Sentinel-2: revisar `pixeles_validos_en_area_pct` de cada escena
en `alerta-s2-construido.json` y, si quedan zonas sin escenas válidas, subir `--max-scenes` (la memoria crece en
proporción). Los tramos sin dato de impermeabilidad no se inventan: se reescalan los pesos del resto (sección
«Normalización»). En `s1`, solo entran las escenas que contienen todo el rectángulo: con el área metropolitana puede
no haber pares; usar `--bbox` con el área del evento.

Salida en `analysis/out/` (ignorada por Git). La corrida está acotada para terminar en minutos:

| Límite | Valor por defecto | Opción |
|---|---|---|
| Área | área metropolitana (S33, el mismo rectángulo por defecto de `alerta-build`): oeste −63,5272, sur −18,2715, este −62,7486, norte −17,0356 (≈ 82 km × 137 km; Santa Cruz de la Sierra, Warnes, Cotoca, La Guardia y Porongo). El centro anterior (oeste −63,24, sur −17,86, este −63,10, norte −17,72) queda en `config.SANTA_CRUZ_CENTRO_BBOX` | `--bbox` |
| Resolución de trabajo | 20 m en UTM 20S (EPSG:32720) | `--resolution` |
| Escenas Sentinel-2 | 6 (tile casi completo primero, luego menor nubosidad; nubosidad < 20 %) | `--max-scenes`, `--max-cloud` |
| Escenas Sentinel-1 | 2 (el par anterior/posterior) | — |
| Tiempo por escena | 300 s de pared; la escena que no responde se descarta y se registra | `--scene-timeout` |
| HTTP | GDAL: conexión 20 s, lectura 90 s, velocidad mínima 1 KB/s durante 60 s, 4 reintentos; STAC 60 s | `stac.GDAL_HTTP_ENV` |
| Lectura | solo la ventana del área. Sentinel-2 está en UTM 20S: se lee la ventana alineada con `out_shape` y GDAL usa las overviews del COG; Sentinel-1 se reproyecta con `WarpedVRT` | — |

Por qué 20 m: es la resolución nativa de B11 (la banda SWIR que define el NDBI) y de la máscara SCL, así
que el NDBI no gana detalle real a 10 m; en Sentinel-1 (RTC de 10 m) el promedio a 20 m en potencia lineal
reduce el moteado, y la lectura remota es 4 veces menor.

## Variables de entorno

Lo que leen `alerta_analysis` (`cli.py`, `stac.py`), sus pruebas y la biblioteca `planetary-computer`. El resto se
configura con opciones de la línea de comandos (tabla de arriba). Las variables `GDAL_HTTP_*` las fija el código en
`stac.GDAL_HTTP_ENV` y las de S3 de CDSE en `config.py`, dentro de cada lectura: no hace falta exportarlas.

```bash
# --- Datos de entrada ---
# Carpeta de la caché de alerta-build con el archivo de grafo y el .osm.pbf que lee `susceptibilidad`. Opcional; por
# defecto $(getconf DARWIN_USER_TEMP_DIR)alerta-osm-cache en macOS, o <carpeta temporal>/alerta-osm-cache. No es secreto.
export ALERTA_OSM_CACHE=<ruta-a-la-cache>

# --- Copernicus Data Space Ecosystem (--s2-source cdse / --s1-source cdse; ruta no probada, T3/PT-40) ---
# Credenciales S3 de CDSE. Obligatorias solo con la fuente cdse; sin valor por defecto. Secretos.
export AWS_ACCESS_KEY_ID='<secreto>'
export AWS_SECRET_ACCESS_KEY='<secreto>'

# --- Microsoft Planetary Computer (las lee la biblioteca planetary-computer al firmar) ---
# Clave de suscripción. Opcional; sin valor por defecto (se usa el token SAS anónimo, como en la corrida registrada).
# Secreto.
export PC_SDK_SUBSCRIPTION_KEY='<secreto>'
# Servicio de tokens SAS. Opcional; por defecto el público de Planetary Computer. No es secreto.
export PC_SDK_SAS_URL=<url-del-servicio-sas>

# --- Pruebas ---
# 1 = omite las pruebas que consultan los STAC reales (lo que corre CI). Opcional; sin valor por defecto. No es secreto.
export ALERTA_ANALYSIS_OFFLINE=1
```

## Método (teledetección)

**Sentinel-2 (construido/impermeable)**

1. Búsqueda STAC en el período de temporada seca (por defecto, el último junio–septiembre completo).
2. Por escena: SCL al vecino más cercano; B03, B04, B08 y B11 promediados a 20 m; reflectancia
   `DN × escala + desplazamiento` (ver «Desplazamiento BOA»). Se descartan las clases SCL 0, 1, 3, 8, 9 y 10
   (sin dato, saturado, sombra de nube, nube media y alta, cirro).
3. Compuesto de mediana por píxel de las observaciones válidas.
4. NDVI = (B08 − B04)/(B08 + B04); NDBI = (B11 − B08)/(B11 + B08) (Zha et al., 2003);
   MNDWI = (B03 − B11)/(B03 + B11) (Xu, 2006).
5. Construido = NDBI > 0 y NDVI < 0,25 y MNDWI < 0. Umbrales iniciales, **sin calibrar con verdad de campo**.

**Sentinel-1 (agua nueva)**

1. Escenas RTC (gamma0, ya con corrección radiométrica del terreno) que cubren toda el área.
2. Par: misma órbita relativa y sentido. **No hay par por defecto** (T36): la capa publicable exige un evento
   real documentado con `--evento-fecha`, `--evento-fuente` (registro del protocolo §9.1, reporte o nota, con su
   fecha) y el par que lo rodea, `--pre-date` y `--post-date` (anterior < posterior, evento entre las dos). La
   búsqueda STAC se amplía para cubrir ese par. Sin evento, `s1` y `all` terminan con código 2 y un mensaje antes
   de descargar nada; si falta una de las cuatro opciones, el mensaje dice cuáles.
3. Media móvil 5×5 en potencia lineal (moteado), luego dB.
4. Umbral de agua: Otsu sobre los píxeles de ambas escenas entre −35 y 10 dB. Si Otsu da un valor no
   plausible para agua (> −15 dB), se usa el umbral fijo −18 dB y el JSON lo informa (`umbral_agua`).
5. Agua nueva = agua en la posterior, no en la anterior, y caída ≥ 3 dB.

**Estado de la capa Sentinel-1.** Con evento documentado, `alerta-s1-agua-nueva.json` lleva
`"publicable": true`, `evento` (`fecha` y `fuente` tal como se indicaron) y el estado «evento documentado por el
equipo (fecha y fuente en `evento`); no validado en campo».

**Corrida técnica (`--tecnica`, solo desarrollo).** Prueba la cadena sin evento: el par sale de `--pre-date` y
`--post-date` si se dan, si no de la lluvia de Open-Meteo (escena posterior con ≥ 10 mm en 24 h y la anterior
más cercana con ≤ 1 mm, `--min-post-rain`/`--max-pre-rain`) y, si no hay, del par más reciente. Escribe **aparte**,
en `<out>/no-publicable/alerta-s1-agua-nueva-tecnica.*`, con `"publicable": false`, `evento: null` y el estado
«corrida técnica de la cadena, NO publicable: no corresponde a un evento documentado». Nunca aparece en las
instrucciones de subida (con `all --tecnica` solo se lista Sentinel-2). No acepta `--evento-fecha` ni
`--evento-fuente`. El rótulo «demostración técnica» y los modos `--event auto|dates|demo` ya no existen.

**Salida web.** Reproyección a EPSG:3857 (bilineal para datos, vecino más cercano para clases y colores),
COG DEFLATE con teselas de 512 y overviews internas, y PMTiles PNG RGBA con `rio pmtiles`.
Zoom 10–12 con teselas de 512 px: a −17,79° z12 ≈ 18,2 m/píxel y z13 ≈ 9,1 m/píxel; el zoom máximo es el
primer nivel con píxel ≤ resolución de origen (20 m → z12), más zoom solo duplica teselas sin detalle
(MapLibre amplía z12). z10 (≈ 73 m/píxel) muestra el área metropolitana en una o dos teselas.
Con `--resolution 10` el zoom máximo pasa solo a z13.

### Desplazamiento BOA

Desde la línea base de procesamiento 04.00 la reflectancia L2A es `(DN − 1000)/10000`. Los ítems de Earth
Search traen `earthsearch:boa_offset_applied: true` y, a la vez, `raster:bands` con desplazamiento −0,1.
Comparado el 2026-12-09 sobre el mismo producto (S2B, tile 20KMF, 2026-06-20): con −0,1, el NIR de Earth
Search quedaba 0,0997 (mediana) por debajo del de Planetary Computer con la regla de ESA, o sea, el
desplazamiento se aplicaba dos veces. Con la propiedad en `true` se usa desplazamiento 0 (diferencia
mediana 0,0003). Planetary Computer no declara `raster:bands` ni nodata: se usa la regla de la línea base y
nodata 0. Confirmar con la documentación de Element 84: **a verificar**.

## Población por hexágono (PT-30, P3)

### P3: Kontur Population frente a WorldPop

Verificado el 2026-12-09 en la API de WorldPop y en HDX:

| | WorldPop (Global2 R2025A v1, constrained) | Kontur Population (Bolivia) |
|---|---|---|
| Licencia | CC BY 4.0 (`hub.worldpop.org/data/licence.txt`) | CC BY 4.0 (HDX) |
| Año de referencia | Un archivo por año 2015–2030; se usa **2026** | Sin año de población declarado; versión 2026-12-01 (también 2023-11-01 y 2022-06-30) |
| Publicación | 2025-09-01 (API); archivo 2026: `Last-Modified` 2025-08-02 | 2026-12-01 (archivo del 2026-12-06) |
| Resolución | 3″ (≈ 89 × 92 m a −17,8°), personas por píxel | Hexágonos H3 resolución 8 (≈ 0,74 km², «400 m») |
| Bolivia | GeoTIFF nacional de 28,9 MB | GeoPackage nacional de 13 MB (gzip), 164 119 celdas, 11,31 M personas |
| Método | Redistribución dasimétrica con random forest, restringida a asentamientos | Fusión de GHSL, Facebook, Microsoft Buildings, Copernicus Land Cover y OSM |
| Atribución | «Población: WorldPop (www.worldpop.org), R2025A, CC BY 4.0» + cita con DOI 10.5258/SOTON/WP00839 | «Kontur Population, CC BY 4.0» |

**Decisión: WorldPop** (la opción por defecto del plan). Las dos licencias permiten el uso con atribución, así que
decide la resolución: un píxel de 100 m se agrega limpio a H3 resolución 9 (≈ 13 píxeles por celda), mientras que
Kontur viene en resolución 8 y pasarla a resolución 9 obligaría a repartir cada celda entre sus 7 hijas con un
supuesto inventado. Además WorldPop declara el año de la estimación. Advertencias: R2025A es «alpha» según
WorldPop (puede cambiar en el año); los años posteriores al censo de base son proyecciones; si R2025A incorpora
el Censo 2024 de Bolivia: **a verificar**.

### Método

1. Descarga del GeoTIFF del año elegido (`--worldpop-year`, por defecto 2026) a la caché, con SHA-256.
2. Lectura de la ventana del área con 0,01° de margen (≈ 1,1 km), para que las celdas del borde queden completas.
3. Cada píxel con población se divide en 3 × 3 subpíxeles con población/9; cada subpíxel va a la celda H3 de
   resolución 9 que contiene su centro (`h3` 4.5.1). La suma se conserva exactamente.
4. Se publican todas las celdas cuyo centro cae en el área, también las de población 0 (la accesibilidad las
   necesita); `IdHex` es el índice H3 de 64 bits como `BIGINT`. La prueba
   `test_plaza_cell_matches_engine_h3o_value` fija que la Plaza (−17,7834, −63,1821) da `0x898b221a42fffff`,
   el mismo valor que h3o en el motor y en la API.
5. Control cruzado con Kontur: en las celdas de resolución 8 cuyas 7 hijas están en el área, se compara la suma de
   WorldPop con Kontur.

### Corrida registrada (2026-12-09)

`poblacion` en 40,5 s (36,0 s de descarga de WorldPop; con caché, 0,4 s). Ventana de 192 × 192 píxeles.

| Resultado | Valor |
|---|---|
| Celdas H3 res. 9 (centro en el área) | 2257, de ellas 2202 con población |
| Población en las celdas | 1 504 979,5 |
| Población WorldPop en el rectángulo (control) | 1 503 785,2 (la diferencia son las celdas del borde) |
| Máximo por celda | 1228,5 |
| WorldPop, archivo 2026 | 28 880 093 bytes, SHA-256 `e6c004f0…2326c5f` |
| Salidas | `hexagonos_poblacion.csv` 726 423 bytes, `.geojson` 661 952 bytes; dos corridas dieron archivos idénticos |

**Control con Kontur (2026-12-01).** En 295 celdas de resolución 8 completas: WorldPop 1 414 097 y Kontur
386 182 (razón 3,66), con correlación por celda r = 0,94. La distribución espacial coincide, pero Kontur asigna
mucha menos gente a la mancha urbana: dentro del rectángulo WorldPop suma 1,50 M y Kontur 0,41 M; en un
rectángulo mayor (−63,5 a −62,8, −18,2 a −17,4), 2,61 M y 1,22 M. En el total del país están cerca (WorldPop
12,67 M, Kontur 11,31 M). Contrastar con los resultados del Censo 2024 del INE por municipio: **a verificar**.
Es otra razón para no usar Kontur aquí.

### Carga en SQL Server

La tabla `dbo.Hexagonos` (con índice espacial) la crea `ScriptDatabase/18_Analisis.sql`, que corre con las
migraciones de la API (`dotnet run --project backend/VisorDatosSig.Api -- --migrate-database`).
`analysis/sql/hexagonos.sql` se niega a seguir si la tabla no existe (`:on error exit` + `THROW`) y hace un
`MERGE` por `IdHex` desde el CSV con `BULK INSERT ... FORMAT = 'CSV'` (SQL Server 2017+). El CSV va en UTF-8, con
encabezado, campos de texto entre comillas y fin de línea CRLF; la geometría va como WKT lon/lat (SRID 4326, plan
§7.5). La API (`GET /api/public/accesibilidad`, `backend/docs/analisis.md`) lee la población con su fuente y fecha.

```bash
# 1. Copiar el CSV a una ruta que el MOTOR de SQL Server pueda leer (BULK INSERT lee del servidor).
# 2. Armar el comando (no ejecuta nada) y ejecutarlo agregando usuario y contraseña:
.venv/bin/python -m alerta_analysis carga-sql poblacion --ruta-csv /var/opt/mssql/carga/hexagonos_poblacion.csv
# sqlcmd -S tcp:HOST,1433 -d VisorDatosSIG -C -v RutaCsv=/var/opt/mssql/carga/hexagonos_poblacion.csv -i analysis/sql/hexagonos.sql
```

Sin acceso al disco del servidor: importar el CSV a una tabla de paso con el asistente «Import Flat File» de
SSMS/Azure Data Studio y ejecutar solo el `MERGE`. Host, usuario y ruta de carga: **a verificar**. En el GeoJSON `IdHex` va como texto hexadecimal porque un entero de 64 bits no cabe
en un número de JavaScript; la API debería hacer lo mismo.

## Susceptibilidad a anegamiento por tramo (PT-33)

**Índice relativo de susceptibilidad, nunca «predicción de inundación»** (plan, E9.3).

### Tramos e `IdTramo`

Los tramos salen del archivo de grafo de `alerta-build` (`red.read_graph`, formato v1 de
`engine/alerta-core/FORMAT.md`): una fila por `IdTramo`, con la geometría completa guardada en el grafo. Para
probar que el `IdTramo` sigue el contrato (`OsmWayId × 10 000 + parte`, sección 3), `red.segment_ways` reproduce
en Python la partición de `alerta-build/src/osm.rs` (recorte al rectángulo, partes continuas, corte en nodos que
aparecen dos o más veces, `oneway=-1` invertido, numeración de la parte a lo largo de todas las partes de la
vía) sobre el mismo `.osm.pbf` con pyosmium, y la compara con el grafo. Resultado de la corrida: **44 402 de
44 402 tramos con el mismo `IdTramo`, los mismos nodos extremos y la misma geometría**; 1543 partes de drenaje
(igual que el manifiesto de `alerta-build`). Como el `IdTramo` solo es estable dentro del mismo extracto, la
carga en SQL va con el `IdInstantanea` cuyo `InstantaneasOsm.Suma` es el SHA-256 del `.pbf` (sidecar,
`red_vial.pbf_sha256`).

### Criterios

| Criterio | Fuente | Medida por tramo | Sentido |
|---|---|---|---|
| Impermeabilidad | `alerta-s2-construido-clases.tif` (T17), reproyectado a UTM 20S a 20 m | Fracción de píxeles construidos en una ventana de 5 × 5 píxeles (100 m) alrededor de puntos cada 10 m sobre el tramo, promediada | Más impermeable, más susceptible |
| Distancia a drenaje | OSM `waterway` = `canal`, `drain` o `ditch` (la regla de `RedDrenaje`), mismo extracto | Distancia mínima en metros (UTM 20S) del tramo a la parte de drenaje más cercana | Más cerca, más susceptible (desborde de canal, D39) |
| Posición topográfica relativa | Copernicus GLO-30 (DSM), reproyectado a UTM 20S a 30 m (bilineal) | TPI = cota − media en 35 × 35 píxeles (≈ 1,05 km), promedio sobre el tramo | Más bajo que el entorno, más susceptible |

Omitidos, con motivo: **anegamientos históricos** (no hay fuente abierta con puntos fechados; el OSM del extracto
solo trae las 2 marcas usadas en la validación; prensa y municipio requieren carga manual con fuente y fecha en
`AnegamientosHistoricos`), **reportes ciudadanos** (todavía no hay reportes reales, E12) y **pendiente** (con un
DSM de 30 m en una ciudad casi plana refleja sobre todo edificios y árboles).

**Normalización.** Mín–máx robusto: cada variable se recorta a sus percentiles 2 y 98 y se escala a 0–1, invertida
cuando menor valor es más susceptible. Así un canal a 2 km o un edificio alto en el DSM no aplastan la escala.
Si a un tramo le falta un criterio, se reescalan los pesos del resto en ese tramo (en esta corrida, ningún tramo).

**Clases.** Quintiles de **longitud** de red: cada clase (Muy baja, Baja, Media, Alta, Muy alta) reúne ≈ 20 % de
los km. Son clases relativas dentro de la ciudad; un punto al azar sobre la red cae en Alta o Muy alta con
probabilidad 40 %, que es la línea base de la validación.

### Matriz AHP (escala de Saaty 1–9)

| | Impermeabilidad | Drenaje | Topografía | Peso |
|---|---:|---:|---:|---:|
| Impermeabilidad | 1 | 2 | 5 | **0,582** |
| Drenaje | 1/2 | 1 | 3 | **0,309** |
| Topografía | 1/5 | 1/3 | 1 | **0,109** |

λmax = 3,0037; CI = 0,0018; RI = 0,58 (n = 3); **CR = 0,0032 < 0,10** (consistente). Pesos por el autovector
principal (`ahp.ahp`); la corrida se niega a seguir si CR ≥ 0,10.

| Juicio | Valor | Justificación |
|---|---:|---|
| Impermeabilidad sobre drenaje | 2 | La superficie impermeable genera la escorrentía que satura calles y sumideros (coeficiente C del método racional) y está medida de forma uniforme en toda el área con Sentinel-2. La distancia a canales mide la exposición a desbordes, pero depende de la cobertura OSM de drenajes, que el plan (E9.3) advierte incompleta. Ventaja solo leve (2) y no moderada (3) porque la medida Sentinel-2 es indirecta y sus umbrales no están calibrados. |
| Impermeabilidad sobre topografía | 5 | El plan (E9.3, §12) dice que GLO-30 tiene 30 m, es grueso para una ciudad tan plana y debe llevar peso bajo; además es un modelo de superficie (incluye edificios y árboles). Importancia fuerte. |
| Drenaje sobre topografía | 3 | La cercanía a un canal es una exposición física directa (tipo «canal desbordado», D39) y su geometría es exacta donde está mapeada; la topografía a 30 m es débil. Importancia moderada, un grado menos que la impermeabilidad porque la cobertura OSM del drenaje es incompleta. |

Los juicios los propone el equipo de desarrollo a partir de las advertencias del plan; la revisión por Ilse
Romero y Luis Janco queda **a verificar**. Cambiar un juicio cambia `VersionModelo` (`ahp-1` hoy).

### Corrida registrada (2026-12-09)

`susceptibilidad` en 21,4 s (lectura OSM 14,7 s, DEM 4,4 s). Grafo `santa-cruz.graph` (SHA-256 `ed168a56…950e6f`,
instantánea OSM 2026-12-07T21:21:35Z); clases S2 de la corrida T17 (SHA-256 `2312bcd6…c5b018`); DEM: tesela
`Copernicus_DSM_COG_10_S18_00_W064_00_DEM` (`Last-Modified` 2022-05-09), ventana de 590 × 589 píxeles.

| Clase | Tramos | km | Impermeabilidad media | Distancia mediana a drenaje | TPI medio |
|---|---:|---:|---:|---:|---:|
| Muy baja | 7913 | 726,4 | 0,17 | 379 m | +0,26 m |
| Baja | 8064 | 726,5 | 0,32 | 210 m | −0,12 m |
| Media | 8226 | 726,3 | 0,45 | 168 m | −0,29 m |
| Alta | 8890 | 726,4 | 0,57 | 119 m | −0,49 m |
| Muy alta | 11 309 | 726,4 | 0,76 | 50 m | −0,78 m |

Cortes del índice: 0,419 / 0,523 / 0,614 / 0,717. Salidas: `susceptibilidad_tramo.csv` 3 840 610 bytes,
`susceptibilidad_tramo.geojson` 9 311 558 bytes (vista previa; `tippecanoe` no está instalado, así que no hay
PMTiles vectorial) y `susceptibilidad_tramo.json` con matriz, pesos, CR, límites de normalización, verificación
del `IdTramo`, fuentes y sumas. Dos corridas dieron CSV y GeoJSON idénticos byte a byte. Carga en SQL Server:
`analysis/sql/susceptibilidad_tramo.sql` (tabla de `ScriptDatabase/18_Analisis.sql`; variables `RutaCsv`,
`SumaPbf`, `FechaModelo` y `Fuente`, mismo procedimiento que Hexágonos). `carga-sql susceptibilidad` toma
`SumaPbf` (`red_vial.pbf_sha256`) y `FechaModelo` (`fecha_modelo`) del JSON y arma `Fuente` con la versión del
modelo y la instantánea OSM; con la corrida registrada:

```bash
.venv/bin/python -m alerta_analysis carga-sql susceptibilidad --ruta-csv /var/opt/mssql/carga/susceptibilidad_tramo.csv
# sqlcmd -S tcp:HOST,1433 -d VisorDatosSIG -C -v RutaCsv=/var/opt/mssql/carga/susceptibilidad_tramo.csv \
#   SumaPbf=502994b26c6cc4e241d0b4034772660a3dcae8e3f8cd87eaab9564f2257a1428 FechaModelo=2026-12-09 \
#   'Fuente=Alerta Cruceña analysis/ ahp-1: © colaboradores de OpenStreetMap (instantánea 2026-12-07T21:21:35Z), Copernicus Sentinel-2 y Copernicus DEM GLO-30' \
#   -i analysis/sql/susceptibilidad_tramo.sql
```

La API la expone en `GET /api/analisis/susceptibilidad?bbox=` (solo para la instantánea del grafo vigente;
`backend/docs/analisis.md`).

### Validación (§9)

Fuentes buscadas: OSM del mismo extracto (`hazard=flooding`, `flood_prone=yes`), `AnegamientosHistoricos` (vacía) y
reportes reales de Agua y drenaje (ninguno todavía). Hay **2 marcas reales en OSM**: el nodo 1759762236
(`hazard=flooding`, −17,75699, −63,12719) cae sobre el tramo 7534139290001, clase **Alta** (índice 0,654); la vía
417404528 (`flood_prone=yes`, un `track` no transitable) queda a 209 m del tramo más cercano y no se asocia.
**Con un solo punto no hay validación estadística.** La validación espera los anegamientos reales que se
registren con el protocolo §9.1 (E12) y los históricos que se carguen con fuente y fecha; entonces se separan
puntos de prueba y se informa el porcentaje en Alta o Muy alta contra la línea base de 40 %, aunque sea modesto.

### Limitaciones

- La cobertura OSM de drenajes es incompleta (E9.3): un tramo lejos de un drenaje mapeado puede estar cerca de uno
  no mapeado. Las 1543 partes son casi todas `drain` (1427).
- La impermeabilidad hereda las limitaciones de T17: NDBI sin calibrar, suelo desnudo y pasto seco marcados como
  construidos, 20 m de resolución.
- GLO-30 es un DSM de 30 m (incluye edificios y vegetación) y data de 2011–2015 (TanDEM-X): peso bajo y solo
  para análisis, nunca como relieve del mapa (§12).
- Las clases son relativas a esta ciudad y a esta red; no comparan con otras ciudades ni con umbrales físicos.
- `IdTramo` solo vale para el extracto con que se calculó: al cambiar el grafo hay que volver a correr y cargar.

## Fuentes, licencias y atribución

| Fuente | Uso | Licencia | Cuenta |
|---|---|---|---|
| Earth Search (Element 84), `sentinel-2-l2a`, COG en AWS Open Data | S2 (alternativa: `--s2-source earth-search`) | Copernicus Sentinel Data Legal Notice (STAC: `proprietary`, acceso libre y abierto) | No |
| Microsoft Planetary Computer, `sentinel-2-l2a` | S2 (por defecto; usada en la corrida registrada) | Copernicus Sentinel Data Terms and Conditions (STAC: `proprietary`) | No |
| Microsoft Planetary Computer, `sentinel-1-rtc` | S1 | CC BY 4.0 (campo `license` de la colección); datos de origen bajo el aviso legal de Copernicus Sentinel | No (token SAS anónimo; la colección dice que puede requerir cuenta) |
| Copernicus Data Space Ecosystem | S2 y S1 detrás de `--s2-source cdse` / `--s1-source cdse` | Copernicus Sentinel Data Legal Notice | Sí: cuenta de Luis Janco (D33, PT-40), todavía no existe. Ruta **no probada**; S1 GRD además necesita calibración y corrección del terreno (no implementado) |
| Open-Meteo Historical Weather API | Lluvia horaria para elegir el par S1 | CC BY 4.0 según open-meteo.com; condiciones **a verificar** (P9) | No |
| WorldPop Global2 R2025A v1, constrained, 100 m (DOI 10.5258/SOTON/WP00839) | Población por hexágono | CC BY 4.0 | No |
| Kontur Population Bolivia 2026-12-01 (HDX) | Solo control cruzado de la población | CC BY 4.0 | No |
| Copernicus DEM GLO-30 Public, COG en AWS Open Data (Sinergise) | Posición topográfica relativa | Licencia de uso libre del Copernicus DEM (ESA) | No |
| OpenStreetMap, extracto Geofabrik `bolivia-latest.osm.pbf` (2026-12-07T21:21:35Z) | Tramos (vía `alerta-build`) y drenaje | ODbL 1.0 | No |

Atribución que va en cada capa (y que la web y la app deben mostrar):

- S2: «Contiene datos modificados de Copernicus Sentinel 2026».
- S1: «Contiene datos modificados de Copernicus Sentinel 2026, procesados por ESA; RTC de Microsoft
  Planetary Computer (procesamiento Catalyst), CC BY 4.0».
- Si se muestra la lluvia: «Datos meteorológicos de Open-Meteo.com».
- Población: «Población: WorldPop (www.worldpop.org), R2025A, CC BY 4.0».
- Susceptibilidad: «© colaboradores de OpenStreetMap; Contiene datos modificados de Copernicus Sentinel 2026;
  © DLR e.V. 2010-2014 and © Airbus Defence and Space GmbH 2014-2018 provided under COPERNICUS by the European
  Union and ESA; all rights reserved» (texto exacto del DEM: **a verificar** con la licencia).

## Corrida registrada de teledetección (2026-12-09)

Máquina de desarrollo macOS, Python 3.15.2, rasterio 1.5.2, GDAL 3.12.2, numpy 2.5.5, pystac-client 0.9.1.

**`alerta-s2-construido`** — `s2 --s2-source planetary-computer`, 34,6 s, 6/6 escenas, período 2026-06-01 a
2026-09-30, todas del tile 20KMF:

| Escena (Planetary Computer) | Fecha | Nubosidad del tile | Píxeles válidos en el área |
|---|---|---|---|
| S2B_MSIL2A_20260822T142709_R053_T20KMF_20260822T180618 | 2026-08-22 | 0,0009 % | 8,6 % (borde de pasada) |
| S2C_MSIL2A_20260903T141711_R010_T20KMF_20260903T192111 | 2026-09-03 | 0,0017 % | 100 % |
| S2B_MSIL2A_20260620T141709_R010_T20KMF_20260620T175543 | 2026-06-20 | 0,0019 % | 100 % |
| S2A_MSIL2A_20260826T142051_R010_T20KMF_20260827T000212 | 2026-08-26 | 0,035 % | 100 % |
| S2A_MSIL2A_20260707T142051_R010_T20KMF_20260707T221809 | 2026-07-07 | 0,34 % | 100 % |
| S2B_MSIL2A_20260928T141709_R010_T20KMF_20260928T194800 | 2026-09-28 | 0,38 % | 96,6 % |

Resultado: 35,8 % de los píxeles válidos marcados como construidos; mediana de 5 observaciones válidas.
Archivos: `-datos.tif` 8,3 MB, `-clases.tif` 109 KB, `.pmtiles` 1,32 MB (z10–12, 14 teselas).

**`alerta-s1-agua-nueva` (corrida técnica, NO publicable)** — `s1` con el antiguo modo por defecto
`--event auto` (retirado en T36), 9,5 s (la primera corrida, en frío y en paralelo con la de Sentinel-2, tardó
215,7 s). Estado: «demostración técnica de la cadena, no evento validado». El par lo eligió la lluvia de
reanálisis, no un evento documentado: **sus archivos `out/alerta-s1-agua-nueva*` y `out/tmp/alerta-s1-agua-nueva-rgba.tif`
no se publican** aunque tengan el nombre de la capa publicable; quedan solo como registro del método.

| Rol | Escena | Fecha (UTC) | Órbita |
|---|---|---|---|
| Anterior | S1D_IW_GRDH_1SDV_20261022T094231_20261022T094308_005126_009B6E_rtc | 2026-10-22 09:42 | descendente, relativa 10 |
| Posterior | S1C_IW_GRDH_1SDV_20261028T094244_20261028T094313_010083_01420F_rtc | 2026-10-28 09:42 | descendente, relativa 10 |

Lluvia de reanálisis (Open-Meteo, celda −17,82 / −63,20): 0,2 mm en las 24 h antes de la anterior; 24,0 mm
en 24 h y 33,0 mm en 72 h antes de la posterior. Otsu dio −3,5 dB (separa ciudad de vegetación, no agua: el
agua es < 1 % del área), así que se usó el umbral fijo −18 dB. Agua nueva 0,2 ha, agua en ambas 27,2 ha.
Archivos: `-datos.tif` 7,2 MB, `-clases.tif` 4,7 KB, `.pmtiles` 31 KB. Dos corridas seguidas dieron COG
idénticos byte a byte.

**Earth Search desde esta red.** La misma corrida con `--s2-source earth-search` leyó a 30–160 KB/s desde
`sentinel-cogs` (us-west-2) contra ~7 MB/s de la misma red hacia otros destinos: en 604,6 s completó 3 de 6
escenas (una falló con `RasterioIOError`, dos se descartaron por tiempo). Esa salida además era anterior a la
corrección del desplazamiento BOA y no vale; sus registros quedan en `out/intento-earth-search/`. Por eso la
corrida registrada usó Planetary Computer (mismos productos L2A de ESA, otro alojamiento), y Planetary
Computer pasó a ser la fuente S2 por defecto; Earth Search queda como alternativa.

## Publicación (D12)

La sube el equipo desde la máquina que tiene la copia completa del mapa base; esta herramienta no sube nada.
**Nunca** usar `--delete`. Nunca se sube nada de `out/no-publicable/`.

```bash
install -m 0644 analysis/out/alerta-s2-construido.pmtiles analysis/out/alerta-s2-construido.json map-server/data/tiles/
map-server/scripts/upload-data.sh --dry-run usuario@servidor:/data/map-server/tiles/
map-server/scripts/upload-data.sh usuario@servidor:/data/map-server/tiles/
```

`alerta-s1-agua-nueva` se agrega a esa lista **solo** después de una corrida con evento documentado (ver
«Sentinel-1») y si su JSON dice `"publicable": true` con `evento.fecha` y `evento.fuente`; la CLI imprime al
final la línea `install` con las capas publicables de esa corrida. La corrida registrada de arriba no cumple
eso. Todavía no hay un evento documentado: **a verificar**.

`usuario@servidor` es **a verificar**. Las capas quedan en `https://maps.devhooh.com/tiles/<capa>.pmtiles`
(fuente raster `pmtiles://` en MapLibre, `tileSize: 512`, `maxzoom: 12`) con la atribución de arriba.

## Relación con la materia de SIG (§12)

Ver el §12 de `docs/fair/PLAN_IMPLEMENTACION_FERIA.md`.


| Tema | Dónde aparece aquí |
|---|---|
| Teledetección | NDVI, NDBI y MNDWI con Sentinel-2; detección de agua con radar Sentinel-1 (Otsu, cambio en dB) |
| Sistemas de referencia y proyecciones | Análisis en UTM 20S (EPSG:32720) para medir en metros; salida en Web Mercator (EPSG:3857) para servir |
| Cartografía web | PMTiles raster, niveles de zoom justificados por resolución, capas raster y atribución |
| Calidad de datos | Escena, fecha, fuente, licencia, parámetros y sumas SHA-256 en cada JSON; estado «no validado» explícito; control cruzado WorldPop–Kontur; `IdTramo` verificado contra el `.pbf` |
| Evaluación multicriterio | Susceptibilidad por tramo con AHP: matriz de comparación por pares justificada, autovector principal, CI y CR |
| Geoprocesos vectoriales | Distancia tramo–drenaje (STRtree), muestreo de rásteres sobre líneas, agregación de población por hexágono |
| Modelos digitales de elevación | Posición topográfica relativa (TPI) con GLO-30, con su advertencia de resolución |
| Índices espaciales | H3 resolución 9 (el mismo índice que h3o en el motor) y STRtree para vecino más cercano |

## Limitaciones y preguntas abiertas

- El NDBI marca también suelo desnudo y pastos secos en temporada seca: calibrar umbrales con puntos de control.
- El radar ve mal el agua entre edificios (doble rebote y sombras); una pasada cada 6–12 días puede perder el pico.
- Ningún resultado está validado con reportes ni en campo.
- Las overviews de los COG las calcula cada proveedor; el método de remuestreo es **a verificar**
  (entre Earth Search y Planetary Computer el NIR difiere ±0,06 en los percentiles 1/99 del mismo producto).
- Ruta Copernicus (CDSE) pendiente de la cuenta (T3/PT-40).
- Etapa 9: las tablas ya están en `ScriptDatabase/18_Analisis.sql` (T25); ruta de carga en el servidor y
  credenciales: a verificar.
- Población: si WorldPop R2025A incorpora el Censo 2024 y por qué Kontur asigna ≈ 3,7 veces menos gente a la
  mancha urbana: contrastar con el INE (a verificar).
- Susceptibilidad: revisión de los juicios AHP por el equipo; validación con anegamientos reales (E12) y carga de
  históricos con fuente y fecha; PMTiles vectorial cuando haya `tippecanoe` en la máquina de publicación.
