"""CLI: alerta-analysis {s2,s1,all,poblacion,susceptibilidad,carga-sql,sources}."""

from __future__ import annotations

import argparse
import json
import os
import subprocess
import sys
import tempfile
import time
from datetime import date, timedelta
from pathlib import Path

from . import events
from .config import (
    ANALYSIS_RESOLUTION_M,
    COPERNICUS_DEM,
    KONTUR,
    MIN_ZOOM,
    OSM_LICENSE,
    S1_SOURCES,
    S2_MAX_SCENES,
    S2_SOURCES,
    SANTA_CRUZ_BBOX,
    SCENE_TIMEOUT_S,
    TILE_SIZE,
    WORLDPOP,
    WORLDPOP_DEFAULT_YEAR,
)
from .outputs import max_zoom_for_resolution

DEFAULT_OUT = Path(__file__).resolve().parents[1] / "out"
LAYERS = ("alerta-s2-construido", "alerta-s1-agua-nueva")


def osm_cache_dir() -> Path:
    """Caché de alerta-build (L10/L16): `ALERTA_OSM_CACHE`, o `$(getconf DARWIN_USER_TEMP_DIR)alerta-osm-cache`
    en macOS (TMPDIR cambia por sesión), o `<tmp>/alerta-osm-cache`."""
    env = os.environ.get("ALERTA_OSM_CACHE")
    if env:
        return Path(env)
    if sys.platform == "darwin":
        try:
            base = subprocess.run(
                ["getconf", "DARWIN_USER_TEMP_DIR"], capture_output=True, text=True, check=True, timeout=5
            ).stdout.strip()
            if base:
                return Path(base) / "alerta-osm-cache"
        except (OSError, subprocess.SubprocessError):
            pass
    return Path(tempfile.gettempdir()) / "alerta-osm-cache"


def _date(s: str) -> date:
    return date.fromisoformat(s)


def _bbox(s: str) -> tuple[float, float, float, float]:
    parts = [float(v) for v in s.split(",")]
    if len(parts) != 4:
        raise argparse.ArgumentTypeError("bbox: oeste,sur,este,norte")
    return tuple(parts)  # type: ignore[return-value]


