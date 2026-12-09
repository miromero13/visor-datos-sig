"""T36: la capa Sentinel-1 solo se produce para publicar con un evento real documentado (fecha y fuente).

Sin evento la CLI se niega (código 2) en vez de elegir un par de demostración; la corrida técnica pide
`--tecnica`, escribe aparte en `<out>/no-publicable/` y nunca aparece en las instrucciones de subida.
Las escenas y la lectura de rásteres son falsas (sin red): solo cambia el origen de los datos.
"""

import json
from datetime import UTC, date, datetime
from types import SimpleNamespace

import numpy as np
import pytest

from alerta_analysis import cli, events, outputs, pipeline, rain

BBOX = (-63.20, -17.80, -63.19, -17.79)  # ≈ 1 km: corrida chica
PRE = "S1X_PRE_20261022"
POST = "S1X_POST_20261028"
OTRA = "S1X_OTRA_20261016"
FUENTE = "Registro del protocolo §9.1 de la prueba"  # texto de prueba, no es una fuente real


def _item(sid, when):
    return SimpleNamespace(
        id=sid,
        datetime=when,
        bbox=[-63.3, -17.9, -63.0, -17.6],
        properties={"sat:orbit_state": "descending", "sat:relative_orbit": 10, "platform": "prueba"},
        assets={"vv": SimpleNamespace(href=f"falso://{sid}")},
    )


ITEMS = [
    _item(OTRA, datetime(2026, 10, 16, 9, 42, tzinfo=UTC)),
    _item(PRE, datetime(2026, 10, 22, 9, 42, tzinfo=UTC)),
    _item(POST, datetime(2026, 10, 28, 9, 42, tzinfo=UTC)),
]


