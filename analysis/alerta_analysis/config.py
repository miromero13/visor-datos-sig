"""Parámetros fijos del área y de las fuentes de datos."""

from __future__ import annotations

from dataclasses import dataclass, field

# Área metropolitana de Santa Cruz (oeste, sur, este, norte), EPSG:4326 — S33, el mismo rectángulo por
# defecto de alerta-build: unión de los límites administrativos OSM (Nominatim, 2026-12-10) de Santa Cruz de
# la Sierra, Warnes, Cotoca, La Guardia y Porongo (Ayacucho), redondeada hacia afuera. ≈ 82 km × 137 km.
SANTA_CRUZ_BBOX = (-63.5272, -18.2715, -62.7486, -17.0356)

# Centro de la ciudad (cobertura anterior a S33; rectángulo de docs/fair/mapas-osm/ciudad.json), EPSG:4326.
SANTA_CRUZ_CENTRO_BBOX = (-63.24, -17.86, -63.10, -17.72)

# Gran Santa Cruz 2026–2027 (anillos exteriores, Plan 3000, Villa 1.º de Mayo, Pampa de la Isla,
# Virgen de Luján, Cotoca, Warnes, La Guardia norte, Paurito y Urubó/Porongo), EPSG:4326.
GRAN_SANTA_CRUZ_BBOX = (-63.36, -17.98, -63.00, -17.50)

# Cuadrícula de análisis: UTM 20S (EPSG:32720), la proyección de medición del proyecto (§12), a 20 m.
# 20 m es la resolución nativa de B11 (SWIR, la banda que define el NDBI) y de la máscara SCL, así que
# el NDBI no gana detalle real a 10 m; en Sentinel-1 (RTC de 10 m) el promedio a 20 m reduce el moteado
# y la lectura remota es 4 veces menor. Se puede cambiar con --resolution.
ANALYSIS_CRS = "EPSG:32720"
ANALYSIS_RESOLUTION_M = 20.0

# Salida web (EPSG:3857) con teselas de 512 px. Resolución en el terreno a −17,79°:
# z12 ≈ 18,2 m/píxel, z13 ≈ 9,1 m/píxel. El zoom máximo es el primero cuyo píxel es menor o igual
# que el de origen (20 m -> z12); más zoom solo duplica teselas sin detalle (MapLibre amplía z12).
# z10 (≈ 73 m/píxel) muestra el centro en una o dos teselas; el área metropolitana (S33) ocupa unas 3 × 4.
MIN_ZOOM = 10
MAX_ZOOM = 12
TILE_SIZE = 512

# Límites de la corrida para que termine en minutos y no quede colgada en una fuente remota.
S2_MAX_SCENES = 6
SCENE_TIMEOUT_S = 300  # tiempo máximo de pared por escena antes de descartarla
STAC_TIMEOUT_S = 60

COPERNICUS_ATTRIBUTION = "Contiene datos modificados de Copernicus Sentinel {years}"


@dataclass(frozen=True)
class Source:
    id: str
    name: str
    stac_url: str
    collection: str
    assets: dict[str, str]
    license: str
    license_url: str
    attribution: str
    providers: str
    signer: str | None = None  # "planetary-computer" si las URLs requieren firma SAS
    gdal_env: dict[str, str] = field(default_factory=dict)
    requires_account: bool = False
    tested: bool = True
    notes: str = ""


SENTINEL_LEGAL = "https://sentinel.esa.int/documents/247904/690755/Sentinel_Data_Legal_Notice"