def build_parser(today: date | None = None) -> argparse.ArgumentParser:
    today = today or date.today()
    dry_start, dry_end = events.default_dry_season(today)
    p = argparse.ArgumentParser(
        prog="alerta-analysis",
        description="Teledetección de Alerta Cruceña: Sentinel-2 construido/impermeable y Sentinel-1 agua "
        "nueva tras lluvia, en COG (EPSG:3857), PMTiles raster y metadatos JSON.",
    )
    sub = p.add_subparsers(dest="command", required=True)

    def common(sp):
        sp.add_argument("--out", type=Path, default=DEFAULT_OUT, help=f"carpeta de salida (por defecto {DEFAULT_OUT})")
        sp.add_argument("--bbox", type=_bbox, default=SANTA_CRUZ_BBOX, help="oeste,sur,este,norte en WGS84")
        sp.add_argument(
            "--resolution",
            type=float,
            default=ANALYSIS_RESOLUTION_M,
            help=f"metros por píxel de la cuadrícula UTM 20S (por defecto {ANALYSIS_RESOLUTION_M:g})",
        )
        sp.add_argument("--min-zoom", type=int, default=MIN_ZOOM)
        sp.add_argument(
            "--max-zoom",
            type=int,
            default=None,
            help="por defecto, el primer zoom cuyo píxel es <= --resolution (20 m -> 12)",
        )
        sp.add_argument("--no-pmtiles", action="store_true", help="solo COG y metadatos")
        sp.add_argument("--workers", type=int, default=4, help="escenas leídas en paralelo")
        sp.add_argument(
            "--scene-timeout",
            type=float,
            default=SCENE_TIMEOUT_S,
            help=f"segundos de pared por escena antes de descartarla (por defecto {SCENE_TIMEOUT_S})",
        )

    def s2_args(sp):
        sp.add_argument("--s2-source", choices=sorted(S2_SOURCES), default="planetary-computer")
        sp.add_argument("--s2-start", type=_date, default=dry_start, help=f"por defecto {dry_start}")
        sp.add_argument("--s2-end", type=_date, default=dry_end, help=f"por defecto {dry_end}")
        sp.add_argument("--max-cloud", type=float, default=20.0, help="nubosidad máxima por escena (%%)")
        sp.add_argument("--max-scenes", type=int, default=S2_MAX_SCENES)
        sp.add_argument("--ndbi-min", type=float, default=0.0)
        sp.add_argument("--ndvi-max", type=float, default=0.25)
        sp.add_argument("--mndwi-max", type=float, default=0.0)

    def s1_args(sp):
        sp.add_argument("--s1-source", choices=sorted(S1_SOURCES), default="planetary-computer")
        sp.add_argument("--s1-start", type=_date, default=today - timedelta(days=120))
        sp.add_argument("--s1-end", type=_date, default=today)
        ev = sp.add_argument_group(
            "evento (obligatorio para la capa publicable alerta-s1-agua-nueva; no hay par por defecto)"
        )
        ev.add_argument("--evento-fecha", type=_date, help="fecha AAAA-MM-DD de la lluvia o anegamiento documentado")
        ev.add_argument(
            "--evento-fuente",
            help="fuente que documenta el evento (registro del protocolo §9.1, reporte o nota, con su fecha)",
        )
        ev.add_argument("--pre-date", type=_date, help="fecha de la escena anterior al evento")
        ev.add_argument("--post-date", type=_date, help="fecha de la escena posterior al evento")
        sp.add_argument(
            "--tecnica",
            action="store_true",
            help=f"corrida técnica para desarrollo, NO publicable: sin evento, en <out>/{events.TECNICA_DIR}/ como "
            "alerta-s1-agua-nueva-tecnica; el par sale de --pre-date/--post-date, de la lluvia de Open-Meteo o "
            "del par más reciente",
        )
        sp.add_argument(
            "--min-post-rain", type=float, default=10.0, help="solo --tecnica: mm en 24 h antes de la posterior"
        )
        sp.add_argument(
            "--max-pre-rain", type=float, default=1.0, help="solo --tecnica: mm en 24 h antes de la anterior"
        )
        sp.add_argument("--speckle-window", type=int, default=5)
        sp.add_argument("--min-drop-db", type=float, default=3.0)
        sp.add_argument("--max-plausible-db", type=float, default=-15.0)
        sp.add_argument("--fallback-db", type=float, default=-18.0)

    for name, help_ in (
        ("s2", "Sentinel-2 construido/impermeable"),
        ("s1", "Sentinel-1 agua nueva"),
        ("all", "ambas capas"),
    ):
        sp = sub.add_parser(name, help=help_)
        common(sp)
        if name in ("s2", "all"):
            s2_args(sp)
        if name in ("s1", "all"):
            s1_args(sp)
    sp = sub.add_parser("poblacion", help="población WorldPop 100 m por hexágono H3 res. 9 (PT-30)")
    sp.add_argument("--out", type=Path, default=DEFAULT_OUT)
    sp.add_argument("--bbox", type=_bbox, default=SANTA_CRUZ_BBOX, help="oeste,sur,este,norte en WGS84")
    sp.add_argument(
        "--worldpop-year", type=int, default=WORLDPOP_DEFAULT_YEAR, choices=range(2015, 2031), metavar="2015..2030"
    )
    sp.add_argument("--subpixel", type=int, default=3, help="subpíxeles por lado al asignar a celdas (por defecto 3)")
    sp.add_argument("--no-kontur", action="store_true", help="sin el control cruzado con Kontur Population")

    cache = osm_cache_dir()
    sp = sub.add_parser("susceptibilidad", help="susceptibilidad a anegamiento por tramo, AHP (PT-33)")
    sp.add_argument("--out", type=Path, default=DEFAULT_OUT)
    sp.add_argument("--bbox", type=_bbox, default=SANTA_CRUZ_BBOX, help="oeste,sur,este,norte en WGS84")
    sp.add_argument(
        "--graph", type=Path, default=cache / "santa-cruz.graph", help=f"por defecto {cache}/santa-cruz.graph"
    )
    sp.add_argument(
        "--pbf", type=Path, default=cache / "bolivia-latest.osm.pbf", help="el mismo extracto con que se armó el grafo"
    )
    sp.add_argument(
        "--s2-classes",
        type=Path,
        default=None,
        help="COG de clases de alerta-s2-construido (por defecto <out>/alerta-s2-construido-clases.tif; si no "
        "existe se calcula con `s2 --no-pmtiles`)",
    )
    sp.add_argument(
        "--dem-url",
        action="append",
        default=None,
        help="COG del DEM (repetible, una por tesela); por defecto, las teselas Copernicus GLO-30 que cubren --bbox "
        f"({COPERNICUS_DEM['url_template'].format(tile='S18_00_W064_00')}, …)",
    )
    sp.add_argument("--impervious-window-m", type=float, default=50.0)
    sp.add_argument("--tpi-radius-m", type=float, default=500.0)
    sp.add_argument("--sample-step-m", type=float, default=10.0)

    sp = sub.add_parser(
        "carga-sql",
        help="imprime el comando sqlcmd que carga hexagonos_poblacion o susceptibilidad_tramo (T25); no ejecuta nada",
    )
    sp.add_argument("carga", choices=("poblacion", "susceptibilidad"))
    sp.add_argument("--out", type=Path, default=DEFAULT_OUT, help="carpeta con el CSV y su JSON")
    sp.add_argument(
        "--ruta-csv",
        required=True,
        help="ruta del CSV vista por el motor de SQL Server (BULK INSERT lee del servidor)",
    )
    sp.add_argument("--servidor", default="tcp:HOST,1433", help="valor de sqlcmd -S (por defecto un marcador)")

    sub.add_parser("sources", help="fuentes, licencias y atribución")
    return p


