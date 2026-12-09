//! Subcomando `alerta-build servicios` (T25, plan E9.1): hospitales
//! (`amenity=hospital`) y cuarteles de bomberos (`amenity=fire_station`) reales de
//! OpenStreetMap dentro del área, con la fecha de la instantánea como `FechaFuente`.
//!
//! Usa exactamente la extracción de servicios de la importación del grafo
//! ([`crate::import`]): nodos, vías cerradas y multipolígonos (centroide de área), con
//! el mismo recorte. Escribe un GeoJSON (vista previa y registro de la corrida) y,
//! con `--load-db`, reemplaza en `dbo.Servicios` las filas `Hospital` y `Bomberos`
//! con su `Fuente` y `FechaFuente` (columnas de `ScriptDatabase/18_Analisis.sql`).
//! Clínicas y comisarías siguen las carga la importación del grafo; la accesibilidad
//! no las usa.

use std::collections::BTreeMap;
use std::path::{Path, PathBuf};
use std::time::Instant;

use clap::Parser;
use serde_json::{Value, json};

use crate::cli::{EXIT_ERROR, EXIT_OK, write_atomic};
use crate::db::{self, CONNECTION_ENV};
use crate::time::{SnapshotDate, format_unix};
use crate::{BBox, Config, Service, ServiceKind, hex, import, read_snapshot};

/// Tipos de servicio de la accesibilidad (plan E9.1).
pub const KINDS: [ServiceKind; 2] = [ServiceKind::Hospital, ServiceKind::Bomberos];

/// Extrae hospitales y bomberos del `.osm.pbf` (E9.1) y opcionalmente los carga en
/// `dbo.Servicios`.
#[derive(Debug, Parser)]
#[command(name = "alerta-build servicios", version, about, long_about = None)]
pub struct ServiciosArgs {
    /// Extracto `.osm.pbf` (el mismo de la red vial).
    #[arg(long, value_name = "PBF")]
    pub input: PathBuf,
    /// GeoJSON a escribir (vista previa y registro de la corrida).
    #[arg(long, value_name = "GEOJSON")]
    pub output: PathBuf,
    /// Rectángulo de recorte `sur,oeste,norte,este` en grados.
    #[arg(long, value_name = "S,O,N,E", default_value_t = BBox::default(), allow_hyphen_values = true)]
    pub bbox: BBox,
    /// Fecha de la instantánea si el `.pbf` no trae `osmosis_replication_timestamp`.
    #[arg(long, value_name = "FECHA")]
    pub snapshot_date: Option<SnapshotDate>,
    /// Carga en `dbo.Servicios` (variable de entorno `ALERTA_BUILD_SQLSERVER`).
    #[arg(long)]
    pub load_db: bool,
    /// Nombre del extracto en la fuente (por defecto `Geofabrik <nombre del pbf>`).
    #[arg(long, value_name = "TEXTO")]
    pub source_name: Option<String>,
}

/// Texto de `Servicios.Fuente` para un extracto.
pub fn source_text(source_name: &str) -> String {
    format!("© colaboradores de OpenStreetMap (ODbL), {source_name}")
}

/// Hospitales y bomberos en el orden de la importación (tipo de elemento e ID OSM).
pub fn emergency_services(services: &[Service]) -> Vec<&Service> {
    services
        .iter()
        .filter(|s| KINDS.contains(&s.kind))
        .collect()
}

fn feature(s: &Service, fecha: &str) -> Value {
    json!({
        "type": "Feature",
        "geometry": { "type": "Point", "coordinates": [s.coord.lon_deg(), s.coord.lat_deg()] },
        "properties": {
            "tipo": s.kind.as_str(),
            "nombre": s.name,
            "osmTipo": s.osm_type.letter(),
            "osmId": s.osm_id,
            "fechaFuente": fecha,
        }
    })
}

