"""Selección de escenas: par Sentinel-1 anterior/posterior y temporada seca para Sentinel-2."""

from __future__ import annotations

from collections.abc import Sequence
from dataclasses import dataclass
from datetime import date, datetime, timedelta

LABEL_EVENTO = "evento documentado por el equipo (fecha y fuente en `evento`); no validado en campo"
LABEL_TECNICA = "corrida técnica de la cadena, NO publicable: no corresponde a un evento documentado"
LABEL_RAIN_CANDIDATE = "evento candidato por lluvia de reanálisis (Open-Meteo); no validado con reportes ni en campo"

MODES = ("documentado", "tecnica")
TECNICA_DIR = "no-publicable"
TECNICA_SUFFIX = "-tecnica"

MSG_SIN_EVENTO = (
    "Sentinel-1: no se elige ningún par por defecto. Para producir la capa alerta-s1-agua-nueva hace falta un "
    'evento real documentado: --evento-fecha AAAA-MM-DD --evento-fuente "<registro, reporte o nota con su fecha>" '
    "--pre-date AAAA-MM-DD --post-date AAAA-MM-DD (protocolo §9.1). Para probar la cadena sin publicar, usá "
    f"--tecnica (salida aparte en <out>/{TECNICA_DIR}/)."
)
MSG_EVENTO_INCOMPLETO = "Sentinel-1: evento incompleto; faltan "
MSG_EVENTO_FUERA_DEL_PAR = (
    "Sentinel-1: las fechas no son coherentes: --pre-date tiene que ser anterior a --post-date y "
    "--evento-fecha tiene que caer entre las dos (inclusive)."
)
MSG_TECNICA_CON_EVENTO = (
    "Sentinel-1: --tecnica no acepta --evento-fecha ni --evento-fuente: una corrida técnica no documenta un evento."
)
MSG_TECNICA_FECHAS = "Sentinel-1: con --tecnica, --pre-date y --post-date van juntas o ninguna."
MSG_TECNICA = "Corrida técnica: la salida en {dir} NO es publicable y no va al servidor de mapas."


class EventoError(ValueError):
    """La corrida Sentinel-1 no tiene un evento documentado válido (ni pidió la corrida técnica)."""


def check_s1_request(
    tecnica: bool,
    evento_fecha: date | None,
    evento_fuente: str | None,
    pre_date: date | None,
    post_date: date | None,
) -> str:
    """Valida el pedido antes de cualquier búsqueda y devuelve el modo (`documentado` o `tecnica`).

    No hay modo por defecto: sin `tecnica`, la capa publicable exige un evento real con fecha y fuente, y
    el par de escenas que lo rodea. La lluvia de reanálisis sola nunca alcanza para publicar.
    """
    fuente = (evento_fuente or "").strip()
    if tecnica:
        if evento_fecha is not None or fuente:
            raise EventoError(MSG_TECNICA_CON_EVENTO)
        if (pre_date is None) != (post_date is None):
            raise EventoError(MSG_TECNICA_FECHAS)
        if pre_date and post_date and pre_date >= post_date:
            raise EventoError(MSG_EVENTO_FUERA_DEL_PAR)
        return "tecnica"
    given = {
        "--evento-fecha": evento_fecha,
        "--evento-fuente": fuente or None,
        "--pre-date": pre_date,
        "--post-date": post_date,
    }
    if all(v is None for v in given.values()):
        raise EventoError(MSG_SIN_EVENTO)
    missing = [k for k, v in given.items() if v is None]
    if missing:
        raise EventoError(f"{MSG_EVENTO_INCOMPLETO}{', '.join(missing)}.")
    if not (pre_date < post_date and pre_date <= evento_fecha <= post_date):
        raise EventoError(MSG_EVENTO_FUERA_DEL_PAR)
    return "documentado"


def run_status(mode: str) -> str:
    """Estado publicado de la capa Sentinel-1: evento documentado o corrida técnica no publicable."""
    if mode == "documentado":
        return LABEL_EVENTO
    if mode == "tecnica":
        return LABEL_TECNICA
    raise ValueError(f"modo Sentinel-1 desconocido: {mode!r} (válidos: {', '.join(MODES)})")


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
