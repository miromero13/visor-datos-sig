"""Cadenas Sentinel-2 (construido/impermeable) y Sentinel-1 (agua nueva tras tormenta)."""

from __future__ import annotations

import platform
import time
from collections.abc import Callable, Sequence
from concurrent.futures import ThreadPoolExecutor, as_completed
from concurrent.futures import TimeoutError as FuturesTimeout
from dataclasses import dataclass, field, replace
from datetime import UTC, date, datetime, timedelta
from pathlib import Path

import numpy as np
import rasterio
from rasterio.enums import Resampling

from . import __version__, events, indices, outputs, sar
from .config import ANALYSIS_RESOLUTION_M, MAX_ZOOM, MIN_ZOOM, S2_MAX_SCENES, SCENE_TIMEOUT_S, TILE_SIZE, Source
from .stac import Grid, analysis_grid, gdal_env, open_client, read_into_grid, scale_offset

S2_PALETTE_LOW = (255, 214, 102)  # NDBI bajo dentro de lo construido
S2_PALETTE_HIGH = (189, 0, 38)  # NDBI alto
S1_PALETTE = {
    sar.CLASS_WATER_BOTH: (110, 170, 220, 150),
    sar.CLASS_NEW_WATER: (0, 60, 255, 230),
}


@dataclass
class CommonOptions:
    out_dir: Path
    bbox: tuple[float, float, float, float]
    min_zoom: int = MIN_ZOOM
    max_zoom: int = MAX_ZOOM
    pmtiles: bool = True
    workers: int = 4
    resolution_m: float = ANALYSIS_RESOLUTION_M
    scene_timeout_s: float = SCENE_TIMEOUT_S


# Lecturas abandonadas por tiempo cuyo hilo sigue vivo: la CLI termina el proceso sin esperarlas.
ABANDONED = {"count": 0}


@dataclass
class LoadReport:
    ok: list = field(default_factory=list)  # resultados en el orden de entrada
    failed: list[dict] = field(default_factory=list)  # {"id", "motivo"}