/// Ejecuta el subcomando y devuelve el código de salida.
pub fn run(args: ServiciosArgs) -> i32 {
    match run_inner(&args) {
        Ok(code) => code,
        Err(e) => {
            eprintln!("alerta-build servicios: error: {e}");
            EXIT_ERROR
        }
    }
}

fn run_inner(args: &ServiciosArgs) -> Result<i32, Box<dyn std::error::Error>> {
    let started = Instant::now();
    let conn = if args.load_db {
        match std::env::var(CONNECTION_ENV) {
            Ok(v) if !v.trim().is_empty() => Some(v),
            _ => {
                return Err(format!(
                    "--load-db necesita la cadena de conexión en la variable de entorno {CONNECTION_ENV}"
                )
                .into());
            }
        }
    } else {
        None
    };
    let snapshot = match (read_snapshot(&args.input)?, args.snapshot_date) {
        (Some(t), _) => t,
        (None, Some(d)) => d.unix(),
        (None, None) => {
            return Err(format!(
                "el .osm.pbf no trae osmosis_replication_timestamp: indicar la fecha de \
                 publicación de Geofabrik con --snapshot-date ({})",
                args.input.display()
            )
            .into());
        }
    };
    let imported = import(
        &args.input,
        &Config {
            bbox: args.bbox,
            ..Config::default()
        },
    )?;
    let services = emergency_services(&imported.network.services);
    let input_name = file_name(&args.input);
    let source_name = args
        .source_name
        .clone()
        .unwrap_or_else(|| format!("Geofabrik {input_name}"));
    let fuente = source_text(&source_name);
    let fecha = format_unix(snapshot);
    let mut conteo: BTreeMap<&str, usize> = KINDS.iter().map(|k| (k.as_str(), 0)).collect();
    for s in &services {
        *conteo.entry(s.kind.as_str()).or_default() += 1;
    }
    let [south, west, north, east] = args.bbox.degrees();
    let doc = json!({
        "type": "FeatureCollection",
        "fuente": fuente,
        "fechaFuente": fecha,
        "sha256Pbf": hex(&imported.source.sha256),
        "bbox": [west, south, east, north],
        "conteo": conteo,
        "features": services.iter().map(|s| feature(s, &fecha)).collect::<Vec<_>>(),
    });

    if let Some(conn) = conn {
        let t = Instant::now();
        let n = db::load_services(&conn, &services, &fuente, snapshot)?;
        println!(
            "alerta-build servicios: SQL Server cargado: {n} filas Hospital/Bomberos en dbo.Servicios \
             ({:.1} s)",
            t.elapsed().as_secs_f64()
        );
    }
    write_atomic(&args.output, &serde_json::to_vec_pretty(&doc)?)?;
    println!(
        "alerta-build servicios: Hospital={} Bomberos={} instantánea={fecha} fuente=\"{fuente}\" ({:.1} s)",
        conteo["Hospital"],
        conteo["Bomberos"],
        started.elapsed().as_secs_f64()
    );
    Ok(EXIT_OK)
}

fn file_name(p: &Path) -> String {
    p.file_name()
        .map(|s| s.to_string_lossy().into_owned())
        .unwrap_or_default()
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::OsmType;
    use alerta_core::Coord;

    #[test]
    fn only_hospitals_and_fire_stations() {
        let mk = |kind, id| Service {
            osm_type: OsmType::Node,
            osm_id: id,
            kind,
            name: None,
            coord: Coord::new(0, 0),
        };
        let all = [
            mk(ServiceKind::Hospital, 1),
            mk(ServiceKind::Clinica, 2),
            mk(ServiceKind::Bomberos, 3),
            mk(ServiceKind::Policia, 4),
        ];
        let ids: Vec<i64> = emergency_services(&all).iter().map(|s| s.osm_id).collect();
        assert_eq!(ids, [1, 3]);
        assert_eq!(
            source_text("Geofabrik bolivia-latest.osm.pbf"),
            "© colaboradores de OpenStreetMap (ODbL), Geofabrik bolivia-latest.osm.pbf"
        );
    }
}
