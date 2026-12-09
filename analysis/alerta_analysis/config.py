"""Parámetros fijos del área y de las fuentes de datos."""

from __future__ import annotations

from dataclasses import dataclass, field

# Área metropolitana de Santa Cruz de la Sierra (oeste, sur, este, norte), EPSG:4326.
# Fuente: docs/fair/etapa-0/contrato-red-vial.md (rectángulo de docs/fair/mapas-osm/ciudad.json).
SANTA_CRUZ_BBOX = (-63.24, -17.86, -63.10, -17.72)

# Cuadrícula de análisis: UTM 20S (EPSG:32720), la proyección de medición del proyecto (§12), a 20 m.
# 20 m es la resolución nativa de B11 (SWIR, la banda que define el NDBI) y de la máscara SCL, así que
# el NDBI no gana detalle real a 10 m; en Sentinel-1 (RTC de 10 m) el promedio a 20 m reduce el moteado
# y la lectura remota es 4 veces menor. Se puede cambiar con --resolution.
ANALYSIS_CRS = "EPSG:32720"
ANALYSIS_RESOLUTION_M = 20.0

# Salida web (EPSG:3857) con teselas de 512 px. Resolución en el terreno a −17,79°:
# z12 ≈ 18,2 m/píxel, z13 ≈ 9,1 m/píxel. El zoom máximo es el primero cuyo píxel es menor o igual
# que el de origen (20 m -> z12); más zoom solo duplica teselas sin detalle (MapLibre amplía z12).
# z10 (≈ 73 m/píxel) muestra toda el área metropolitana en una o dos teselas.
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
