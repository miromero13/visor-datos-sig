"""Susceptibilidad a anegamiento por tramo vial (PT-33, E9.3): evaluación multicriterio con pesos AHP.

Es un **índice relativo de susceptibilidad**, nunca una predicción de inundación (plan, E9.3).
"""

from __future__ import annotations

import csv
import json
import math
import platform
import time
from collections.abc import Sequence
from dataclasses import dataclass
from datetime import UTC, date, datetime
from pathlib import Path

import numpy as np
import rasterio
import shapely
from rasterio.enums import Resampling
from rasterio.errors import WindowError
from rasterio.warp import reproject, transform_bounds
from rasterio.windows import Window
from rasterio.warp import transform as warp_transform

from . import __version__, ahp, fuentes, red
from .config import ANALYSIS_CRS, COPERNICUS_DEM, OSM_LICENSE
from .stac import GDAL_HTTP_ENV, Grid, analysis_grid

VERSION_MODELO = "ahp-1"
CLASS_PROBS = (0.2, 0.4, 0.6, 0.8)  # quintiles de longitud de red

CRITERIA = ("impermeabilidad", "drenaje", "topografia")
CRITERIA_TEXT = {
    "impermeabilidad": "Fracción de superficie construida o impermeable en una ventana de ≈ 100 m centrada en el eje "
    "(Sentinel-2, T17)",
    "drenaje": "Distancia mínima del tramo al canal, drenaje o zanja más cercano (OSM waterway, RedDrenaje)",
    "topografia": "Posición topográfica relativa (TPI) con Copernicus GLO-30: cota menos la media de ≈ 1 km",
}
SENSE = {"impermeabilidad": True, "drenaje": False, "topografia": False}  # True: mayor valor = más susceptible

JUDGMENTS = (
    ahp.Judgment(
        "impermeabilidad",
        "drenaje",
        2,
        "La superficie impermeable genera la escorrentía que satura calles y sumideros (coeficiente C del método "
        "racional) y está medida de forma uniforme en toda el área con Sentinel-2. La distancia a canales mide la "
        "exposición a desbordes, pero depende de la cobertura OSM de drenajes, que el plan (E9.3) advierte "
        "incompleta. Ventaja solo leve (2) y no moderada (3) porque la medida Sentinel-2 es indirecta y sus "
        "umbrales no están calibrados con verdad de campo (README, Etapa 10).",
    ),
    ahp.Judgment(
        "impermeabilidad",
        "topografia",
        5,
        "El plan (E9.3 y §12) indica que GLO-30 tiene 30 m, es grueso para una ciudad tan plana y debe llevar peso "
        "bajo; además es un modelo de superficie (incluye edificios y árboles), no del terreno. Importancia fuerte "
        "(5) de la impermeabilidad sobre la topografía.",
    ),
    ahp.Judgment(
        "drenaje",
        "topografia",
        3,
        "La cercanía a un canal es una exposición física directa (el catálogo tiene el tipo «canal desbordado», "
        "D39) y su geometría es exacta donde está mapeada; la posición topográfica a 30 m es un criterio débil por "
        "la misma razón del juicio anterior. Importancia moderada (3), un grado menos que la impermeabilidad "
        "porque la cobertura OSM del drenaje es incompleta.",
    ),
)

OMITTED = {
    "anegamientos_historicos": "Sin fuente abierta con puntos fechados para Santa Cruz: el OSM del extracto solo trae "
    "las marcas usadas en la validación (hazard=flooding, flood_prone=yes). La prensa y el municipio requieren carga "
    "manual con fuente y fecha en dbo.AnegamientosHistoricos (a verificar).",
    "reportes_ciudadanos": "Todavía no hay reportes reales de Agua y drenaje (E12). Se agregan al modelo cuando "
    "existan.",
    "pendiente": "Con un DSM de 30 m en una ciudad casi plana, la pendiente refleja sobre todo edificios y árboles; "
    "no se usa (la posición topográfica relativa ya es el criterio débil del relieve).",
}


@dataclass
class Options:
    out_dir: Path
    bbox: tuple[float, float, float, float]
    graph: Path
    pbf: Path
    s2_classes: Path
    dem_url: str | Sequence[str] | None = None  # None: las teselas GLO-30 que cubren el área (dem_urls)
    impervious_window_m: float = 50.0
    tpi_radius_m: float = 500.0
    sample_step_m: float = 10.0
    match_radius_m: float = 100.0