def load_scenes(
    fn: Callable,
    items: Sequence,
    ids: Sequence[str],
    workers: int,
    timeout_s: float,
    log=print,
    label: str = "escena",
) -> LoadReport:
    """Ejecuta `fn(item)` en paralelo, informa el avance por escena y descarta las que fallan o se cuelgan.

    El límite `timeout_s` es de pared para todo el lote multiplicado por las tandas de `workers`; las
    escenas sin terminar se registran como descartadas. Los hilos colgados no se pueden matar desde Python:
    los límites HTTP de GDAL (stac.GDAL_HTTP_ENV) son los que los terminan.
    """
    report = LoadReport()
    n = len(items)
    results: dict[int, object] = {}
    batches = max(1, -(-n // max(workers, 1)))
    ex = ThreadPoolExecutor(max_workers=max(workers, 1))
    futures = {ex.submit(fn, it): i for i, it in enumerate(items)}
    t0 = time.monotonic()
    done = 0
    try:
        for fut in as_completed(futures, timeout=timeout_s * batches):
            i = futures[fut]
            done += 1
            try:
                results[i] = fut.result()
                log(f"  {label} {done}/{n} lista: {ids[i]} ({time.monotonic() - t0:.0f} s)")
            except Exception as exc:  # noqa: BLE001 — una escena mala no detiene la corrida
                report.failed.append({"id": ids[i], "motivo": f"{type(exc).__name__}: {exc}"[:300]})
                log(f"  {label} {done}/{n} descartada: {ids[i]} — {type(exc).__name__}: {exc}")
    except FuturesTimeout:
        for fut, i in futures.items():
            if not fut.done():
                if not fut.cancel():
                    ABANDONED["count"] += 1
                report.failed.append({"id": ids[i], "motivo": f"sin respuesta en {timeout_s * batches:.0f} s"})
                log(f"  {label} descartada por tiempo: {ids[i]}")
    finally:
        ex.shutdown(wait=False, cancel_futures=True)
    report.ok = [results[i] for i in sorted(results)]
    return report


def zoom_justification(resolution_m: float, lat_deg: float, min_zoom: int, max_zoom: int) -> str:
    gr_max = outputs.ground_resolution_m(max_zoom, lat_deg, TILE_SIZE)
    gr_min = outputs.ground_resolution_m(min_zoom, lat_deg, TILE_SIZE)
    best = outputs.max_zoom_for_resolution(resolution_m, lat_deg, TILE_SIZE)
    return (
        f"Teselas de {TILE_SIZE} px a {lat_deg:.2f}°: z{max_zoom} ≈ {gr_max:.1f} m/píxel y "
        f"z{min_zoom} ≈ {gr_min:.0f} m/píxel. Con {resolution_m:g} m de origen el zoom máximo útil es z{best} "
        "(primer nivel con píxel <= origen); más zoom no agrega detalle y MapLibre amplía el último nivel."
    )


def _software() -> dict:
    import pystac_client

    return {
        "alerta_analysis": __version__,
        "python": platform.python_version(),
        "rasterio": rasterio.__version__,
        "gdal": rasterio.__gdal_version__,
        "numpy": np.__version__,
        "pystac_client": pystac_client.__version__,
    }


def _years(dates) -> str:
    ys = sorted({d.year for d in dates})
    return str(ys[0]) if len(ys) == 1 else f"{ys[0]}–{ys[-1]}"


def _publish(
    opts: CommonOptions,
    grid: Grid,
    layer: str,
    data: np.ndarray,
    data_desc: list[str],
    cls: np.ndarray,
    rgba: np.ndarray,
    meta: dict,
) -> dict:
    """Escribe COG de datos, COG de clases, PMTiles y metadatos de una capa."""
    out = opts.out_dir
    data_web, t = outputs.reproject_to_web(data.astype(np.float32), grid, np.nan, Resampling.bilinear)
    cls_web, t2 = outputs.reproject_to_web(cls, grid, 255, Resampling.nearest)
    rgba_web, t3 = outputs.reproject_to_web(rgba, grid, 0, Resampling.nearest)
    tags = {"layer": layer, "attribution": meta["atribucion"], "estado": meta["estado"]}
    files = [
        outputs.write_cog(
            out / f"{layer}-datos.tif",
            data_web,
            t,
            outputs.WEB_CRS,
            np.nan,
            data_desc,
            tags,
            overview_resampling="average",
        ),
        outputs.write_cog(out / f"{layer}-clases.tif", cls_web, t2, outputs.WEB_CRS, 255, ["clase"], tags),
    ]
    rgba_tif = out / "tmp" / f"{layer}-rgba.tif"
    outputs.write_cog(rgba_tif, rgba_web, t3, outputs.WEB_CRS, None, ["r", "g", "b", "a"])
    if opts.pmtiles:
        files.append(
            outputs.write_pmtiles(
                rgba_tif,
                out / f"{layer}.pmtiles",
                name=layer,
                description=meta["titulo"],
                attribution=meta["atribucion"],
                min_zoom=opts.min_zoom,
                max_zoom=opts.max_zoom,
                tile_size=TILE_SIZE,
            )
        )
    meta["salida"] = {
        "crs": outputs.WEB_CRS,
        "limites_lonlat": outputs.lonlat_bounds(t, data_web.shape[2], data_web.shape[1], outputs.WEB_CRS),
        "tamano_px": [int(data_web.shape[2]), int(data_web.shape[1])],
        "pmtiles": {
            "formato": "PNG RGBA",
            "zoom": [opts.min_zoom, opts.max_zoom],
            "tesela_px": TILE_SIZE,
            "justificacion_zoom": zoom_justification(
                opts.resolution_m, (opts.bbox[1] + opts.bbox[3]) / 2.0, opts.min_zoom, opts.max_zoom
            ),
        }
        if opts.pmtiles
        else None,
        "archivos": [outputs.file_info(f) for f in files],
    }
    meta["software"] = _software()
    meta["generado_utc"] = datetime.now(UTC).isoformat(timespec="seconds")
    outputs.write_metadata(out / f"{layer}.json", meta)
    return meta


# ---------------------------------------------------------------- Sentinel-2


@dataclass
class S2Options:
    source: Source
    start: date
    end: date
    max_cloud: float = 20.0
    max_scenes: int = S2_MAX_SCENES
    scl_invalid: tuple[int, ...] = indices.DEFAULT_SCL_INVALID
    ndbi_min: float = 0.0
    ndvi_max: float = 0.25
    mndwi_max: float = 0.0


S2_MAX_NODATA_PCT = 10.0


def select_s2_items(items: list, max_scenes: int) -> list:
    """Escenas con el tile casi completo primero (borde de pasada = tile parcial), luego menor nubosidad.

    `s2:nodata_pixel_percentage` es del tile de 110 km, no del área; las parciales quedan al final y solo
    se usan si faltan escenas completas. La cobertura real en el área se informa por escena.
    """

    def key(it):
        nodata = it.properties.get("s2:nodata_pixel_percentage")
        partial = nodata is None or float(nodata) > S2_MAX_NODATA_PCT
        return (partial, float(it.properties.get("eo:cloud_cover", 100.0)), it.id)

    return sorted(items, key=key)[:max_scenes]


def run_s2(opts: CommonOptions, s2: S2Options, log=print) -> dict:
    t0 = time.monotonic()
    grid = analysis_grid(opts.bbox, res=opts.resolution_m)
    env = gdal_env(s2.source)
    client = open_client(s2.source)
    search = client.search(
        collections=[s2.source.collection],
        bbox=list(opts.bbox),
        datetime=f"{s2.start.isoformat()}/{s2.end.isoformat()}",
        query={"eo:cloud_cover": {"lt": s2.max_cloud}},
    )
    items = select_s2_items(list(search.items()), s2.max_scenes)
    if not items:
        raise RuntimeError("Sentinel-2: no hay escenas con esos filtros.")
    log(f"Sentinel-2: {len(items)} escenas ({s2.source.id}), cuadrícula {grid.width}×{grid.height} px")

    bands = ["green", "red", "nir", "swir16"]

    def load(item):
        scl, _ = read_into_grid(item.assets[s2.source.assets["scl"]].href, grid, Resampling.nearest, env)
        valid = indices.scl_valid_mask(scl, s2.scl_invalid)
        out = {}
        for b in bands:
            asset = item.assets[s2.source.assets[b]]
            dn, nodata = read_into_grid(asset.href, grid, Resampling.average, env)
            scale, offset, nd = scale_offset(
                asset.to_dict(),
                item.properties.get("s2:processing_baseline"),
                bool(item.properties.get("earthsearch:boa_offset_applied", False)),
            )
            out[b] = indices.apply_scale_offset(dn, scale, offset, nodata if nodata is not None else nd)
            out[b + "_scale_offset"] = (scale, offset)
        return item, valid, out

    for it in items:
        log(f"  candidata {it.id} · {it.datetime:%Y-%m-%d} · nubosidad {it.properties.get('eo:cloud_cover')}%")
    report = load_scenes(load, items, [it.id for it in items], opts.workers, opts.scene_timeout_s, log, "S2")
    loaded = report.ok
    if not loaded:
        raise RuntimeError(f"Sentinel-2: ninguna escena se pudo leer: {report.failed}")

    valid_stack = np.stack([v for _, v, _ in loaded])
    comp = {}
    for b in bands:
        comp[b], count = indices.median_composite(np.stack([o[b] for _, _, o in loaded]), valid_stack)
    ndvi_v = indices.ndvi(comp["nir"], comp["red"])
    ndbi_v = indices.ndbi(comp["swir16"], comp["nir"])
    mndwi_v = indices.mndwi(comp["green"], comp["swir16"])
    cls = indices.built_up_class(ndbi_v, ndvi_v, mndwi_v, s2.ndbi_min, s2.ndvi_max, s2.mndwi_max)
    rgba = outputs.render_ramp(
        ndbi_v, cls == indices.CLASS_BUILT, s2.ndbi_min, 0.3, S2_PALETTE_LOW, S2_PALETTE_HIGH, 200
    )

    scenes = []
    for item, valid, o in loaded:
        scenes.append(
            {
                "id": item.id,
                "fecha_adquisicion_utc": item.datetime.isoformat(),
                "plataforma": item.properties.get("platform"),
                "nubosidad_escena_pct": item.properties.get("eo:cloud_cover"),
                "sin_dato_tile_pct": item.properties.get("s2:nodata_pixel_percentage"),
                "linea_base_procesamiento": item.properties.get("s2:processing_baseline"),
                "pixeles_validos_en_area_pct": round(100.0 * float(valid.mean()), 1),
                "escala_desplazamiento": o["nir_scale_offset"],
                "desplazamiento_boa_ya_aplicado": item.properties.get("earthsearch:boa_offset_applied"),
                "stac_item": f"{s2.source.stac_url}/collections/{s2.source.collection}/items/{item.id}",
            }
        )
    dates = [it.datetime for it, _, _ in loaded]
    built = cls == indices.CLASS_BUILT
    valid_px = cls != indices.NODATA_CLASS
    meta = {
        "capa": "alerta-s2-construido",
        "titulo": "Superficie construida o impermeable (Sentinel-2, NDBI con máscaras NDVI y MNDWI)",
        "producto": "Impermeabilidad — variable de susceptibilidad (E9.3) y capa de análisis (E10)",
        "sensor": "Sentinel-2 MSI, nivel 2A (reflectancia de superficie)",
        "estado": "producto de análisis de temporada seca; umbrales iniciales sin calibrar con verdad de campo",
        "area_bbox_wgs84": list(opts.bbox),
        "periodo": {"inicio": s2.start.isoformat(), "fin": s2.end.isoformat()},
        "escenas": scenes,
        "fuente": {
            "nombre": s2.source.name,
            "stac": s2.source.stac_url,
            "coleccion": s2.source.collection,
            "proveedores": s2.source.providers,
            "licencia": s2.source.license,
            "licencia_url": s2.source.license_url,
        },
        "procesamiento": {
            "cuadricula_analisis": {
                "crs": grid.crs,
                "resolucion_m": grid.transform.a,
                "tamano_px": [grid.width, grid.height],
            },
            "remuestreo": f"promedio para reflectancia (B03/B04/B08 de 10 m y B11 de 20 m a {opts.resolution_m:g} m, "
            "sin contar sin dato), vecino más cercano para SCL",
            "mascara_nubes": {"banda": "SCL (Sen2Cor)", "clases_descartadas": list(s2.scl_invalid)},
            "filtro_escenas": {
                "nubosidad_max_pct": s2.max_cloud,
                "max_escenas": s2.max_scenes,
                "orden": f"tile con <= {S2_MAX_NODATA_PCT:g} % sin dato primero, luego menor nubosidad",
                "descartadas_en_lectura": report.failed,
            },
            "compuesto": "mediana por píxel de B03, B04, B08 y B11 válidos",
            "indices": {
                "NDVI": "(B08 − B04) / (B08 + B04)",
                "NDBI": "(B11 − B08) / (B11 + B08)",
                "MNDWI": "(B03 − B11) / (B03 + B11)",
            },
            "clasificacion": {
                "construido": f"NDBI > {s2.ndbi_min} y NDVI < {s2.ndvi_max} y MNDWI < {s2.mndwi_max}",
                "clases": {"0": "no construido", "1": "construido o impermeable", "255": "sin dato"},
            },
            "estadisticas": {
                "pixeles_validos_pct": round(100.0 * float(valid_px.mean()), 1),
                "construido_pct_de_validos": round(100.0 * float(built.sum()) / max(int(valid_px.sum()), 1), 1),
                "observaciones_validas_mediana": int(np.median(count)),
            },
        },
        "leyenda_pmtiles": "Píxeles construidos; color de amarillo (NDBI ≈ 0) a rojo (NDBI ≥ 0,3). Resto transparente.",
        "bandas_cog_datos": ["ndvi", "ndbi", "mndwi", "observaciones_validas"],
        "limitaciones": [
            "En temporada seca el suelo desnudo y los pastos secos también dan NDBI > 0: puede marcarse "
            "como construido. Los umbrales deben calibrarse con puntos de control.",
            f"{opts.resolution_m:g} m de resolución: calles angostas y techos pequeños se mezclan con la "
            "vegetación vecina.",
        ],
        "atribucion": s2.source.attribution.format(years=_years(dates)),
    }
    data = np.stack([ndvi_v, ndbi_v, mndwi_v, count.astype(np.float32)])
    result = _publish(opts, grid, "alerta-s2-construido", data, meta["bandas_cog_datos"], cls, rgba, meta)
    result["duracion_s"] = round(time.monotonic() - t0, 1)
    outputs.write_metadata(opts.out_dir / "alerta-s2-construido.json", result)
    return result


# ---------------------------------------------------------------- Sentinel-1


@dataclass
class S1Options:
    source: Source
    start: date
    end: date
    # Sin modo por defecto (T36): `tecnica=False` exige evento documentado (fecha, fuente y par).
    tecnica: bool = False
    pre_date: date | None = None
    post_date: date | None = None
    min_post_rain_mm: float = 10.0
    max_pre_rain_mm: float = 1.0
    speckle_window: int = 5
    min_drop_db: float = 3.0
    max_plausible_db: float = -15.0
    fallback_db: float = -18.0
    evento_fecha: date | None = None
    evento_fuente: str | None = None


S1_LAYER = "alerta-s1-agua-nueva"


def s1_destino(opts: CommonOptions, mode: str) -> tuple[CommonOptions, str]:
    """Carpeta y nombre de la capa: la corrida técnica va aparte, con otro nombre, para no publicarla nunca."""
    if mode == "tecnica":
        return replace(opts, out_dir=opts.out_dir / events.TECNICA_DIR), S1_LAYER + events.TECNICA_SUFFIX
    return opts, S1_LAYER


def _bbox_inside(inner, outer) -> bool:
    return outer[0] <= inner[0] and outer[1] <= inner[1] and outer[2] >= inner[2] and outer[3] >= inner[3]


def run_s1(opts: CommonOptions, s1: S1Options, log=print) -> dict:
    mode = events.check_s1_request(s1.tecnica, s1.evento_fecha, s1.evento_fuente, s1.pre_date, s1.post_date)
    if s1.source.id == "cdse":
        raise RuntimeError(s1.source.notes)
    opts, layer = s1_destino(opts, mode)
    t0 = time.monotonic()
    # La búsqueda cubre siempre el par pedido, aunque --s1-start/--s1-end no lo incluyan.
    search_start = min(s1.start, s1.pre_date) if s1.pre_date else s1.start
    search_end = max(s1.end, s1.post_date) if s1.post_date else s1.end
    grid = analysis_grid(opts.bbox, res=opts.resolution_m)
    env = gdal_env(s1.source)
    client = open_client(s1.source)
    items = list(
        client.search(
            collections=[s1.source.collection],
            bbox=list(opts.bbox),
            datetime=f"{search_start.isoformat()}/{search_end.isoformat()}",
        ).items()
    )
    items = [it for it in items if it.bbox and _bbox_inside(opts.bbox, it.bbox)]
    by_id = {it.id: it for it in items}
    scenes = [
        events.SarScene(
            it.id,
            it.datetime,
            it.properties.get("sat:orbit_state", "?"),
            int(it.properties.get("sat:relative_orbit", -1)),
        )
        for it in items
    ]
    log(f"Sentinel-1: {len(scenes)} escenas que cubren el área ({s1.source.id})")
    rain_info = None
    selection_note = {}
    pair = None
    label = events.run_status(mode)
    candidate = None
    if s1.pre_date and s1.post_date:
        pre = [s for s in scenes if s.acquired.date() == s1.pre_date]
        post = [s for s in scenes if s.acquired.date() == s1.post_date]
        cands = [(a, b) for a in pre for b in post if a.geometry_key == b.geometry_key]
        if not cands:
            raise RuntimeError("No hay escenas anterior y posterior con la misma órbita en esas fechas.")
        pair = cands[0]
        if mode == "documentado":
            selection_note = {"regla": "par anterior/posterior indicado para el evento documentado"}
        else:
            selection_note = {"regla": "par indicado para la corrida técnica"}
    else:  # solo corrida técnica: la lluvia de reanálisis sugiere un par, nunca un evento publicable
        from . import rain

        lat = (opts.bbox[1] + opts.bbox[3]) / 2.0
        lon = (opts.bbox[0] + opts.bbox[2]) / 2.0
        end = min(s1.end, date.today() - timedelta(days=1))
        hourly, rain_info = rain.fetch_hourly(lat, lon, s1.start - timedelta(days=2), end)
        sel = events.select_rain_event(scenes, hourly, s1.min_post_rain_mm, s1.max_pre_rain_mm)
        if sel:
            pair = (sel.pre, sel.post)
            candidate = events.LABEL_RAIN_CANDIDATE
            selection_note = {
                "regla": f"escena posterior con más lluvia en las 24 h previas (>= {s1.min_post_rain_mm} mm) y "
                f"escena anterior más cercana de la misma órbita con <= {s1.max_pre_rain_mm} mm en 24 h",
                "lluvia_24h_antes_escena_anterior_mm": sel.pre_rain_24h_mm,
                "lluvia_24h_antes_escena_posterior_mm": sel.post_rain_24h_mm,
                "lluvia_72h_antes_escena_posterior_mm": sel.post_rain_72h_mm,
            }
        else:
            selection_note = {"regla": "sin escena con lluvia suficiente; se usó el par más reciente"}
    if pair is None:
        pair = events.latest_pair(scenes)
        if pair is None:
            raise RuntimeError("Sentinel-1: no hay dos escenas comparables en el período.")
    pre_s, post_s = pair
    log(f"Sentinel-1: anterior {pre_s.scene_id}, posterior {post_s.scene_id} — {label}")

    def load(scene):
        item = by_id[scene.scene_id]
        # Promedio en potencia lineal (no en dB) al pasar de 10 m a la cuadrícula de análisis.
        lin, nodata = read_into_grid(item.assets[s1.source.assets["vv"]].href, grid, Resampling.average, env)
        lin = lin.astype(np.float32)
        if nodata is not None:
            lin[lin == nodata] = np.nan
        return lin

    report = load_scenes(load, [pre_s, post_s], [pre_s.scene_id, post_s.scene_id], 2, opts.scene_timeout_s, log, "S1")
    if len(report.ok) != 2:
        raise RuntimeError(f"Sentinel-1: no se pudieron leer las dos escenas del par: {report.failed}")
    pre_lin, post_lin = report.ok
    pre_db = sar.to_db(sar.box_mean(pre_lin, s1.speckle_window))
    post_db = sar.to_db(sar.box_mean(post_lin, s1.speckle_window))
    sample = np.concatenate([pre_db.ravel(), post_db.ravel()])
    sample = sample[np.isfinite(sample)]
    sample = sample[(sample > -35.0) & (sample < 10.0)]
    choice = sar.choose_water_threshold(sample, s1.max_plausible_db, s1.fallback_db)
    cls = sar.water_change_class(pre_db, post_db, choice.threshold_db, s1.min_drop_db)
    rgba = outputs.render_classes(cls, S1_PALETTE)
    valid = cls != sar.NODATA_CLASS
    nv = max(int(valid.sum()), 1)
    px_area_ha = grid.transform.a * grid.transform.a / 10_000.0

    def scene_meta(s, lin):
        it = by_id[s.scene_id]
        return {
            "id": s.scene_id,
            "fecha_adquisicion_utc": s.acquired.isoformat(),
            "plataforma": it.properties.get("platform"),
            "orbita": s.orbit_state,
            "orbita_relativa": s.relative_orbit,
            "modo": it.properties.get("sar:instrument_mode"),
            "polarizacion_usada": "VV",
            "producto_origen": it.properties.get("s1:product_identifier"),
            "pixeles_validos_en_area_pct": round(100.0 * float(np.isfinite(lin).mean()), 1),
            "stac_item": f"{s1.source.stac_url}/collections/{s1.source.collection}/items/{s.scene_id}",
        }

    meta = {
        "capa": layer,
        "titulo": "Agua nueva tras lluvia (Sentinel-1 VV, cambio entre escena anterior y posterior)",
        "producto": "Agua tras una tormenta — contraste con reportes de Agua y drenaje (E10)",
        "sensor": "Sentinel-1 C-SAR, modo IW, GRD con corrección radiométrica del terreno (gamma0)",
        "estado": label,
        "publicable": mode == "documentado",
        "evento": (
            {"fecha": s1.evento_fecha.isoformat(), "fuente": s1.evento_fuente.strip()}
            if mode == "documentado"
            else None
        ),
        "area_bbox_wgs84": list(opts.bbox),
        "escena_anterior": scene_meta(pre_s, pre_lin),
        "escena_posterior": scene_meta(post_s, post_lin),
        "seleccion_evento": {
            "modo": mode,
            "par_candidato_por_lluvia": candidate,
            **selection_note,
            "lluvia": rain_info,
        },
        "fuente": {
            "nombre": s1.source.name,
            "stac": s1.source.stac_url,
            "coleccion": s1.source.collection,
            "proveedores": s1.source.providers,
            "licencia": s1.source.license,
            "licencia_url": s1.source.license_url,
            "nota": s1.source.notes,
        },
        "procesamiento": {
            "cuadricula_analisis": {
                "crs": grid.crs,
                "resolucion_m": grid.transform.a,
                "tamano_px": [grid.width, grid.height],
            },
            "moteado": f"media móvil {s1.speckle_window}×{s1.speckle_window} en potencia lineal, ignorando sin dato",
            "escala": "dB = 10·log10(gamma0 VV)",
            "umbral_agua": {
                "metodo": choice.method,
                "umbral_db": round(choice.threshold_db, 2),
                "otsu_db": None if choice.otsu_db is None else round(choice.otsu_db, 2),
                "muestra": "píxeles válidos de ambas escenas entre −35 y 10 dB",
                "otsu_plausible_si_menor_o_igual_db": s1.max_plausible_db,
                "umbral_fijo_db": s1.fallback_db,
            },
            "agua_nueva": f"agua en la posterior (< umbral), no en la anterior, y caída >= {s1.min_drop_db} dB",
            "clases": {
                "0": "sin agua",
                "1": "agua en ambas",
                "2": "agua nueva",
                "3": "agua solo antes",
                "255": "sin dato",
            },
            "estadisticas": {
                "agua_nueva_ha": round(float((cls == sar.CLASS_NEW_WATER).sum()) * px_area_ha, 1),
                "agua_ambas_ha": round(float((cls == sar.CLASS_WATER_BOTH).sum()) * px_area_ha, 1),
                "agua_nueva_pct_de_validos": round(100.0 * float((cls == sar.CLASS_NEW_WATER).sum()) / nv, 3),
                "pixeles_validos_pct": round(100.0 * float(valid.mean()), 1),
            },
        },
        "leyenda_pmtiles": "Azul intenso: agua nueva. Celeste translúcido: agua en ambas escenas. Resto transparente.",
        "bandas_cog_datos": ["vv_anterior_db", "vv_posterior_db", "diferencia_db"],
        "limitaciones": [
            "Funciona mejor en zonas abiertas que entre edificios: en la ciudad la doble reflexión y las "
            "sombras de radar ocultan el agua en las calles.",
            "Una sola pasada cada 6–12 días: el agua puede haber drenado antes de la escena posterior.",
            "No validado con reportes ciudadanos ni en campo.",
        ],
        "atribucion": s1.source.attribution.format(years=_years([pre_s.acquired, post_s.acquired])),
    }
    data = np.stack([pre_db, post_db, post_db - pre_db])
    result = _publish(opts, grid, layer, data, meta["bandas_cog_datos"], cls, rgba, meta)
    result["duracion_s"] = round(time.monotonic() - t0, 1)
    outputs.write_metadata(opts.out_dir / f"{layer}.json", result)
    return result
