"""Descarga acotada con caché: SHA-256, encabezados HTTP conservados y corte por tamaño."""

import hashlib

import pytest

from alerta_analysis import fuentes


class _Resp:
    def __init__(self, body: bytes):
        self.body = body
        self.headers = {"Last-Modified": "Sat, 02 Aug 2025 12:35:48 GMT", "ETag": '"abc"'}

    def __enter__(self):
        return self

    def __exit__(self, *a):
        return False

    def raise_for_status(self):
        pass

    def iter_content(self, n):
        for i in range(0, len(self.body), 4):
            yield self.body[i : i + 4]


def test_download_caches_file_and_keeps_http_headers(monkeypatch, tmp_path):
    calls = []
    monkeypatch.setattr(fuentes.requests, "get", lambda url, **kw: calls.append(url) or _Resp(b"0123456789"))
    url = "https://example.org/d/bol_pop.tif"
    first = fuentes.download(url, tmp_path / "wp", log=lambda m: None)
    assert first["sha256"] == hashlib.sha256(b"0123456789").hexdigest() and first["bytes"] == 10
    assert first["http_last_modified"] == "Sat, 02 Aug 2025 12:35:48 GMT"
    second = fuentes.download(url, tmp_path / "wp", log=lambda m: None)
    assert len(calls) == 1  # segunda vez desde la caché
    assert second["http_etag"] == '"abc"' and second["sha256"] == first["sha256"]


def test_download_stops_when_too_big(monkeypatch, tmp_path):
    monkeypatch.setattr(fuentes.requests, "get", lambda url, **kw: _Resp(b"x" * 64))
    with pytest.raises(RuntimeError, match="cortada"):
        fuentes.download("https://example.org/big.tif", tmp_path, log=lambda m: None, max_bytes=16)
    assert not (tmp_path / "big.tif").exists()