# --- Rásteres -------------------------------------------------------------------------------------------


def box_mean(a: np.ndarray, r: int) -> np.ndarray:
    """Media en ventana cuadrada (2r+1)² ignorando `NaN` (imagen integral); `NaN` si no hay datos."""
    v = np.asarray(a, dtype=np.float64)
    ok = np.isfinite(v)
    vals = np.pad(np.where(ok, v, 0.0), r)
    cnt = np.pad(ok.astype(np.float64), r)

    def window_sum(x):
        s = np.pad(x.cumsum(0).cumsum(1), ((1, 0), (1, 0)))
        k = 2 * r + 1
        return s[k:, k:] - s[:-k, k:] - s[k:, :-k] + s[:-k, :-k]

    tot, n = window_sum(vals), window_sum(cnt)
    with np.errstate(invalid="ignore", divide="ignore"):
        return np.where(n > 0, tot / n, np.nan)


def sample(grid: Grid, arr: np.ndarray, xs: np.ndarray, ys: np.ndarray) -> np.ndarray:
    """Valor del píxel que contiene cada punto (x, y en el CRS de la cuadrícula); `NaN` fuera."""
    inv = ~grid.transform
    cols, rows = inv @ (np.asarray(xs), np.asarray(ys))
    cols, rows = np.floor(cols).astype(np.int64), np.floor(rows).astype(np.int64)
    ok = (rows >= 0) & (rows < arr.shape[0]) & (cols >= 0) & (cols < arr.shape[1])
    out = np.full(len(xs), np.nan)
    out[ok] = arr[rows[ok], cols[ok]]
    return out


def mean_by_index(values: np.ndarray, index: np.ndarray, n: int) -> np.ndarray:
    ok = np.isfinite(values)
    s = np.bincount(index[ok], weights=values[ok], minlength=n)
    c = np.bincount(index[ok], minlength=n)
    with np.errstate(invalid="ignore", divide="ignore"):
        return np.where(c > 0, s / np.maximum(c, 1), np.nan)


def impervious_grid(classes_path: Path, bbox, res: float = 20.0) -> tuple[Grid, np.ndarray, dict]:
    """Clases S2 (0 no construido, 1 construido, 255 sin dato) a UTM 20S, como 0/1/NaN."""
    grid = analysis_grid(bbox, res=res)
    dst = np.full((grid.height, grid.width), 255, dtype=np.uint8)
    with rasterio.open(classes_path) as src:
        reproject(
            rasterio.band(src, 1),
            dst,
            dst_transform=grid.transform,
            dst_crs=grid.crs,
            dst_nodata=255,
            resampling=Resampling.nearest,
        )
        tags = src.tags()
    built = np.where(dst == 255, np.nan, (dst == 1).astype(np.float64))
    return grid, built, tags


def _dem_margin_deg(margin_m: float) -> float:
    return margin_m / 111_000.0 + 0.005


def _tile_name(lat: int, lon: int) -> str:
    ns = "N" if lat >= 0 else "S"
    ew = "E" if lon >= 0 else "W"
    return f"{ns}{abs(lat):02d}_00_{ew}{abs(lon):03d}_00"


def dem_urls(bbox, margin_deg: float = 0.0) -> list[str]:
    """Teselas GLO-30 de 1° (nombradas por su esquina suroeste) que tocan el rectángulo más el margen, de norte a
    sur y de oeste a este. El centro usa solo S18 W064; el área metropolitana (S33), cuatro."""
    w, s, e, n = bbox
    w, s, e, n = w - margin_deg, s - margin_deg, e + margin_deg, n + margin_deg
    lats = range(math.floor(s), max(math.floor(s), math.ceil(n) - 1) + 1)
    lons = range(math.floor(w), max(math.floor(w), math.ceil(e) - 1) + 1)
    return [COPERNICUS_DEM["url_template"].format(tile=_tile_name(la, lo)) for la in reversed(lats) for lo in lons]


