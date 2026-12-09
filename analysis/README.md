# analysis — Teledetección de Alerta Cruceña (Etapa 10, PT-35)

Cadena fuera de línea en Python que produce dos capas raster para Santa Cruz de la Sierra:

| Capa | Datos | Método | Uso (plan, Etapa 10) |
|---|---|---|---|
| `alerta-s2-construido` | Sentinel-2 L2A, temporada seca | Compuesto de mediana con máscara SCL; NDBI con máscaras NDVI y MNDWI | Impermeabilidad: variable de susceptibilidad y capa de análisis |
| `alerta-s1-agua-nueva` | Sentinel-1 RTC (VV), par anterior/posterior | Cambio de retrodispersión en dB con umbral de Otsu (con control de plausibilidad) | Agua tras una tormenta, para contrastar con reportes de Agua y drenaje |

Cada capa sale como COG de datos, COG de clases y PMTiles raster en EPSG:3857, más un JSON de metadatos
(escenas, fechas, fuente, licencia, parámetros, estadísticas, software, sumas SHA-256 y atribución).
Nada se sube desde aquí: la publicación sigue D12 (ver «Publicación»).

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

CI: `.github/workflows/analysis.yml` corre solo lint y pruebas unitarias, sin red ni descargas.

## Corrida

```bash
.venv/bin/python -m alerta_analysis sources                      # fuentes, licencias, atribución
.venv/bin/python -m alerta_analysis s2 --s2-source planetary-computer
.venv/bin/python -m alerta_analysis s1                           # --event auto|dates|demo
.venv/bin/python -m alerta_analysis all --help
```

Salida en `analysis/out/` (ignorada por Git). La corrida está acotada para terminar en minutos:

| Límite | Valor por defecto | Opción |
|---|---|---|
| Área | rectángulo del contrato de red vial: oeste −63,24, sur −17,86, este −63,10, norte −17,72 | `--bbox` |
| Resolución de trabajo | 20 m en UTM 20S (EPSG:32720) | `--resolution` |
| Escenas Sentinel-2 | 6 (tile casi completo primero, luego menor nubosidad; nubosidad < 20 %) | `--max-scenes`, `--max-cloud` |
| Escenas Sentinel-1 | 2 (el par anterior/posterior) | — |
| Tiempo por escena | 300 s de pared; la escena que no responde se descarta y se registra | `--scene-timeout` |
| HTTP | GDAL: conexión 20 s, lectura 90 s, velocidad mínima 1 KB/s durante 60 s, 4 reintentos; STAC 60 s | `stac.GDAL_HTTP_ENV` |
| Lectura | solo la ventana del área. Sentinel-2 está en UTM 20S: se lee la ventana alineada con `out_shape` y GDAL usa las overviews del COG; Sentinel-1 se reproyecta con `WarpedVRT` | — |

Por qué 20 m: es la resolución nativa de B11 (la banda SWIR que define el NDBI) y de la máscara SCL, así
que el NDBI no gana detalle real a 10 m; en Sentinel-1 (RTC de 10 m) el promedio a 20 m en potencia lineal
reduce el moteado, y la lectura remota es 4 veces menor.

## Método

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
2. Par: misma órbita relativa y sentido. `--event auto` busca en la lluvia horaria de Open-Meteo la escena
   posterior con más lluvia en 24 h (≥ 10 mm) y la anterior más cercana con ≤ 1 mm; `--event dates` usa las
   fechas que da el equipo según el protocolo §9.1; `--event demo`, el par más reciente.
3. Media móvil 5×5 en potencia lineal (moteado), luego dB.
4. Umbral de agua: Otsu sobre los píxeles de ambas escenas entre −35 y 10 dB. Si Otsu da un valor no
   plausible para agua (> −15 dB), se usa el umbral fijo −18 dB y el JSON lo informa (`umbral_agua`).
5. Agua nueva = agua en la posterior, no en la anterior, y caída ≥ 3 dB.

**Estado de la capa Sentinel-1.** Solo `--event dates` (par justificado por el equipo con el registro del
§9.1) se publica como evento. En `auto` y `demo` el estado es siempre
«demostración técnica de la cadena, no evento validado»; si la lluvia de reanálisis señaló un par, queda
descrito en `seleccion_evento.par_candidato_por_lluvia` con los milímetros medidos, sin presentarlo como evento.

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