def upload_instructions(out_dir: Path, layers) -> str:
    files = " ".join(f"{out_dir}/{name}.pmtiles {out_dir}/{name}.json" for name in layers)
    return "\n".join(
        [
            "Subida (D12) — la decide y ejecuta el equipo desde la máquina con la copia del mapa base;",
            "esta herramienta NO sube nada. Nunca usar --delete. DESTINO real: a verificar.",
            "  install -m 0644 " + files + " map-server/data/tiles/",
            "  map-server/scripts/upload-data.sh --dry-run usuario@servidor:/data/map-server/tiles/",
            "  map-server/scripts/upload-data.sh usuario@servidor:/data/map-server/tiles/",
            "URL resultante: https://maps.devhooh.com/tiles/<capa>.pmtiles (pmtiles:// en MapLibre).",
        ]
    )


def _summary(meta: dict) -> dict:
    return {
        "capa": meta["capa"],
        "estado": meta["estado"],
        "archivos": meta["salida"]["archivos"],
        "duracion_s": meta.get("duracion_s"),
    }


def _log(m: str) -> None:
    print(m, file=sys.stderr, flush=True)


def _run_susceptibilidad(args) -> int:
    from .susceptibilidad import Options, run_susceptibilidad

    s2_classes = args.s2_classes or args.out / "alerta-s2-construido-clases.tif"
    for path, what in ((args.graph, "archivo de grafo (alerta-build)"), (args.pbf, "extracto .osm.pbf")):
        if not path.exists():
            _log(f"Falta el {what}: {path}. Ver engine/alerta-build/README.md o usar ALERTA_OSM_CACHE.")
            return 2
    if not s2_classes.exists():
        from .pipeline import CommonOptions, S2Options, run_s2

        _log(f"No existe {s2_classes}: se calcula Sentinel-2 acotado (s2 --no-pmtiles).")
        start, end = events.default_dry_season(date.today())
        run_s2(
            CommonOptions(s2_classes.parent, args.bbox, pmtiles=False),
            S2Options(S2_SOURCES["planetary-computer"], start, end),
            log=_log,
        )
    meta = run_susceptibilidad(
        Options(
            args.out,
            args.bbox,
            args.graph,
            args.pbf,
            s2_classes,
            args.dem_url,
            args.impervious_window_m,
            args.tpi_radius_m,
            args.sample_step_m,
        ),
        log=_log,
    )
    keys = ("capa", "version_modelo", "resultado", "validacion", "archivos", "tiempos", "duracion_s")
    summary = {k: meta[k] for k in keys}
    summary["ahp"] = {k: meta["ahp"][k] for k in ("pesos", "razon_consistencia_cr")}
    summary["verificacion_id_tramo"] = meta["red_vial"]["verificacion_id_tramo"]["coinciden_todos"]
    print(json.dumps(summary, ensure_ascii=False, indent=2, default=str))
    return 0


