"""Selección de escenas: par Sentinel-1 anterior/posterior y temporada seca para Sentinel-2."""

from __future__ import annotations

from collections.abc import Sequence
from dataclasses import dataclass
from datetime import date, datetime, timedelta

LABEL_DEMO = "demostración técnica de la cadena, no evento validado"
LABEL_RAIN_CANDIDATE = "evento candidato por lluvia de reanálisis (Open-Meteo); no validado con reportes ni en campo"
LABEL_USER_DATES = "fechas indicadas por el equipo; evento no validado con reportes ni en campo"


def run_status(mode: str) -> str:
    """Estado publicado de la capa Sentinel-1.

    Solo un par que el equipo justifica (`--event dates`, con registro del protocolo §9.1) sale como
    evento. La lluvia de reanálisis sola no alcanza: en `auto` se publica como demostración técnica y
    el par candidato por lluvia queda descrito aparte (`LABEL_RAIN_CANDIDATE`) en los metadatos.
    """
    return LABEL_USER_DATES if mode == "dates" else LABEL_DEMO


@dataclass(frozen=True)
class SarScene:
    scene_id: str
    acquired: datetime
    orbit_state: str
    relative_orbit: int

    @property
    def geometry_key(self) -> tuple[str, int]:
        """Misma órbita relativa y sentido = misma geometría de adquisición, comparable."""
        return (self.orbit_state, self.relative_orbit)


@dataclass(frozen=True)
class EventSelection:
    pre: SarScene
    post: SarScene
    pre_rain_24h_mm: float
    post_rain_24h_mm: float
    post_rain_72h_mm: float


def _window(at: datetime, hours: int) -> tuple[datetime, datetime]:
    """Horas completas antes de la adquisición: [hora(at) − hours, hora(at)).

    Cada valor horario cubre la hora que empieza en su marca; la hora en curso al momento de la
    escena se excluye porque parte de esa lluvia cae después.
    """
    end = at.replace(minute=0, second=0, microsecond=0)
    return end - timedelta(hours=hours), end


def accumulated_rain(hourly: Sequence[tuple[datetime, float]], at: datetime, hours: int) -> float:
    """Lluvia acumulada (mm) en las `hours` horas completas anteriores a `at`."""
    start, end = _window(at, hours)
    return round(sum((mm or 0.0) for t, mm in hourly if start <= t < end), 1)


def rain_covered(hourly: Sequence[tuple[datetime, float]], at: datetime, hours: int) -> bool:
    """True si hay dato para cada una de las `hours` horas completas anteriores a `at`."""
    start, end = _window(at, hours)
    return sum(1 for t, mm in hourly if mm is not None and start <= t < end) >= hours


def _previous_same_geometry(scenes: Sequence[SarScene], post: SarScene) -> list[SarScene]:
    prev = [s for s in scenes if s.geometry_key == post.geometry_key and s.acquired < post.acquired]
    return sorted(prev, key=lambda s: s.acquired, reverse=True)


def select_rain_event(
    scenes: Sequence[SarScene],
    hourly: Sequence[tuple[datetime, float]],
    min_post_mm: float,
    max_pre_mm: float,
) -> EventSelection | None:
    """Escena posterior con más lluvia en 24 h (>= min_post_mm) y la anterior seca más cercana.

    Solo considera escenas con lluvia horaria completa en las 24 h previas: una hora sin dato
    no se toma como hora seca.
    """
    covered = [s for s in scenes if rain_covered(hourly, s.acquired, 24)]
    ranked = sorted(covered, key=lambda s: accumulated_rain(hourly, s.acquired, 24), reverse=True)
    for post in ranked:
        post24 = accumulated_rain(hourly, post.acquired, 24)
        if post24 < min_post_mm:
            return None
        for pre in _previous_same_geometry(covered, post):
            pre24 = accumulated_rain(hourly, pre.acquired, 24)
            if pre24 <= max_pre_mm:
                return EventSelection(pre, post, pre24, post24, accumulated_rain(hourly, post.acquired, 72))
    return None


def latest_pair(scenes: Sequence[SarScene]) -> tuple[SarScene, SarScene] | None:
    """Las dos escenas más recientes con la misma geometría de adquisición."""
    for post in sorted(scenes, key=lambda s: s.acquired, reverse=True):
        prev = _previous_same_geometry(scenes, post)
        if prev:
            return prev[0], post
    return None


def default_dry_season(today: date) -> tuple[date, date]:
    """Último período junio–septiembre completo (temporada seca: menos nubes en Santa Cruz)."""
    year = today.year if today > date(today.year, 9, 30) else today.year - 1
    return date(year, 6, 1), date(year, 9, 30)
