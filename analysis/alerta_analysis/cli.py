"""CLI: alerta-analysis {s2,s1,all,sources}."""

from __future__ import annotations

import argparse
import json
import os
import sys
import time
from datetime import date, timedelta
from pathlib import Path

from . import events
from .config import (
    ANALYSIS_RESOLUTION_M,
    MIN_ZOOM,
    S1_SOURCES,
    S2_MAX_SCENES,
    S2_SOURCES,
    SANTA_CRUZ_BBOX,
    SCENE_TIMEOUT_S,
    TILE_SIZE,
)
from .outputs import max_zoom_for_resolution

DEFAULT_OUT = Path(__file__).resolve().parents[1] / "out"
LAYERS = ("alerta-s2-construido", "alerta-s1-agua-nueva")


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
        sp.add_argument(
            "--event",
            choices=("auto", "dates", "demo"),
            default="auto",
            help="auto: par elegido por lluvia de Open-Meteo (si no hay, el par más reciente, rotulado como "
            "demostración); dates: --pre-date y --post-date; demo: par más reciente",
        )
        sp.add_argument("--pre-date", type=_date)
        sp.add_argument("--post-date", type=_date)
        sp.add_argument("--min-post-rain", type=float, default=10.0, help="mm en 24 h antes de la posterior")
        sp.add_argument("--max-pre-rain", type=float, default=1.0, help="mm en 24 h antes de la anterior")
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
        return 0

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
            args.event,
            args.pre_date,
            args.post_date,
            args.min_post_rain,
            args.max_pre_rain,
            args.speckle_window,
            args.min_drop_db,
            args.max_plausible_db,
            args.fallback_db,
        )
        done.append(run_s1(opts, s1, log=lambda m: print(m, file=sys.stderr)))
    print(json.dumps([_summary(m) for m in done], ensure_ascii=False, indent=2))
    print(f"Tiempo total: {time.monotonic() - t0:.1f} s", file=sys.stderr)
    if opts.pmtiles:
        print(upload_instructions(opts.out_dir, [m["capa"] for m in done]), file=sys.stderr)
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
