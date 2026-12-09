"""Comando de carga en SQL Server de las salidas de la Etapa 9 (T25).

Arma, desde el JSON de cada salida, la línea `sqlcmd` que ejecuta `analysis/sql/<carga>.sql` con sus
variables (ruta del CSV en el servidor, SHA-256 del `.pbf`, fecha y fuente del modelo). No ejecuta nada:
la carga en producción la hace el equipo (host, usuario y ruta de carga: a verificar). Las tablas las crea
`ScriptDatabase/18_Analisis.sql`.
"""

from __future__ import annotations

import csv
import json
import shlex
from pathlib import Path

from . import poblacion

#: Columnas del CSV de susceptibilidad (`susceptibilidad.run_susceptibilidad`) = tabla de paso del script de carga.
COLUMNAS_SUSCEPTIBILIDAD = (
    "IdTramo",
    "Indice",
    "Clase",
    "VersionModelo",
    "FraccionImpermeable",
    "DistanciaDrenajeM",
    "TpiM",
    "CotaDsmM",
    "PuntajeImpermeabilidad",
    "PuntajeDrenaje",
    "PuntajeTopografia",
    "CriteriosFaltantes",
    "LongitudM",
)

CARGAS = {
    "poblacion": ("hexagonos_poblacion", "analysis/sql/hexagonos.sql", tuple(poblacion.CSV_COLUMNS)),
    "susceptibilidad": ("susceptibilidad_tramo", "analysis/sql/susceptibilidad_tramo.sql", COLUMNAS_SUSCEPTIBILIDAD),
}

#: Largo de `SusceptibilidadTramo.Fuente` (NVARCHAR(400)).
MAX_FUENTE = 400


class CargaError(Exception):
    """Falta una salida o no tiene la forma que espera el script de carga."""


def _tsql(texto: str) -> str:
    """Escapa comillas simples: el script usa la variable dentro de N'...'."""
    return texto.replace("'", "''")


def fuente_susceptibilidad(meta: dict) -> str:
    """Texto de `SusceptibilidadTramo.Fuente`: modelo, extracto OSM y fuentes satelitales."""
    instantanea = meta.get("red_vial", {}).get("instantanea_osm_utc", "fecha a verificar")
    texto = (
        f"Alerta Cruceña analysis/ {meta.get('version_modelo', 'modelo a verificar')}: © colaboradores de "
        f"OpenStreetMap (instantánea {instantanea}), Copernicus Sentinel-2 y Copernicus DEM GLO-30"
    )
    return texto[:MAX_FUENTE]


def comando(carga: str, out_dir: Path, ruta_csv_servidor: str, servidor: str = "tcp:HOST,1433") -> list[str]:
    """Argumentos de `sqlcmd` para la carga `poblacion` o `susceptibilidad` desde `out_dir`.

    `ruta_csv_servidor` es la ruta del CSV vista por el MOTOR de SQL Server (BULK INSERT lee del servidor).
    Usuario y contraseña quedan fuera: los agrega el equipo (`-U`/`-P` o autenticación integrada).
    """
    if carga not in CARGAS:
        raise CargaError(f"carga desconocida: {carga} (poblacion o susceptibilidad)")
    stem, script, columnas = CARGAS[carga]
    sidecar = out_dir / f"{stem}.json"
    csv_path = out_dir / f"{stem}.csv"
    for path in (sidecar, csv_path):
        if not path.exists():
            raise CargaError(f"Falta {path}: correr antes `python -m alerta_analysis {carga}`.")
    with open(csv_path, newline="", encoding="utf-8") as f:
        encabezado = next(csv.reader(f), [])
    if tuple(encabezado) != columnas:
        raise CargaError(f"{csv_path.name}: las columnas {encabezado} no son las del script de carga {list(columnas)}")
    meta = json.loads(sidecar.read_text(encoding="utf-8"))
    variables = [f"RutaCsv={ruta_csv_servidor}"]
    if carga == "susceptibilidad":
        suma = meta.get("red_vial", {}).get("pbf_sha256")
        fecha = meta.get("fecha_modelo")
        if not suma or not fecha:
            raise CargaError(f"{sidecar.name}: faltan red_vial.pbf_sha256 o fecha_modelo")
        variables += [f"SumaPbf={suma}", f"FechaModelo={fecha}", f"Fuente={_tsql(fuente_susceptibilidad(meta))}"]
    return ["sqlcmd", "-S", servidor, "-d", "VisorDatosSIG", "-C", "-v", *variables, "-i", script]


def linea(args: list[str]) -> str:
    """El comando listo para copiar en una terminal."""
    return " ".join(shlex.quote(a) for a in args)
