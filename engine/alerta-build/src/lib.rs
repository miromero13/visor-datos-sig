//! `alerta-build`: importador de la red vial de Alerta Cruceña (PT-55).
//!
//! Lee el extracto `.osm.pbf` de Geofabrik (el mismo de OSRM), lo recorta al área
//! configurada y aplica el contrato de la red vial
//! (`docs/fair/etapa-0/contrato-red-vial.md`):
//!
//! - [`tags`]: qué vías son transitables, sentido, velocidad, puente/túnel y capa
//!   (secciones 2 a 4).
//! - [`osm`]: lectura del `.pbf`, recorte y partición de vías en nodos compartidos
//!   (sección 3), servicios de emergencia y red de drenaje.
//! - [`Network::to_graph`]: archivo de grafo v1 con `alerta-core` (sección 5).
//! - [`servicios`]: subcomando `servicios` (hospitales y bomberos de E9.1 con su
//!   fecha de instantánea, carga en `dbo.Servicios`).
//! - [`manifest`]: resumen JSON de la corrida; [`time`]: fechas de instantánea y
//!   comparación con OSRM (P7, V42); [`db`]: carga en SQL Server.

pub mod bbox;
pub mod cli;
pub mod db;
pub mod manifest;
pub mod osm;
mod places;
pub mod servicios;
pub mod tags;
pub mod time;

use std::fmt;
use std::io::{self, Read};
use std::path::Path;

use alerta_core::{BuildError, Coord, Direction, Graph, GraphBuilder, GraphMeta};
use sha2::{Digest, Sha256};

pub use bbox::BBox;
pub use osm::{import, read_snapshot};
pub use tags::SpeedTable;

/// Multiplicador del ID de vía OSM en `IdTramo` e `IdDrenaje`:
/// `id = OsmWayId × 10 000 + índice de la parte`. Una vía OSM tiene como máximo
/// 2000 nodos, así que el índice siempre cabe.
pub const PART_ID_FACTOR: i64 = 10_000;

/// Configuración de la importación.
#[derive(Clone, Debug, Default)]
pub struct Config {
    /// Área de recorte (contrato, sección 1).
    pub bbox: BBox,
    /// Velocidades por defecto por clase de vía (contrato, sección 4).
    pub speeds: SpeedTable,
}

/// Error de importación.
#[derive(Debug)]
pub enum Error {
    /// Error de E/S.
    Io(io::Error),
    /// Error del lector PBF.
    Pbf(String),
    /// El archivo no cumple una condición del importador.
    Invalid(String),
}

impl fmt::Display for Error {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        match self {
            Self::Io(e) => write!(f, "E/S: {e}"),
            Self::Pbf(e) => write!(f, "lectura del .osm.pbf: {e}"),
            Self::Invalid(e) => write!(f, "{e}"),
        }
    }
}

impl std::error::Error for Error {}

impl From<io::Error> for Error {
    fn from(e: io::Error) -> Self {
        Self::Io(e)
    }
}

impl From<osmpbf::Error> for Error {
    fn from(e: osmpbf::Error) -> Self {
        Self::Pbf(e.to_string())
    }
}

/// Datos del archivo de origen.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct SourceInfo {
    /// SHA-256 del `.osm.pbf`.
    pub sha256: [u8; 32],
    /// Tamaño en bytes.
    pub size_bytes: u64,
    /// `osmosis_replication_timestamp` del encabezado, si existe.
    pub snapshot_unix: Option<i64>,
}

/// Resultado de la importación.
#[derive(Clone, Debug)]
pub struct Import {
    /// Datos del archivo de origen.
    pub source: SourceInfo,
    /// Red vial, servicios y drenaje dentro del área.
    pub network: Network,
}

impl Import {
    /// Metadatos del archivo de grafo para la fecha de instantánea `snapshot_unix`.
    pub fn graph_meta(&self, snapshot_unix: i64) -> GraphMeta {
        GraphMeta {
            osm_snapshot_unix: snapshot_unix,
            source_sha256: self.source.sha256,
            engine_version: alerta_core::ENGINE_VERSION.to_owned(),
        }
    }
}

/// Nodo del grafo (`RedVialNodos`).
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Node {
    /// ID de nodo OSM (`IdNodo`).
    pub id: i64,
    /// Coordenada.
    pub coord: Coord,
}

/// Tramo vial (`RedVialTramos`).
///
/// Un tramo de sentido único se guarda siempre en su sentido de circulación:
/// `oneway=-1` se normaliza invirtiendo origen, destino y geometría.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct Segment {
    /// `IdTramo` = `OsmWayId × 10 000 + parte`.
    pub id: i64,
    /// ID de la vía OSM.
    pub way_id: i64,
    /// Nodo de origen (`IdNodoOrigen`).
    pub from: i64,
    /// Nodo de destino (`IdNodoDestino`).
    pub to: i64,
    /// Valor de `highway` (`Clase`).
    pub class: String,
    /// `true` si solo se recorre de `from` a `to` (`SentidoUnico`).
    pub oneway: bool,
    /// `name`.
    pub name: Option<String>,
    /// Longitud en cm (UTM 20S).
    pub length_cm: u32,
    /// Velocidad en km/h (`maxspeed` o la de la clase).
    pub speed_kmh: u32,
    /// Tiempo de recorrido en ms.
    pub cost_ms: u32,
    /// `bridge` distinto de `no`.
    pub bridge: bool,
    /// `tunnel` distinto de `no`.
    pub tunnel: bool,
    /// `layer` entero; 0 por defecto.
    pub layer: i32,
    /// Geometría completa de `from` a `to`, extremos incluidos.
    pub geometry: Vec<Coord>,
}

