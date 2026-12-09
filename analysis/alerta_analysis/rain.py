"""Lluvia horaria de Open-Meteo (reanálisis) para elegir el par Sentinel-1."""

from __future__ import annotations

from datetime import UTC, date, datetime

import requests

from .config import OPEN_METEO


def fetch_hourly(lat: float, lon: float, start: date, end: date) -> tuple[list[tuple[datetime, float]], dict]:
    params = {
        "latitude": f"{lat:.4f}",
        "longitude": f"{lon:.4f}",
        "start_date": start.isoformat(),
        "end_date": end.isoformat(),
        "hourly": "precipitation",
        "timezone": "GMT",
    }
    r = requests.get(OPEN_METEO["url"], params=params, timeout=60)
    r.raise_for_status()
    d = r.json()
    # Las horas sin dato (el reanálisis llega con días de demora) se descartan, no se toman como 0 mm.
    hourly = [
        (datetime.fromisoformat(t).replace(tzinfo=UTC), float(p))
        for t, p in zip(d["hourly"]["time"], d["hourly"]["precipitation"], strict=True)
        if p is not None
    ]
    info = {
        "fuente": OPEN_METEO["name"],
        "url": r.url,
        "licencia": OPEN_METEO["license"],
        "atribucion": OPEN_METEO["attribution"],
        "celda_devuelta": {"lat": d.get("latitude"), "lon": d.get("longitude"), "elevacion_m": d.get("elevation")},
        "modelo": "por defecto del archivo de Open-Meteo (best_match); modelo exacto a verificar",
        "nota": "Reanálisis de celda gruesa, no pluviómetro: indica lluvia regional, no anegamiento puntual.",
    }
    return hourly, info