S2_SOURCES = {
    "earth-search": Source(
        id="earth-search",
        name="Earth Search (Element 84) — Sentinel-2 L2A COG en AWS Open Data",
        stac_url="https://earth-search.aws.element84.com/v1",
        collection="sentinel-2-l2a",
        assets={"green": "green", "red": "red", "nir": "nir", "swir16": "swir16", "scl": "scl"},
        license="Copernicus Sentinel Data Legal Notice (STAC: 'proprietary'; acceso libre, total y abierto)",
        license_url=SENTINEL_LEGAL,
        attribution=COPERNICUS_ATTRIBUTION,
        providers="ESA (productor), Sinergise y Element 84 (procesamiento a COG), AWS (alojamiento)",
    ),
    "planetary-computer": Source(
        id="planetary-computer",
        name="Microsoft Planetary Computer — Sentinel-2 L2A COG en Azure",
        stac_url="https://planetarycomputer.microsoft.com/api/stac/v1",
        collection="sentinel-2-l2a",
        assets={"green": "B03", "red": "B04", "nir": "B08", "swir16": "B11", "scl": "SCL"},
        license="Copernicus Sentinel Data Terms and Conditions (STAC: 'proprietary'; acceso libre, total y abierto)",
        license_url="https://scihub.copernicus.eu/twiki/pub/SciHubWebPortal/TermsConditions/"
        "Sentinel_Data_Terms_and_Conditions.pdf",
        attribution=COPERNICUS_ATTRIBUTION,
        providers="ESA (productor), Esri (conversión a COG), Microsoft (alojamiento)",
        signer="planetary-computer",
        notes="Alternativa abierta a Earth Search: mismos productos L2A de ESA. Los COG no declaran nodata "
        "ni raster:bands; se usa nodata 0 y la regla de la línea base de procesamiento (>= 04.00: DN − 1000).",
    ),
    "cdse": Source(
        id="cdse",
        name="Copernicus Data Space Ecosystem — Sentinel-2 L2A",
        stac_url="https://stac.dataspace.copernicus.eu/v1",
        collection="sentinel-2-l2a",
        # Nombres de activo del STAC de CDSE: a verificar con la cuenta (T3/PT-40).
        assets={"green": "B03_10m", "red": "B04_10m", "nir": "B08_10m", "swir16": "B11_20m", "scl": "SCL_20m"},
        license="Copernicus Sentinel Data Legal Notice",
        license_url=SENTINEL_LEGAL,
        attribution=COPERNICUS_ATTRIBUTION,
        providers="ESA / Comisión Europea (Copernicus Data Space Ecosystem)",
        gdal_env={
            "AWS_S3_ENDPOINT": "eodata.dataspace.copernicus.eu",
            "AWS_VIRTUAL_HOSTING": "FALSE",
            "AWS_HTTPS": "YES",
        },
        requires_account=True,
        tested=False,
        notes="Requiere AWS_ACCESS_KEY_ID y AWS_SECRET_ACCESS_KEY de S3 de CDSE (cuenta de Luis Janco, "
        "D33). Ruta no probada: la cuenta todavía no existe (T3).",
    ),
}

S1_SOURCES = {
    "planetary-computer": Source(
        id="planetary-computer",
        name="Microsoft Planetary Computer — Sentinel-1 RTC (gamma0 con corrección radiométrica del terreno)",
        stac_url="https://planetarycomputer.microsoft.com/api/stac/v1",
        collection="sentinel-1-rtc",
        assets={"vv": "vv"},
        license="CC-BY-4.0 (campo license del STAC de la colección; licenciante: Microsoft); "
        "datos de origen bajo el Copernicus Sentinel Data Legal Notice",
        license_url="https://creativecommons.org/licenses/by/4.0/",
        attribution=COPERNICUS_ATTRIBUTION
        + ", procesados por ESA; RTC de Microsoft Planetary Computer (procesamiento Catalyst), CC BY 4.0",
        providers="ESA (GRD), Catalyst (procesamiento RTC), Microsoft (alojamiento y licenciante)",
        signer="planetary-computer",
        notes="La descripción de la colección dice que se requiere cuenta de Planetary Computer para el "
        "token SAS; el 2026-12-09 el token anónimo funcionó. Puede cambiar.",
    ),
    "cdse": Source(
        id="cdse",
        name="Copernicus Data Space Ecosystem — Sentinel-1 GRD",
        stac_url="https://stac.dataspace.copernicus.eu/v1",
        collection="sentinel-1-grd",
        assets={"vv": "vv"},
        license="Copernicus Sentinel Data Legal Notice",
        license_url=SENTINEL_LEGAL,
        attribution=COPERNICUS_ATTRIBUTION,
        providers="ESA / Comisión Europea (Copernicus Data Space Ecosystem)",
        requires_account=True,
        tested=False,
        notes="GRD está en geometría de radar y sin calibrar: falta calibración radiométrica y corrección "
        "del terreno antes de comparar escenas. No implementado; ver README (preguntas abiertas).",
    ),
}

OPEN_METEO = {
    "name": "Open-Meteo Historical Weather API (reanálisis)",
    "url": "https://archive-api.open-meteo.com/v1/archive",
    "license": "CC BY 4.0 según open-meteo.com; condiciones de uso y atribución a verificar (P9)",
    "attribution": "Datos meteorológicos de Open-Meteo.com",
}

# --- Etapa 9 (PT-30, PT-33): población por hexágono y susceptibilidad por tramo -------------------------

# H3 resolución 9 para población y accesibilidad (contrato de red vial, sección 7).
H3_RESOLUTION = 9