@pytest.fixture
def sin_red(monkeypatch):
    """STAC, lectura y PMTiles falsos; registra las búsquedas."""
    busquedas = []

    class Client:
        def search(self, **kw):
            busquedas.append(kw)
            return SimpleNamespace(items=lambda: list(ITEMS))

    def read(href, grid, resampling, env):
        lin = np.full((grid.height, grid.width), 0.1, dtype=np.float32)  # −10 dB
        if href.endswith(POST):
            lin[: grid.height // 2, : grid.width // 2] = 0.003  # ≈ −25 dB: agua nueva
        return lin, None

    def pmtiles(rgba_tif, out, **kw):
        out.write_bytes(b"pmtiles de prueba")
        return out

    def lluvia(*a, **kw):
        raise AssertionError("la corrida no debe consultar Open-Meteo")

    monkeypatch.setattr(pipeline, "open_client", lambda source: Client())
    monkeypatch.setattr(pipeline, "gdal_env", lambda source: {})
    monkeypatch.setattr(pipeline, "read_into_grid", read)
    monkeypatch.setattr(outputs, "write_pmtiles", pmtiles)
    monkeypatch.setattr(rain, "fetch_hourly", lluvia)
    monkeypatch.setitem(pipeline.ABANDONED, "count", 0)
    return busquedas


def _args(out, *extra, command="s1"):
    return [command, "--out", str(out), "--bbox", ",".join(map(str, BBOX)), *extra]


DOCUMENTADO = (
    "--evento-fecha",
    "2026-10-27",
    "--evento-fuente",
    FUENTE,
    "--pre-date",
    "2026-10-22",
    "--post-date",
    "2026-10-28",
)


def _archivos(d):
    return sorted(str(p.relative_to(d)) for p in d.rglob("*") if p.is_file()) if d.exists() else []


# ------------------------------------------------------------------ sin evento: se niega


@pytest.mark.parametrize("command", ["s1", "all"])
def test_without_event_refuses_before_any_work(tmp_path, capsys, monkeypatch, command):
    def no_correr(*a, **kw):
        raise AssertionError("no debe correr ninguna cadena")

    monkeypatch.setattr(pipeline, "run_s1", no_correr)
    monkeypatch.setattr(pipeline, "run_s2", no_correr)
    out = tmp_path / "out"
    rc = cli.main(_args(out, command=command))
    cap = capsys.readouterr()
    assert rc == 2
    assert cap.out == ""
    assert cap.err == events.MSG_SIN_EVENTO + "\n"
    assert "evento real documentado" in cap.err and "--tecnica" in cap.err
    assert _archivos(out) == []


def test_removed_auto_and_demo_modes_are_rejected_by_the_parser(tmp_path, capsys):
    for mode in ("auto", "demo", "dates"):
        with pytest.raises(SystemExit) as e:
            cli.main(_args(tmp_path, "--event", mode))
        assert e.value.code == 2
    assert "--event" in capsys.readouterr().err


@pytest.mark.parametrize(
    ("extra", "faltan"),
    [
        (("--pre-date", "2026-10-22", "--post-date", "2026-10-28"), "--evento-fecha, --evento-fuente"),
        (("--evento-fecha", "2026-10-27", "--evento-fuente", "  "), "--evento-fuente, --pre-date, --post-date"),
        (("--evento-fecha", "2026-10-27", "--evento-fuente", FUENTE, "--pre-date", "2026-10-22"), "--post-date"),
    ],
)
def test_incomplete_event_refuses_naming_missing_options(tmp_path, capsys, sin_red, extra, faltan):
    out = tmp_path / "out"
    rc = cli.main(_args(out, *extra))
    cap = capsys.readouterr()
    assert rc == 2
    assert cap.out == ""
    assert cap.err == f"{events.MSG_EVENTO_INCOMPLETO}{faltan}.\n"
    assert sin_red == [] and _archivos(out) == []


@pytest.mark.parametrize(
    ("evento", "pre", "post"),
    [
        ("2026-10-20", "2026-10-22", "2026-10-28"),
        ("2026-10-29", "2026-10-22", "2026-10-28"),
        ("2026-10-25", "2026-10-28", "2026-10-22"),
    ],
)
def test_event_date_must_fall_within_the_pair(tmp_path, capsys, sin_red, evento, pre, post):
    out = tmp_path / "out"
    extra = ("--evento-fecha", evento, "--evento-fuente", FUENTE, "--pre-date", pre, "--post-date", post)
    rc = cli.main(_args(out, *extra))
    cap = capsys.readouterr()
    assert rc == 2
    assert cap.err == events.MSG_EVENTO_FUERA_DEL_PAR + "\n"
    assert sin_red == [] and _archivos(out) == []


def test_run_s1_without_event_refuses_before_searching(tmp_path, sin_red):
    opts = pipeline.CommonOptions(tmp_path, BBOX, pmtiles=False)
    s1 = pipeline.S1Options(cli.S1_SOURCES["planetary-computer"], date(2026, 7, 1), date(2026, 10, 30))
    with pytest.raises(events.EventoError) as e:
        pipeline.run_s1(opts, s1)
    assert str(e.value) == events.MSG_SIN_EVENTO
    assert sin_red == [] and _archivos(tmp_path) == []


def test_run_status_has_no_demo_label():
    assert events.run_status("documentado") == events.LABEL_EVENTO
    assert events.run_status("tecnica") == events.LABEL_TECNICA
    for mode in ("auto", "demo", "dates"):
        with pytest.raises(ValueError):
            events.run_status(mode)
    assert not hasattr(events, "LABEL_DEMO")


# ------------------------------------------------------------------ evento documentado: publica


def test_documented_event_produces_publishable_layer(tmp_path, capsys, sin_red):
    out = tmp_path / "out"
    rc = cli.main(_args(out, *DOCUMENTADO, "--s1-start", "2026-12-01", "--s1-end", "2026-12-05"))
    cap = capsys.readouterr()
    assert rc == 0
    assert _archivos(out) == [
        "alerta-s1-agua-nueva-clases.tif",
        "alerta-s1-agua-nueva-datos.tif",
        "alerta-s1-agua-nueva.json",
        "alerta-s1-agua-nueva.pmtiles",
        "tmp/alerta-s1-agua-nueva-rgba.tif",
    ]
    meta = json.loads((out / "alerta-s1-agua-nueva.json").read_text(encoding="utf-8"))
    assert meta["estado"] == events.LABEL_EVENTO
    assert meta["publicable"] is True
    assert meta["evento"] == {"fecha": "2026-10-27", "fuente": FUENTE}
    assert meta["seleccion_evento"]["modo"] == "documentado"
    assert (meta["escena_anterior"]["id"], meta["escena_posterior"]["id"]) == (PRE, POST)
    assert meta["procesamiento"]["estadisticas"]["agua_nueva_ha"] > 0
    # La búsqueda se amplía para incluir el par aunque --s1-start/--s1-end no lo cubran.
    assert sin_red[0]["datetime"] == "2026-10-22/2026-12-05"
    assert json.loads(cap.out)[0]["capa"] == "alerta-s1-agua-nueva"
    assert f"{out}/alerta-s1-agua-nueva.pmtiles {out}/alerta-s1-agua-nueva.json" in cap.err
    assert "install -m 0644" in cap.err


# ------------------------------------------------------------------ corrida técnica: aparte y sin subida


@pytest.mark.parametrize("fechas", [(), ("--pre-date", "2026-10-16", "--post-date", "2026-10-22")])
def test_tecnica_writes_only_to_separate_non_publishable_output(tmp_path, capsys, sin_red, monkeypatch, fechas):
    lluvias = []
    monkeypatch.setattr(rain, "fetch_hourly", lambda *a: lluvias.append(a) or ([], {"fuente": "prueba"}))
    out = tmp_path / "out"
    rc = cli.main(_args(out, "--tecnica", *fechas))
    cap = capsys.readouterr()
    assert rc == 0
    layer = "alerta-s1-agua-nueva-tecnica"
    assert _archivos(out) == [
        f"no-publicable/{layer}-clases.tif",
        f"no-publicable/{layer}-datos.tif",
        f"no-publicable/{layer}.json",
        f"no-publicable/{layer}.pmtiles",
        f"no-publicable/tmp/{layer}-rgba.tif",
    ]
    meta = json.loads((out / "no-publicable" / f"{layer}.json").read_text(encoding="utf-8"))
    assert meta["capa"] == layer
    assert meta["estado"] == events.LABEL_TECNICA
    assert meta["publicable"] is False
    assert meta["evento"] is None
    assert meta["seleccion_evento"]["modo"] == "tecnica"
    expected_pair = (OTRA, PRE) if fechas else (PRE, POST)
    assert (meta["escena_anterior"]["id"], meta["escena_posterior"]["id"]) == expected_pair
    assert len(lluvias) == (0 if fechas else 1)
    assert "install" not in cap.err and "upload-data" not in cap.err and "Subida" not in cap.err
    assert events.MSG_TECNICA.format(dir=out / "no-publicable") in cap.err


def test_all_tecnica_lists_only_the_s2_layer_for_upload(tmp_path, capsys, sin_red, monkeypatch):
    monkeypatch.setattr(rain, "fetch_hourly", lambda *a: ([], {"fuente": "prueba"}))
    s2_meta = {"capa": "alerta-s2-construido", "estado": "x", "salida": {"archivos": []}, "duracion_s": 0}
    monkeypatch.setattr(pipeline, "run_s2", lambda *a, **kw: s2_meta)
    out = tmp_path / "out"
    rc = cli.main(_args(out, "--tecnica", command="all"))
    cap = capsys.readouterr()
    assert rc == 0
    assert f"{out}/alerta-s2-construido.pmtiles {out}/alerta-s2-construido.json map-server" in cap.err
    assert "agua-nueva" not in cap.err.split("Subida", 1)[1]


def test_tecnica_rejects_event_documentation(tmp_path, capsys, sin_red):
    out = tmp_path / "out"
    rc = cli.main(_args(out, "--tecnica", "--evento-fecha", "2026-10-27", "--evento-fuente", FUENTE))
    cap = capsys.readouterr()
    assert rc == 2
    assert cap.err == events.MSG_TECNICA_CON_EVENTO + "\n"
    assert sin_red == [] and _archivos(out) == []
