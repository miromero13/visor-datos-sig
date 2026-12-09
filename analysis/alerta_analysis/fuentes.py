"""Descarga acotada de archivos de fuentes abiertas a una caché local con SHA-256."""

from __future__ import annotations

import hashlib
import json
import time
from pathlib import Path

import requests

HTTP_TIMEOUT = (20, 90)  # conexión, lectura (s)
MAX_BYTES = 200 * 1024 * 1024
MAX_SECONDS = 300


def sha256_file(path: Path) -> str:
    h = hashlib.sha256()
    with open(path, "rb") as f:
        for chunk in iter(lambda: f.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()


def download(url: str, dest_dir: Path, log=print, max_bytes: int = MAX_BYTES, max_seconds: float = MAX_SECONDS) -> dict:
    """Descarga `url` a `dest_dir/<nombre>` si no está; devuelve ruta, bytes, SHA-256 y encabezados HTTP.

    Cada fuente va en su propia carpeta. Se descarga a `.part` y se renombra al terminar; se corta si pasa
    `max_bytes` o `max_seconds` para no dejar la corrida colgada.
    """
    dest_dir.mkdir(parents=True, exist_ok=True)
    name = url.rstrip("/").rsplit("/", 1)[-1]
    path = dest_dir / name
    side = path.with_name(path.name + ".fuente.json")  # encabezados HTTP de la descarga original
    info = {"url": url, "archivo": str(path)}
    if path.exists():
        log(f"En caché: {path}")
        if side.exists():
            info.update({k: v for k, v in json.loads(side.read_text()).items() if k.startswith(("http_", "descarg"))})
    else:
        t0 = time.monotonic()
        tmp = path.with_suffix(path.suffix + ".part")
        with requests.get(url, stream=True, timeout=HTTP_TIMEOUT) as r:
            r.raise_for_status()
            info["http_last_modified"] = r.headers.get("Last-Modified")
            info["http_etag"] = r.headers.get("ETag")
            got = 0
            with open(tmp, "wb") as f:
                for chunk in r.iter_content(1 << 20):
                    got += len(chunk)
                    if got > max_bytes:
                        raise RuntimeError(f"{url}: más de {max_bytes} bytes; descarga cortada")
                    if time.monotonic() - t0 > max_seconds:
                        raise RuntimeError(f"{url}: más de {max_seconds} s; descarga cortada")
                    f.write(chunk)
        tmp.replace(path)
        info["descarga_s"] = round(time.monotonic() - t0, 1)
        info["descargado_utc"] = time.strftime("%Y-%m-%dT%H:%M:%SZ", time.gmtime())
        side.write_text(json.dumps(info, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
        log(f"Descargado {name}: {got} bytes en {info['descarga_s']} s")
    info["bytes"] = path.stat().st_size
    info["sha256"] = sha256_file(path)
    return info


def head(url: str) -> dict:
    """Encabezados de una fuente remota leída por rangos (fecha y ETag para el sidecar)."""
    try:
        r = requests.head(url, timeout=HTTP_TIMEOUT, allow_redirects=True)
        return {
            "http_status": r.status_code,
            "http_last_modified": r.headers.get("Last-Modified"),
            "http_etag": r.headers.get("ETag"),
            "bytes": int(r.headers["Content-Length"]) if "Content-Length" in r.headers else None,
        }
    except requests.RequestException as e:  # el sidecar lo informa; la lectura por rangos decide
        return {"error": f"{type(e).__name__}: {e}"}