def dem_grid(urls: str | Sequence[str], bbox, margin_m: float, res: float = 30.0) -> tuple[Grid, np.ndarray, dict]:
    """Ventana de los COG GLO-30 (EPSG:4326) reproyectada a UTM 20S a 30 m (bilineal), con margen. Con varias
    teselas, cada una se reproyecta aparte y llena los píxeles que las anteriores dejaron sin dato; una tesela
    que no toca el área se omite."""
    deg = _dem_margin_deg(margin_m)
    w, s, e, n = bbox
    grid = analysis_grid((w - deg, s - deg, e + deg, n + deg), res=res)
    dst = np.full((grid.height, grid.width), np.nan, dtype=np.float32)
    tiles = []
    info: dict = {}
    for url in [urls] if isinstance(urls, str) else list(urls):
        path = url if url.startswith("/") else f"/vsicurl/{url}"
        with rasterio.Env(**GDAL_HTTP_ENV), rasterio.open(path) as src:
            left, bottom, right, top = transform_bounds(grid.crs, src.crs, *_grid_bounds(grid), densify_pts=21)
            win = src.window(left - 0.002, bottom - 0.002, right + 0.002, top + 0.002).round_offsets().round_lengths()
            try:
                win = win.intersection(Window(0, 0, src.width, src.height))
            except WindowError:
                continue
            if win.width <= 0 or win.height <= 0:
                continue
            data = src.read(1, window=win).astype(np.float32)
            nodata = src.nodata
            if nodata is not None:
                data[data == nodata] = np.nan
            part = np.full_like(dst, np.nan)
            reproject(
                data,
                part,
                src_transform=src.window_transform(win),
                src_crs=src.crs,
                src_nodata=np.nan,
                dst_transform=grid.transform,
                dst_crs=grid.crs,
                dst_nodata=np.nan,
                resampling=Resampling.bilinear,
            )
            fill = np.isnan(dst) & np.isfinite(part)
            dst[fill] = part[fill]
            del part
            info.setdefault("crs", str(src.crs))
            info.setdefault("res_grados", list(src.res))
            tiles.append({"archivo": url, "ventana_px": [int(win.width), int(win.height)]})
    if not tiles:
        raise RuntimeError("DEM: ninguna tesela toca el área")
    info["teselas"] = tiles
    if len(tiles) == 1:
        info["ventana_px"] = tiles[0]["ventana_px"]
    return grid, dst.astype(np.float64), info


def _grid_bounds(grid: Grid) -> tuple[float, float, float, float]:
    t = grid.transform
    return t.c, t.f + t.e * grid.height, t.c + t.a * grid.width, t.f


# --- Geometrías ------------------------------------------------------------------------------------------


def to_utm(lat_e7: np.ndarray, lon_e7: np.ndarray) -> tuple[np.ndarray, np.ndarray]:
    xs, ys = warp_transform(
        "EPSG:4326", ANALYSIS_CRS, (np.asarray(lon_e7) / 1e7).tolist(), (np.asarray(lat_e7) / 1e7).tolist()
    )
    return np.asarray(xs), np.asarray(ys)


def lines_utm(parts: Sequence[tuple[Sequence[int], Sequence[int]]]) -> np.ndarray:
    """LineStrings en UTM 20S a partir de listas (lat_e7, lon_e7)."""
    lens = np.array([len(p[0]) for p in parts])
    lat = np.concatenate([np.asarray(p[0]) for p in parts])
    lon = np.concatenate([np.asarray(p[1]) for p in parts])
    xs, ys = to_utm(lat, lon)
    idx = np.repeat(np.arange(len(parts)), lens)
    return shapely.linestrings(np.column_stack([xs, ys]), indices=idx)


def nearest_distance(lines: np.ndarray, targets: np.ndarray) -> np.ndarray:
    if len(targets) == 0:
        return np.full(len(lines), np.nan)
    tree = shapely.STRtree(targets)
    (src, _), dist = tree.query_nearest(lines, return_distance=True, all_matches=False)
    out = np.full(len(lines), np.nan)
    out[src] = dist
    return out


def segment_samples(lines: np.ndarray, step_m: float) -> tuple[np.ndarray, np.ndarray, np.ndarray]:
    """Puntos cada ≤ `step_m` sobre cada tramo (vértices incluidos): x, y, índice de tramo."""
    dense = shapely.segmentize(lines, step_m)
    coords, idx = shapely.get_coordinates(dense, return_index=True)
    return coords[:, 0], coords[:, 1], idx


# --- Corrida ---------------------------------------------------------------------------------------------


def model() -> ahp.AhpResult:
    return ahp.ahp(ahp.matrix_from_judgments(CRITERIA, JUDGMENTS), CRITERIA)