# P3 (D26): WorldPop elegida frente a Kontur Population; comparación en el README («Población»).
# Datos de la API de WorldPop (https://hub.worldpop.org/rest/data/pop/G2_CN_POP_R25A_100m?iso3=BOL),
# consultada el 2026-12-09: 16 archivos (años 2015–2030), todos con fecha de publicación 2025-09-01.
WORLDPOP_DEFAULT_YEAR = 2026
WORLDPOP = {
    "id": "worldpop-r2025a-cn-100m",
    "name": "WorldPop Global2 R2025A v1 — población restringida a asentamientos (constrained), 100 m",
    "url_template": "https://data.worldpop.org/GIS/Population/Global_2015_2030/R2025A/{year}/BOL/v1/100m/"
    "constrained/bol_pop_{year}_CN_100m_R2025A_v1.tif",
    "api": "https://hub.worldpop.org/rest/data/pop/G2_CN_POP_R25A_100m?iso3=BOL",
    "release_date": "2025-09-01",
    "resolution": "3 segundos de arco (≈ 89 m × 92 m a −17,8°), EPSG:4326, personas por píxel",
    "doi": "10.5258/SOTON/WP00839",
    "license": "CC BY 4.0 (https://hub.worldpop.org/data/licence.txt)",
    "license_url": "https://creativecommons.org/licenses/by/4.0/",
    "citation": "Bondarenko M., Priyatikanto R., Tejedor-Garavito N., Zhang W., McKeen T., Cunningham A., Woods T., "
    "Hilton J., Cihan D., Nosatiuk B., Brinkhoff T., Tatem A., Sorichetta A. 2025. Constrained estimates of "
    "2015-2030 total number of people per grid square at a resolution of 3 arc (approximately 100m at the "
    "equator) R2025A version v1. Global Demographic Data Project - Funded by The Bill and Melinda Gates "
    "Foundation (INV-045237). WorldPop - School of Geography and Environmental Science, University of "
    "Southampton. DOI:10.5258/SOTON/WP00839",
    "attribution": "Población: WorldPop (www.worldpop.org), R2025A, CC BY 4.0",
    "notes": "Versión alfa según WorldPop («may change over the coming year»). Los años posteriores al censo "
    "usado como base son proyecciones; si R2025A ya incorpora el Censo 2024 de Bolivia: a verificar.",
}

# Kontur Population (alternativa evaluada en P3, usada solo como control cruzado de totales).
# Datos de HDX (package kontur-population-bolivia-plurinational-state-of), consultado el 2026-12-09.
KONTUR = {
    "id": "kontur-population-bo-20261201",
    "name": "Kontur Population — Bolivia, hexágonos H3 de 400 m (resolución 8)",
    "url": "https://geodata-eu-central-1-kontur-public.s3.amazonaws.com/kontur_datasets/"
    "kontur_population_BO_20261201.gpkg.gz",
    "hdx": "https://data.humdata.org/dataset/kontur-population-bolivia-plurinational-state-of",
    "release_date": "2026-12-01",
    "resolution": "H3 resolución 8 (≈ 0,74 km² por celda)",
    "license": "CC BY 4.0 (HDX: Creative Commons Attribution International)",
    "attribution": "Kontur Population, CC BY 4.0",
}

# Copernicus DEM GLO-30 (DSM de 30 m), COG en AWS Open Data (Sinergise), teselas de 1° × 1° nombradas por su
# esquina suroeste. El centro cabe en S18 W064 (`url`); el área metropolitana (S33) necesita cuatro: S18 y S19
# por W064 y W063 (`susceptibilidad.dem_urls`).
COPERNICUS_DEM = {
    "id": "copernicus-dem-glo30-aws",
    "name": "Copernicus DEM GLO-30 Public (DSM, 1 segundo de arco ≈ 30 m), COG en AWS Open Data",
    "url": "https://copernicus-dem-30m.s3.amazonaws.com/Copernicus_DSM_COG_10_S18_00_W064_00_DEM/"
    "Copernicus_DSM_COG_10_S18_00_W064_00_DEM.tif",
    "url_template": "https://copernicus-dem-30m.s3.amazonaws.com/Copernicus_DSM_COG_10_{tile}_DEM/"
    "Copernicus_DSM_COG_10_{tile}_DEM.tif",
    "registry": "https://registry.opendata.aws/copernicus-dem/",
    "version": "Copernicus DEM 2021 (registro de AWS Open Data); STAC de Planetary Computer: 2021-04-22",
    "license": "Licencia de uso libre del Copernicus DEM (GLO-30 Public), ESA: "
    "https://dataspace.copernicus.eu/explore-data/data-collections/copernicus-contributing-missions/"
    "collections-description/COP-DEM",
    "attribution": "© DLR e.V. 2010-2014 and © Airbus Defence and Space GmbH 2014-2018 provided under COPERNICUS "
    "by the European Union and ESA; all rights reserved (texto exacto: a verificar con la licencia)",
}

OSM_LICENSE = {
    "license": "ODbL 1.0 (OpenStreetMap)",
    "attribution": "© colaboradores de OpenStreetMap",
    "source": "Geofabrik bolivia-latest.osm.pbf (el mismo extracto de alerta-build)",
}
