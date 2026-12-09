"""Carga en SQL Server (T25): comando sqlcmd armado desde el JSON de cada salida y scripts de carga.

La carga en producción la ejecuta el equipo; aquí solo se arma y se valida el comando.
"""

import json
import re
from pathlib import Path

import pytest

from alerta_analysis import carga_sql, cli, poblacion

SQL_DIR = Path(__file__).resolve().parents[1] / "sql"


def _sidecar_susceptibilidad(out: Path) -> None:
    out.mkdir(parents=True, exist_ok=True)
    (out / "susceptibilidad_tramo.csv").write_text(
        ",".join(carga_sql.COLUMNAS_SUSCEPTIBILIDAD) + "\r\n", encoding="utf-8"
    )
    (out / "susceptibilidad_tramo.json").write_text(
        json.dumps(
            {
                "version_modelo": "ahp-1",
                "fecha_modelo": "2026-12-09",
                "red_vial": {"pbf_sha256": "a" * 64, "instantanea_osm_utc": "2026-12-07T21:21:35Z"},
            }
        ),
        encoding="utf-8",
    )


def _sidecar_poblacion(out: Path) -> None:
    out.mkdir(parents=True, exist_ok=True)
    (out / "hexagonos_poblacion.csv").write_text(
        ",".join(f'"{c}"' for c in poblacion.CSV_COLUMNS) + "\r\n", encoding="utf-8"
    )
    (out / "hexagonos_poblacion.json").write_text(json.dumps({"tabla_destino": "dbo.Hexagonos"}), encoding="utf-8")


def test_susceptibility_command_carries_snapshot_source_and_model_date(tmp_path):
    _sidecar_susceptibilidad(tmp_path)
    args = carga_sql.comando("susceptibilidad", tmp_path, "/var/opt/mssql/carga/susceptibilidad_tramo.csv")
    assert args[0] == "sqlcmd"
    assert args[-2:] == ["-i", "analysis/sql/susceptibilidad_tramo.sql"]
    v = args[args.index("-v") + 1 : args.index("-i")]
    assert v[0] == "RutaCsv=/var/opt/mssql/carga/susceptibilidad_tramo.csv"
    assert v[1] == "SumaPbf=" + "a" * 64
    assert v[2] == "FechaModelo=2026-12-09"
    fuente = v[3].removeprefix("Fuente=")
    assert fuente == (
        "Alerta Cruceña analysis/ ahp-1: © colaboradores de OpenStreetMap (instantánea 2026-12-07T21:21:35Z), "
        "Copernicus Sentinel-2 y Copernicus DEM GLO-30"
    )
    assert len(fuente) <= 400
    # Nunca lleva credenciales: el usuario y la contraseña los pone el equipo.
    assert "-P" not in args and "-U" not in args


def test_population_command_only_needs_the_csv_path(tmp_path):
    _sidecar_poblacion(tmp_path)
    args = carga_sql.comando("poblacion", tmp_path, "/carga/hexagonos_poblacion.csv")
    assert args[args.index("-v") + 1 : args.index("-i")] == ["RutaCsv=/carga/hexagonos_poblacion.csv"]
    assert args[-1] == "analysis/sql/hexagonos.sql"


def test_quotes_in_the_source_are_escaped_for_tsql(tmp_path):
    _sidecar_susceptibilidad(tmp_path)
    meta = json.loads((tmp_path / "susceptibilidad_tramo.json").read_text())
    meta["version_modelo"] = "ahp-1'x"
    (tmp_path / "susceptibilidad_tramo.json").write_text(json.dumps(meta))
    args = carga_sql.comando("susceptibilidad", tmp_path, "/c.csv")
    assert "ahp-1''x" in next(a for a in args if a.startswith("Fuente="))


def test_missing_outputs_or_wrong_columns_are_reported(tmp_path):
    with pytest.raises(carga_sql.CargaError, match="susceptibilidad_tramo.json"):
        carga_sql.comando("susceptibilidad", tmp_path, "/c.csv")
    _sidecar_susceptibilidad(tmp_path)
    (tmp_path / "susceptibilidad_tramo.csv").write_text("IdTramo,Indice\r\n", encoding="utf-8")
    with pytest.raises(carga_sql.CargaError, match="columnas"):
        carga_sql.comando("susceptibilidad", tmp_path, "/c.csv")


def test_cli_prints_the_command_and_never_runs_it(tmp_path, capsys):
    _sidecar_susceptibilidad(tmp_path)
    assert cli.main(["carga-sql", "susceptibilidad", "--out", str(tmp_path), "--ruta-csv", "/c.csv"]) == 0
    out = capsys.readouterr().out
    assert out.startswith("sqlcmd -S ")
    assert "-v RutaCsv=/c.csv" in out
    assert "'Fuente=Alerta Cruceña analysis/ ahp-1:" in out
    assert cli.main(["carga-sql", "poblacion", "--out", str(tmp_path / "nada"), "--ruta-csv", "/c.csv"]) == 2
    assert "hexagonos_poblacion.json" in capsys.readouterr().err


def _columnas_tabla_carga(sql: str, tabla: str) -> list[str]:
    body = re.search(rf"CREATE TABLE {re.escape(tabla)} \((.*?)\n\);", sql, re.S).group(1)
    return [line.strip().split()[0] for line in body.strip().splitlines()]


def test_sql_loaders_need_script_18_and_match_the_csv_columns():
    for nombre, tabla, columnas in (
        ("hexagonos.sql", "#HexagonosCarga", list(poblacion.CSV_COLUMNS)),
        ("susceptibilidad_tramo.sql", "#SusceptibilidadCarga", list(carga_sql.COLUMNAS_SUSCEPTIBILIDAD)),
    ):
        sql = (SQL_DIR / nombre).read_text(encoding="utf-8")
        assert "CREATE TABLE dbo." not in sql, "las tablas las crea ScriptDatabase/18_Analisis.sql"
        assert "18_Analisis.sql" in sql
        assert re.search(r"IF OBJECT_ID\(N'dbo\.\w+', N'U'\) IS NULL\s+THROW", sql)
        assert _columnas_tabla_carga(sql, tabla) == columnas
    sus = (SQL_DIR / "susceptibilidad_tramo.sql").read_text(encoding="utf-8")
    assert "N'$(Fuente)'" in sus and "'$(FechaModelo)'" in sus
    assert re.search(r"INSERT dbo\.SusceptibilidadTramo \([^)]*\bFuente, FechaModelo\)", sus)