def run_susceptibilidad(opts: Options, log=print) -> dict:
    t0 = time.monotonic()
    times: dict[str, float] = {}
    res = model()
    if not res.consistent:
        raise RuntimeError(f"matriz AHP inconsistente: CR = {res.cr:.3f} >= {ahp.CR_MAX}")
    weights = dict(zip(CRITERIA, (float(w) for w in res.weights), strict=True))
    log(f"AHP: pesos {weights}, CR = {res.cr:.4f}")

    t = time.monotonic()
    gr = red.read_graph(opts.graph)
    segs = red.graph_segments(gr)
    ids = np.array(sorted(segs), dtype=np.int64)
    times["grafo_s"] = round(time.monotonic() - t, 2)
    log(f"Grafo: {len(ids)} tramos ({opts.graph})")

    t = time.monotonic()
    osm = red.read_osm(opts.pbf, opts.bbox)
    verification = red.verify_segments(red.segment_ways(osm.roads, osm.nodes), osm.nodes, segs)
    drains = red.drain_parts(osm)
    times["osm_s"] = round(time.monotonic() - t, 2)
    log(f"OSM: {len(drains)} partes de drenaje; IdTramo coincide en todos: {verification['coinciden_todos']}")

    t = time.monotonic()
    lines = lines_utm([(segs[i].lat_e7, segs[i].lon_e7) for i in ids])
    drain_lines = lines_utm([([c[0] for c in d["coords"]], [c[1] for c in d["coords"]]) for d in drains])
    dist = nearest_distance(lines, drain_lines)
    sx, sy, sidx = segment_samples(lines, opts.sample_step_m)
    times["geometria_s"] = round(time.monotonic() - t, 2)

    t = time.monotonic()
    s2_grid, built, s2_tags = impervious_grid(opts.s2_classes, opts.bbox)
    r_imp = max(1, int(opts.impervious_window_m // s2_grid.transform.a))
    imp = mean_by_index(sample(s2_grid, box_mean(built, r_imp), sx, sy), sidx, len(ids))
    times["impermeabilidad_s"] = round(time.monotonic() - t, 2)

    t = time.monotonic()
    urls = opts.dem_url or dem_urls(opts.bbox, _dem_margin_deg(opts.tpi_radius_m) + 0.002)
    dem_g, dem, dem_info = dem_grid(urls, opts.bbox, opts.tpi_radius_m)
    r_tpi = max(1, int(round(opts.tpi_radius_m / dem_g.transform.a)))
    tpi_grid = dem - box_mean(dem, r_tpi)
    tpi = mean_by_index(sample(dem_g, tpi_grid, sx, sy), sidx, len(ids))
    elev = mean_by_index(sample(dem_g, dem, sx, sy), sidx, len(ids))
    times["dem_s"] = round(time.monotonic() - t, 2)

    raw = {"impermeabilidad": imp, "drenaje": dist, "topografia": tpi}
    scores, norm_info = {}, {}
    for c in CRITERIA:
        scores[c], norm_info[c] = ahp.normalize(raw[c], SENSE[c])
    index, missing = ahp.weighted_index(scores, weights)
    length_m = np.array([segs[i].length_cm for i in ids], dtype=np.float64) / 100.0
    breaks = ahp.weighted_quantile_breaks(index, length_m, CLASS_PROBS)
    classes = ahp.classify(index, breaks)

    rows = []
    for k, sid in enumerate(ids):
        rows.append(
            {
                "IdTramo": int(sid),
                "Indice": _r(index[k], 4),
                "Clase": classes[k] or "",
                "VersionModelo": VERSION_MODELO,
                "FraccionImpermeable": _r(imp[k], 4),
                "DistanciaDrenajeM": _r(dist[k], 1),
                "TpiM": _r(tpi[k], 2),
                "CotaDsmM": _r(elev[k], 1),
                "PuntajeImpermeabilidad": _r(scores["impermeabilidad"][k], 4),
                "PuntajeDrenaje": _r(scores["drenaje"][k], 4),
                "PuntajeTopografia": _r(scores["topografia"][k], 4),
                "CriteriosFaltantes": int(missing[k]),
                "LongitudM": round(float(length_m[k]), 2),
            }
        )
    out = opts.out_dir
    out.mkdir(parents=True, exist_ok=True)
    stem = "susceptibilidad_tramo"
    csv_path = out / f"{stem}.csv"
    with open(csv_path, "w", newline="", encoding="utf-8") as f:
        wr = csv.DictWriter(f, fieldnames=list(rows[0]), lineterminator="\r\n")
        wr.writeheader()
        wr.writerows(rows)
    gj_path = write_geojson(out / f"{stem}.geojson", ids, segs, index, classes)

    validation = validate(osm.flood_marks, lines, ids, classes, index, opts.match_radius_m)
    by_class = {}
    for name in ahp.CLASS_NAMES:
        sel = np.array([c == name for c in classes])
        by_class[name] = {"tramos": int(sel.sum()), "km": round(float(length_m[sel].sum() / 1000), 1)}

    snapshot = datetime.fromtimestamp(gr.osm_snapshot_unix, UTC).isoformat().replace("+00:00", "Z")
    meta = {
        "capa": stem,
        "tabla_destino": "dbo.SusceptibilidadTramo",
        "titulo": "Índice de susceptibilidad a anegamiento por tramo vial (evaluación multicriterio AHP)",
        "presentacion": "Índice relativo de susceptibilidad; no es una predicción de inundación (plan, E9.3).",
        "version_modelo": VERSION_MODELO,
        "fecha_modelo": date.today().isoformat(),
        "area_bbox_wgs84": list(opts.bbox),
        "red_vial": {
            "grafo": str(opts.graph),
            "grafo_sha256": fuentes.sha256_file(opts.graph),
            "instantanea_osm_utc": snapshot,
            "pbf_sha256": gr.source_sha256,
            "version_motor": gr.engine_version,
            "tramos": len(ids),
            "regla_id_tramo": "IdTramo = OsmWayId × 10 000 + parte (contrato de red vial, sección 3); estable solo "
            "dentro del mismo extracto: cargar con el IdInstantanea cuyo InstantaneasOsm.Suma = pbf_sha256",
            "verificacion_id_tramo": verification,
        },
        "criterios": {
            c: {
                "descripcion": CRITERIA_TEXT[c],
                "peso": round(weights[c], 6),
                "normalizacion": norm_info[c],
                "tramos_sin_dato": int(np.isnan(raw[c]).sum()),
            }
            for c in CRITERIA
        },
        "ahp": {
            **res.as_dict(),
            "escala": "Saaty 1–9",
            "juicios": [{"a": j.a, "b": j.b, "valor": j.value, "justificacion": j.rationale} for j in JUDGMENTS],
            "autoria": "Juicios propuestos por el equipo de desarrollo a partir de las advertencias del plan (E9.3); "
            "revisión por Ilse Romero y Luis Janco: a verificar.",
        },
        "criterios_omitidos": OMITTED,
        "parametros": {
            "ventana_impermeabilidad": f"{2 * r_imp + 1}×{2 * r_imp + 1} píxeles de {s2_grid.transform.a:g} m "
            f"({(2 * r_imp + 1) * s2_grid.transform.a:g} m de lado, ≈ ±{(2 * r_imp + 1) * s2_grid.transform.a / 2:g} m "
            "del punto muestreado)",
            "tpi": f"cota − media de {2 * r_tpi + 1}×{2 * r_tpi + 1} píxeles de {dem_g.transform.a:g} m "
            f"(≈ {(2 * r_tpi + 1) * dem_g.transform.a / 1000:.2f} km)",
            "muestreo_tramo_m": opts.sample_step_m,
            "normalizacion": "mín–máx robusto entre percentiles 2 y 98; sin dato -> se reescalan los pesos del resto",
            "clases": "quintiles de longitud de red: cada clase reúne ≈ 20 % de los km",
            "cortes_indice": [round(b, 6) for b in breaks],
        },
        "resultado": {
            "por_clase": by_class,
            "indice_min": _r(np.nanmin(index), 4),
            "indice_max": _r(np.nanmax(index), 4),
            "tramos_con_criterios_faltantes": int((missing > 0).sum()),
        },
        "validacion": validation,
        "fuentes": {
            "red_vial_y_drenaje": {**OSM_LICENSE, "instantanea_utc": snapshot, "pbf": str(opts.pbf)},
            "impermeabilidad": {
                "archivo": str(opts.s2_classes),
                "sha256": fuentes.sha256_file(opts.s2_classes),
                "capa": s2_tags.get("layer"),
                "estado": s2_tags.get("estado"),
                "atribucion": s2_tags.get("attribution"),
                "metadatos": "alerta-s2-construido.json (escenas, fechas y licencia)",
            },
            "dem": {
                **COPERNICUS_DEM,
                "url_leida": [urls] if isinstance(urls, str) else list(urls),
                **dem_info,
                "teselas": [
                    {**tile, **(fuentes.head(tile["archivo"]) if not tile["archivo"].startswith("/") else {})}
                    for tile in dem_info["teselas"]
                ],
            },
        },
        "atribucion": "; ".join(
            [OSM_LICENSE["attribution"], s2_tags.get("attribution") or "", COPERNICUS_DEM["attribution"]]
        ),
        "archivos": [_info(csv_path), _info(gj_path)],
        "tiempos": times,
        "software": {
            "alerta_analysis": __version__,
            "python": platform.python_version(),
            "rasterio": rasterio.__version__,
            "gdal": rasterio.__gdal_version__,
            "shapely": shapely.__version__,
            "numpy": np.__version__,
        },
        "generado_utc": datetime.now(UTC).replace(microsecond=0).isoformat(),
        "duracion_s": round(time.monotonic() - t0, 1),
    }
    (out / f"{stem}.json").write_text(json.dumps(meta, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    return meta


def validate(marks: list[dict], lines: np.ndarray, ids: np.ndarray, classes, index, radius_m: float) -> dict:
    """§9: porcentaje de anegamientos conocidos que caen en tramos Alta o Muy alta."""
    result = {
        "metodo": "cada punto de anegamiento conocido se asocia al tramo más cercano (≤ "
        f"{radius_m:g} m); se informa el porcentaje en clases Alta o Muy alta. Línea base al azar: 40 % "
        "(las dos clases reúnen el 40 % de los km).",
        "fuentes_buscadas": "OSM del mismo extracto (hazard=flooding, flood_prone=yes); dbo.AnegamientosHistoricos "
        "vacía; reportes reales de Agua y drenaje: todavía ninguno (E12).",
        "puntos": [],
    }
    if marks:
        xs, ys = to_utm(
            np.array([round(m["lat"] * 1e7) for m in marks]), np.array([round(m["lon"] * 1e7) for m in marks])
        )
        pts = shapely.points(xs, ys)
        tree = shapely.STRtree(lines)
        (src, near), dist = tree.query_nearest(pts, return_distance=True, all_matches=False)
        for p, k, d in zip(src, near, dist, strict=True):
            m = marks[int(p)]
            ok = d <= radius_m
            result["puntos"].append(
                {
                    "fuente": f"OSM {m['tipo']} {m['osm_id']}",
                    "etiquetas": {
                        k2: v for k2, v in m["etiquetas"].items() if k2 in ("hazard", "flood_prone", "highway", "name")
                    },
                    "lat": round(m["lat"], 6),
                    "lon": round(m["lon"], 6),
                    "tramo_mas_cercano": int(ids[k]) if ok else None,
                    "distancia_m": round(float(d), 1),
                    "clase": classes[k] if ok else None,
                    "indice": _r(index[k], 4) if ok else None,
                }
            )
    matched = [p for p in result["puntos"] if p["clase"]]
    high = [p for p in matched if p["clase"] in ("Alta", "Muy alta")]
    result["puntos_asociados"] = len(matched)
    result["en_alta_o_muy_alta"] = len(high)
    result["porcentaje_alta_o_muy_alta"] = round(100 * len(high) / len(matched), 1) if matched else None
    result["conclusion"] = (
        "No hay validación estadística: con "
        f"{len(matched)} punto(s) real(es) el porcentaje no es interpretable. La validación espera los anegamientos "
        "reales que se registren con el protocolo §9.1 (E12) y los históricos que se carguen con fuente y fecha."
    )
    return result


def write_geojson(path: Path, ids, segs, index, classes) -> Path:
    feats = []
    for k, sid in enumerate(ids):
        s = segs[int(sid)]
        feats.append(
            {
                "type": "Feature",
                "properties": {"IdTramo": int(sid), "Indice": _r(index[k], 4), "Clase": classes[k]},
                "geometry": {
                    "type": "LineString",
                    "coordinates": [[x / 1e7, y / 1e7] for x, y in zip(s.lon_e7, s.lat_e7, strict=True)],
                },
            }
        )
    fc = {"type": "FeatureCollection", "features": feats}
    path.write_text(json.dumps(fc, ensure_ascii=False, separators=(",", ":")), encoding="utf-8")
    return path


def _r(v, nd: int):
    return None if v is None or not np.isfinite(v) else round(float(v), nd)


def _info(path: Path) -> dict:
    return {"archivo": path.name, "bytes": path.stat().st_size, "sha256": fuentes.sha256_file(path)}