def main(argv=None) -> int:
    args = build_parser().parse_args(argv)
    if args.command == "sources":
        for kind, sources in (("Sentinel-2", S2_SOURCES), ("Sentinel-1", S1_SOURCES)):
            for s in sources.values():
                print(
                    f"[{kind}] {s.id}: {s.name}\n  STAC {s.stac_url} · {s.collection}\n  Licencia: {s.license}"
                    f"\n  Atribución: {s.attribution}\n  Cuenta: {'sí' if s.requires_account else 'no'} · "
                    f"Probada: {'sí' if s.tested else 'no'}{(chr(10) + '  ' + s.notes) if s.notes else ''}"
                )
        for kind, s in (("Población", WORLDPOP), ("Población (control)", KONTUR), ("DEM", COPERNICUS_DEM)):
            print(f"[{kind}] {s['id']}: {s['name']}\n  Licencia: {s['license']}\n  Atribución: {s['attribution']}")
        print(f"[Red vial y drenaje] {OSM_LICENSE['source']}\n  Licencia: {OSM_LICENSE['license']}")
        return 0
    if args.command == "poblacion":
        from .poblacion import run_poblacion

        meta = run_poblacion(args.out, args.bbox, args.worldpop_year, args.subpixel, not args.no_kontur, log=_log)
        print(
            json.dumps(
                {k: meta[k] for k in ("capa", "resultado", "comparacion_kontur", "archivos", "duracion_s")},
                ensure_ascii=False,
                indent=2,
                default=str,
            )
        )
        return 0
    if args.command == "susceptibilidad":
        return _run_susceptibilidad(args)
    if args.command == "carga-sql":
        from . import carga_sql

        try:
            print(carga_sql.linea(carga_sql.comando(args.carga, args.out, args.ruta_csv, args.servidor)))
        except carga_sql.CargaError as e:
            _log(str(e))
            return 2
        _log("Agregar usuario y contraseña (-U/-P) o autenticación integrada; la carga la ejecuta el equipo.")
        return 0

    if args.command in ("s1", "all"):
        try:  # antes de cualquier descarga: sin evento documentado ni --tecnica no corre nada
            events.check_s1_request(args.tecnica, args.evento_fecha, args.evento_fuente, args.pre_date, args.post_date)
        except events.EventoError as e:
            _log(str(e))
            return 2

    from .pipeline import CommonOptions, S1Options, S2Options, run_s1, run_s2

    t0 = time.monotonic()
    lat = (args.bbox[1] + args.bbox[3]) / 2.0
    max_zoom = args.max_zoom if args.max_zoom is not None else max_zoom_for_resolution(args.resolution, lat, TILE_SIZE)
    opts = CommonOptions(
        args.out,
        args.bbox,
        args.min_zoom,
        max_zoom,
        not args.no_pmtiles,
        args.workers,
        args.resolution,
        args.scene_timeout,
    )
    done = []
    if args.command in ("s2", "all"):
        s2 = S2Options(
            S2_SOURCES[args.s2_source],
            args.s2_start,
            args.s2_end,
            args.max_cloud,
            args.max_scenes,
            ndbi_min=args.ndbi_min,
            ndvi_max=args.ndvi_max,
            mndwi_max=args.mndwi_max,
        )
        done.append(run_s2(opts, s2, log=lambda m: print(m, file=sys.stderr)))
    if args.command in ("s1", "all"):
        s1 = S1Options(
            S1_SOURCES[args.s1_source],
            args.s1_start,
            args.s1_end,
            tecnica=args.tecnica,
            pre_date=args.pre_date,
            post_date=args.post_date,
            min_post_rain_mm=args.min_post_rain,
            max_pre_rain_mm=args.max_pre_rain,
            speckle_window=args.speckle_window,
            min_drop_db=args.min_drop_db,
            max_plausible_db=args.max_plausible_db,
            fallback_db=args.fallback_db,
            evento_fecha=args.evento_fecha,
            evento_fuente=args.evento_fuente,
        )
        done.append(run_s1(opts, s1, log=lambda m: print(m, file=sys.stderr)))
    print(json.dumps([_summary(m) for m in done], ensure_ascii=False, indent=2))
    print(f"Tiempo total: {time.monotonic() - t0:.1f} s", file=sys.stderr)
    if any(m["capa"] not in LAYERS for m in done):
        print(events.MSG_TECNICA.format(dir=opts.out_dir / events.TECNICA_DIR), file=sys.stderr)
    publicables = [m["capa"] for m in done if m["capa"] in LAYERS]  # nunca la corrida técnica
    if opts.pmtiles and publicables:
        print(upload_instructions(opts.out_dir, publicables), file=sys.stderr)
    from . import pipeline

    if pipeline.ABANDONED["count"]:
        # Python espera a los hilos de lectura al salir; uno colgado en GDAL retendría el proceso
        # después de escribir todas las salidas. Ya está todo en disco: salir sin esperarlos.
        print(f"Saliendo sin esperar {pipeline.ABANDONED['count']} lectura(s) abandonada(s).", file=sys.stderr)
        sys.stdout.flush()
        sys.stderr.flush()
        os._exit(0)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
