//! Manifiesto JSON de una corrida de `alerta-build`.

use std::collections::BTreeMap;

use serde::Serialize;

/// Manifiesto (claves en camelCase).
#[derive(Clone, Debug, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct Manifest {
    /// `VersionFormato` del archivo de grafo.
    pub format_version: u32,
    /// Versión del motor grabada en el archivo.
    pub engine_version: String,
    /// Archivo de grafo.
    pub graph: GraphInfo,
    /// Archivo `.osm.pbf` de origen.
    pub source: SourceInfo,
    /// Rectángulo de recorte en grados.
    pub bbox: BBoxInfo,
    /// Conteos de la red importada.
    pub counts: Counts,
    /// Velocidades por defecto usadas (km/h).
    pub speeds: BTreeMap<String, u32>,
    /// Comparación con la fecha de OSRM, si se informó.
    pub osrm: Option<OsrmInfo>,
    /// Registros creados en SQL Server, si se cargó.
    pub database: Option<DatabaseInfo>,
    /// Segundos que tardó la importación y escritura (sin la carga en SQL Server).
    pub elapsed_seconds: f64,
}

/// Archivo de grafo.
#[derive(Clone, Debug, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct GraphInfo {
    /// Ruta escrita.
    pub path: String,
    /// Tamaño en bytes.
    pub bytes: u64,
    /// SHA-256 en hexadecimal.
    pub sha256: String,
    /// Nodos.
    pub nodes: u32,
    /// Aristas dirigidas.
    pub edges: u32,
    /// Puntos intermedios de geometría (todas las aristas).
    pub geometry_points: u64,
}

/// Archivo de origen.
#[derive(Clone, Debug, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct SourceInfo {
    /// Ruta leída.
    pub path: String,
    /// Tamaño en bytes.
    pub bytes: u64,
    /// SHA-256 en hexadecimal.
    pub sha256: String,
    /// Fecha de la instantánea (segundos Unix).
    pub snapshot_unix: i64,
    /// Fecha de la instantánea en UTC.
    pub snapshot_utc: String,
    /// `pbf-header` (`osmosis_replication_timestamp`) u `option` (`--snapshot-date`).
    pub snapshot_origin: &'static str,
}

/// Rectángulo.
#[derive(Clone, Copy, Debug, Serialize)]
pub struct BBoxInfo {
    /// Sur.
    pub south: f64,
    /// Oeste.
    pub west: f64,
    /// Norte.
    pub north: f64,
    /// Este.
    pub east: f64,
}

/// Conteos.
#[derive(Clone, Debug, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct Counts {
    /// Vías transitables que aportaron tramos.
    pub drivable_ways: usize,
    /// Tramos (`RedVialTramos`).
    pub segments: usize,
    /// Tramos de sentido único.
    pub oneway_segments: usize,
    /// Tramos de puente.
    pub bridge_segments: usize,
    /// Tramos de túnel.
    pub tunnel_segments: usize,
    /// Tramos de longitud cero (dos nodos OSM en el mismo lugar).
    pub zero_length_segments: usize,
    /// Nodos (`RedVialNodos`).
    pub nodes: usize,
    /// Servicios (`Servicios`).
    pub services: usize,
    /// Servicios por tipo.
    pub services_by_kind: BTreeMap<String, usize>,
    /// Cauces de drenaje (`RedDrenaje`).
    pub drains: usize,
    /// Cauces por tipo.
    pub drains_by_kind: BTreeMap<String, usize>,
    /// Longitud total de los tramos en km.
    pub total_length_km: f64,
}

/// Comparación con OSRM (P7, V42).
#[derive(Clone, Debug, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct OsrmInfo {
    /// Fecha informada con `--osrm-snapshot`, tal como se dio.
    pub snapshot: String,
    /// La misma fecha en segundos Unix.
    pub snapshot_unix: i64,
    /// Desfase `grafo − OSRM` en segundos.
    pub gap_seconds: i64,
    /// `true` si no hay desfase.
    #[serde(rename = "match")]
    pub matches: bool,
    /// `true` si se publicó con `--allow-mismatch`.
    pub allow_mismatch: bool,
}

/// Registros en SQL Server.
#[derive(Clone, Copy, Debug, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct DatabaseInfo {
    /// `InstantaneasOsm.IdInstantanea`.
    pub id_instantanea: i32,
    /// `ArchivosGrafo.IdArchivoGrafo` (vigente).
    pub id_archivo_grafo: i32,
}