## Fuentes, licencias y atribución

| Fuente | Uso | Licencia | Cuenta |
|---|---|---|---|
| Earth Search (Element 84), `sentinel-2-l2a`, COG en AWS Open Data | S2 (alternativa: `--s2-source earth-search`) | Copernicus Sentinel Data Legal Notice (STAC: `proprietary`, acceso libre y abierto) | No |
| Microsoft Planetary Computer, `sentinel-2-l2a` | S2 (por defecto; usada en la corrida registrada) | Copernicus Sentinel Data Terms and Conditions (STAC: `proprietary`) | No |
| Microsoft Planetary Computer, `sentinel-1-rtc` | S1 | CC BY 4.0 (campo `license` de la colección); datos de origen bajo el aviso legal de Copernicus Sentinel | No (token SAS anónimo; la colección dice que puede requerir cuenta) |
| Copernicus Data Space Ecosystem | S2 y S1 detrás de `--s2-source cdse` / `--s1-source cdse` | Copernicus Sentinel Data Legal Notice | Sí: cuenta de Luis Janco (D33, PT-40), todavía no existe. Ruta **no probada**; S1 GRD además necesita calibración y corrección del terreno (no implementado) |
| Open-Meteo Historical Weather API | Lluvia horaria para elegir el par S1 | CC BY 4.0 según open-meteo.com; condiciones **a verificar** (P9) | No |

Atribución que va en cada capa (y que la web y la app deben mostrar):

- S2: «Contiene datos modificados de Copernicus Sentinel 2026».
- S1: «Contiene datos modificados de Copernicus Sentinel 2026, procesados por ESA; RTC de Microsoft
  Planetary Computer (procesamiento Catalyst), CC BY 4.0».
- Si se muestra la lluvia: «Datos meteorológicos de Open-Meteo.com».

## Corrida registrada (2026-12-09)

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

**`alerta-s1-agua-nueva`** — `s1` (`--event auto`), 9,5 s (la primera corrida, en frío y en paralelo con
la de Sentinel-2, tardó 215,7 s). Estado: **demostración técnica de la cadena, no evento validado**.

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
**Nunca** usar `--delete`.

```bash
install -m 0644 analysis/out/alerta-s2-construido.pmtiles analysis/out/alerta-s2-construido.json \
  analysis/out/alerta-s1-agua-nueva.pmtiles analysis/out/alerta-s1-agua-nueva.json map-server/data/tiles/
map-server/scripts/upload-data.sh --dry-run usuario@servidor:/data/map-server/tiles/
map-server/scripts/upload-data.sh usuario@servidor:/data/map-server/tiles/
```

`usuario@servidor` es **a verificar**. Las capas quedan en `https://maps.devhooh.com/tiles/<capa>.pmtiles`
(fuente raster `pmtiles://` en MapLibre, `tileSize: 512`, `maxzoom: 12`) con la atribución de arriba.

## Relación con la materia de SIG (§12)

| Tema | Dónde aparece aquí |
|---|---|
| Teledetección | NDVI, NDBI y MNDWI con Sentinel-2; detección de agua con radar Sentinel-1 (Otsu, cambio en dB) |
| Sistemas de referencia y proyecciones | Análisis en UTM 20S (EPSG:32720) para medir en metros; salida en Web Mercator (EPSG:3857) para servir |
| Cartografía web | PMTiles raster, niveles de zoom justificados por resolución, capas raster y atribución |
| Calidad de datos | Escena, fecha, fuente, licencia, parámetros y sumas SHA-256 en cada JSON; estado «no validado» explícito |

## Limitaciones y preguntas abiertas

- El NDBI marca también suelo desnudo y pastos secos en temporada seca: calibrar umbrales con puntos de control.
- El radar ve mal el agua entre edificios (doble rebote y sombras); una pasada cada 6–12 días puede perder el pico.
- Ningún resultado está validado con reportes ni en campo.
- Las overviews de los COG las calcula cada proveedor; el método de remuestreo es **a verificar**
  (entre Earth Search y Planetary Computer el NIR difiere ±0,06 en los percentiles 1/99 del mismo producto).
- Ruta Copernicus (CDSE) pendiente de la cuenta (T3/PT-40).