/// Tipo de elemento OSM.
#[derive(Clone, Copy, Debug, PartialEq, Eq, PartialOrd, Ord, Hash)]
pub enum OsmType {
    /// Nodo.
    Node,
    /// Vía.
    Way,
    /// Relación.
    Relation,
}

impl OsmType {
    /// Letra usada en `Servicios.OsmTipo`.
    pub fn letter(self) -> &'static str {
        match self {
            Self::Node => "N",
            Self::Way => "W",
            Self::Relation => "R",
        }
    }
}

/// Tipo de servicio de emergencia (`Servicios.Tipo`).
#[derive(Clone, Copy, Debug, PartialEq, Eq, PartialOrd, Ord, Hash)]
pub enum ServiceKind {
    /// `amenity=hospital`.
    Hospital,
    /// `amenity=clinic`.
    Clinica,
    /// `amenity=fire_station`.
    Bomberos,
    /// `amenity=police`.
    Policia,
}

impl ServiceKind {
    /// Valor de `amenity` → tipo.
    pub fn from_amenity(v: &str) -> Option<Self> {
        Some(match v {
            "hospital" => Self::Hospital,
            "clinic" => Self::Clinica,
            "fire_station" => Self::Bomberos,
            "police" => Self::Policia,
            _ => return None,
        })
    }

    /// Valor guardado en `Servicios.Tipo`.
    pub fn as_str(self) -> &'static str {
        match self {
            Self::Hospital => "Hospital",
            Self::Clinica => "Clinica",
            Self::Bomberos => "Bomberos",
            Self::Policia => "Policia",
        }
    }
}

/// Servicio de emergencia (`Servicios`).
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct Service {
    /// Tipo de elemento OSM.
    pub osm_type: OsmType,
    /// ID OSM.
    pub osm_id: i64,
    /// Tipo de servicio.
    pub kind: ServiceKind,
    /// `name`.
    pub name: Option<String>,
    /// Punto (el centroide si es un polígono).
    pub coord: Coord,
}

/// Tipo de cauce de drenaje (`RedDrenaje.Tipo`).
#[derive(Clone, Copy, Debug, PartialEq, Eq, PartialOrd, Ord, Hash)]
pub enum DrainKind {
    /// `waterway=canal`.
    Canal,
    /// `waterway=drain`.
    Drenaje,
    /// `waterway=ditch`.
    Zanja,
}

impl DrainKind {
    /// Valor de `waterway` → tipo.
    pub fn from_waterway(v: &str) -> Option<Self> {
        Some(match v {
            "canal" => Self::Canal,
            "drain" => Self::Drenaje,
            "ditch" => Self::Zanja,
            _ => return None,
        })
    }

    /// Valor guardado en `RedDrenaje.Tipo`.
    pub fn as_str(self) -> &'static str {
        match self {
            Self::Canal => "Canal",
            Self::Drenaje => "Drenaje",
            Self::Zanja => "Zanja",
        }
    }
}

/// Cauce de drenaje (`RedDrenaje`), una parte continua dentro del área.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct Drain {
    /// `IdDrenaje` = `OsmWayId × 10 000 + parte`.
    pub id: i64,
    /// ID de la vía OSM.
    pub way_id: i64,
    /// Tipo.
    pub kind: DrainKind,
    /// `name`.
    pub name: Option<String>,
    /// Geometría.
    pub geometry: Vec<Coord>,
}

/// Red importada, en orden determinista (nodos por ID, tramos por `IdTramo`,
/// servicios por tipo e ID OSM, drenaje por `IdDrenaje`).
#[derive(Clone, Debug, Default, PartialEq, Eq)]
pub struct Network {
    /// Nodos del grafo.
    pub nodes: Vec<Node>,
    /// Tramos.
    pub segments: Vec<Segment>,
    /// Servicios de emergencia.
    pub services: Vec<Service>,
    /// Red de drenaje.
    pub drains: Vec<Drain>,
    /// Vías transitables que aportaron al menos un tramo.
    pub drivable_ways: usize,
}

impl Network {
    /// Construye el grafo de `alerta-core`.
    pub fn to_graph(&self, meta: GraphMeta) -> Result<Graph, BuildError> {
        let mut b = GraphBuilder::new(meta);
        for n in &self.nodes {
            b.add_node(n.id, n.coord);
        }
        for s in &self.segments {
            let inner = &s.geometry[1..s.geometry.len() - 1];
            let dir = if s.oneway {
                Direction::Forward
            } else {
                Direction::Both
            };
            b.add_segment(s.id, s.from, s.to, dir, s.cost_ms, s.length_cm, inner);
        }
        b.build()
    }

    /// Cantidad de puntos intermedios de geometría por sentido.
    pub fn intermediate_points(&self) -> usize {
        self.segments
            .iter()
            .map(|s| s.geometry.len().saturating_sub(2))
            .sum()
    }
}

/// SHA-256 de un archivo, leído por bloques.
pub fn sha256_file(path: &Path) -> io::Result<[u8; 32]> {
    let mut f = std::fs::File::open(path)?;
    let mut h = Sha256::new();
    let mut buf = vec![0u8; 1 << 20];
    loop {
        let n = f.read(&mut buf)?;
        if n == 0 {
            break;
        }
        h.update(&buf[..n]);
    }
    Ok(h.finalize().into())
}

/// SHA-256 de un bloque de bytes.
pub fn sha256_bytes(bytes: &[u8]) -> [u8; 32] {
    Sha256::digest(bytes).into()
}

/// Hexadecimal en minúsculas.
pub fn hex(bytes: &[u8]) -> String {
    use std::fmt::Write;
    let mut s = String::with_capacity(bytes.len() * 2);
    for b in bytes {
        let _ = write!(s, "{b:02x}");
    }
    s
}
