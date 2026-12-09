"""Prueba de humo contra los catálogos STAC reales. Se omite sin red o con ALERTA_ANALYSIS_OFFLINE=1."""

import os
import socket

import pytest

from alerta_analysis.config import S1_SOURCES, S2_SOURCES, SANTA_CRUZ_BBOX
from alerta_analysis.stac import open_client

pytestmark = pytest.mark.network


def _online(host: str) -> bool:
    if os.environ.get("ALERTA_ANALYSIS_OFFLINE") == "1":
        return False
    try:
        socket.create_connection((host, 443), timeout=3).close()
        return True
    except OSError:
        return False


@pytest.mark.parametrize(
    ("source", "host"),
    [
        (S2_SOURCES["earth-search"], "earth-search.aws.element84.com"),
        (S1_SOURCES["planetary-computer"], "planetarycomputer.microsoft.com"),
    ],
    ids=["earth-search-s2", "planetary-computer-s1"],
)
def test_stac_catalog_returns_items_for_santa_cruz(source, host):
    if not _online(host):
        pytest.skip(f"sin red hacia {host}")
    client = open_client(source)
    items = list(client.search(collections=[source.collection], bbox=list(SANTA_CRUZ_BBOX), max_items=2).items())
    assert items, f"{source.collection} sin escenas para Santa Cruz"
    asset = items[0].assets[source.assets["vv" if "vv" in source.assets else "nir"]]
    assert asset.href.startswith("https://")
    if source.signer == "planetary-computer":
        assert "sig=" in asset.href  # URL firmada (SAS) sin cuenta
