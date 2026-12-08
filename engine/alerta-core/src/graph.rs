//! Grafo vial CSR (Compressed Sparse Row) y su constructor.
//!
//! - Los índices internos de nodo `0..n` siguen el orden creciente del ID de nodo
//!   OSM; ese orden es el desempate determinista del contrato.
//! - Cada arista es dirigida. Un tramo de doble sentido son dos aristas con el mismo
//!   `segment_id` (`IdTramo`) en sentidos opuestos ("gemelas").
//! - Cada arista guarda su geometría intermedia en su propio sentido de recorrido.

use std::collections::HashMap;
use std::fmt;
use std::ops::Range;

use crate::format::FormatError;
use crate::projection::Utm20S;
use crate::units::{Coord, distance};

/// Valor centinela para "sin arista".
pub const NO_EDGE: u32 = u32::MAX;

/// Longitud máxima en bytes de la versión del motor en el encabezado.
pub const ENGINE_VERSION_LEN: usize = 32;

/// Metadatos del archivo de grafo.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct GraphMeta {
    /// Fecha de la instantánea OSM en segundos Unix.
    pub osm_snapshot_unix: i64,
    /// SHA-256 del `.osm.pbf` de origen.
    pub source_sha256: [u8; 32],
    /// Versión del motor que escribió el archivo (UTF-8, hasta 32 bytes, sin NUL).
    pub engine_version: String,
}

impl Default for GraphMeta {
    fn default() -> Self {
        Self {
            osm_snapshot_unix: 0,
            source_sha256: [0; 32],
            engine_version: crate::ENGINE_VERSION.to_owned(),
        }
    }
}

/// Partes serializadas del grafo, en el orden del archivo.
#[derive(Clone, Debug, PartialEq, Eq, Default)]
pub(crate) struct RawGraph {
    pub meta: GraphMeta,
    pub node_osm_ids: Vec<i64>,
    pub node_coords: Vec<Coord>,
    pub offsets: Vec<u32>,
    pub targets: Vec<u32>,
    pub cost_ms: Vec<u32>,
    pub length_cm: Vec<u32>,
    pub segment_ids: Vec<i64>,
    pub geom_offsets: Vec<u32>,
    pub geom_points: Vec<Coord>,
}

/// Grafo vial validado, listo para rutear.
#[derive(Clone, Debug)]
pub struct Graph {
    pub(crate) raw: RawGraph,
    edge_sources: Vec<u32>,
    twins: Vec<u32>,
    node_xy: Vec<[f64; 2]>,
    /// (segment_id, arista) ordenado.
    segment_index: Vec<(i64, u32)>,
    /// Cota inferior de ms por metro de geometría sobre todas las aristas (para A*).
    min_ms_per_m: f64,
}

impl PartialEq for Graph {
    fn eq(&self, other: &Self) -> bool {
        self.raw == other.raw
    }
}

impl Graph {
    /// Valida las partes y calcula las estructuras derivadas (no serializadas).
    pub(crate) fn from_raw(raw: RawGraph) -> Result<Self, FormatError> {
        validate(&raw)?;
        let n = raw.node_osm_ids.len();
        let m = raw.targets.len();
        let mut edge_sources = vec![0u32; m];
        for u in 0..n {
            edge_sources[raw.offsets[u] as usize..raw.offsets[u + 1] as usize].fill(u as u32);
        }
        // Gemela: la primera arista (menor índice) v→u con el mismo IdTramo.
        let mut first_by_key: HashMap<(u32, u32, i64), u32> = HashMap::with_capacity(m);
        for e in 0..m {
            first_by_key
                .entry((edge_sources[e], raw.targets[e], raw.segment_ids[e]))
                .or_insert(e as u32);
        }
        let twins = (0..m)
            .map(|e| {
                let key = (raw.targets[e], edge_sources[e], raw.segment_ids[e]);
                match first_by_key.get(&key) {
                    Some(&t) if t as usize != e => t,
                    _ => NO_EDGE,
                }
            })
            .collect();
        let utm = Utm20S::new();
        let node_xy: Vec<[f64; 2]> = raw.node_coords.iter().map(|c| utm.forward(*c)).collect();
        let mut segment_index: Vec<(i64, u32)> = raw
            .segment_ids
            .iter()
            .enumerate()
            .map(|(e, s)| (*s, e as u32))
            .collect();
        segment_index.sort_unstable();
        let mut graph = Self {
            raw,
            edge_sources,
            twins,
            node_xy,
            segment_index,
            min_ms_per_m: 0.0,
        };
        let mut ratio = f64::INFINITY;
        for e in 0..m as u32 {
            let len_m = graph.edge_geometry_length_m(&utm, e);
            if len_m > 0.0 {
                ratio = ratio.min(f64::from(graph.raw.cost_ms[e as usize]) / len_m);
            }
        }
        graph.min_ms_per_m = if ratio.is_finite() { ratio } else { 0.0 };
        Ok(graph)
    }

    /// Metadatos del archivo.
    pub fn meta(&self) -> &GraphMeta {
        &self.raw.meta
    }

    /// Cantidad de nodos.
    pub fn node_count(&self) -> u32 {
        self.raw.node_osm_ids.len() as u32
    }

    /// Cantidad de aristas dirigidas.
    pub fn edge_count(&self) -> u32 {
        self.raw.targets.len() as u32
    }

    /// ID OSM del nodo con índice interno `node`.
    pub fn node_osm_id(&self, node: u32) -> i64 {
        self.raw.node_osm_ids[node as usize]
    }

    /// Índice interno del nodo OSM `osm_id`, si existe.
    pub fn node_index(&self, osm_id: i64) -> Option<u32> {
        self.raw
            .node_osm_ids
            .binary_search(&osm_id)
            .ok()
            .map(|i| i as u32)
    }

    /// Coordenada del nodo.
    pub fn node_coord(&self, node: u32) -> Coord {
        self.raw.node_coords[node as usize]
    }

    /// Coordenada proyectada (UTM 20S, metros) del nodo.
    pub fn node_xy(&self, node: u32) -> [f64; 2] {
        self.node_xy[node as usize]
    }

    /// Rango de aristas salientes del nodo.
    pub fn out_edges(&self, node: u32) -> Range<u32> {
        self.raw.offsets[node as usize]..self.raw.offsets[node as usize + 1]
    }

    /// Nodo de origen de la arista.
    pub fn edge_source(&self, edge: u32) -> u32 {
        self.edge_sources[edge as usize]
    }

    /// Nodo de destino de la arista.
    pub fn edge_target(&self, edge: u32) -> u32 {
        self.raw.targets[edge as usize]
    }

    /// Costo base en milisegundos.
    pub fn edge_cost_ms(&self, edge: u32) -> u32 {
        self.raw.cost_ms[edge as usize]
    }

    /// Longitud en centímetros.
    pub fn edge_length_cm(&self, edge: u32) -> u32 {
        self.raw.length_cm[edge as usize]
    }

    /// `IdTramo` de la arista.
    pub fn edge_segment_id(&self, edge: u32) -> i64 {
        self.raw.segment_ids[edge as usize]
    }

    /// Arista gemela (mismo tramo, sentido opuesto), si existe.
    pub fn edge_twin(&self, edge: u32) -> Option<u32> {
        let t = self.twins[edge as usize];
        (t != NO_EDGE).then_some(t)
    }

    /// Puntos intermedios de la geometría de la arista, en su sentido de recorrido.
    pub fn edge_intermediate_points(&self, edge: u32) -> &[Coord] {
        let a = self.raw.geom_offsets[edge as usize] as usize;
        let b = self.raw.geom_offsets[edge as usize + 1] as usize;
        &self.raw.geom_points[a..b]
    }

    /// Geometría completa de la arista: origen, puntos intermedios y destino.
    pub fn edge_polyline(&self, edge: u32) -> Vec<Coord> {
        let mut pts = Vec::with_capacity(self.edge_intermediate_points(edge).len() + 2);
        pts.push(self.node_coord(self.edge_source(edge)));
        pts.extend_from_slice(self.edge_intermediate_points(edge));
        pts.push(self.node_coord(self.edge_target(edge)));
        pts
    }

    /// Aristas con el `IdTramo` dado, en orden creciente de índice.
    pub fn edges_of_segment(&self, segment_id: i64) -> impl Iterator<Item = u32> + '_ {
        let start = self.segment_index.partition_point(|(s, _)| *s < segment_id);
        self.segment_index[start..]
            .iter()
            .take_while(move |(s, _)| *s == segment_id)
            .map(|(_, e)| *e)
    }

    /// Cota inferior de milisegundos por metro de geometría (heurística de A*).
    pub fn min_ms_per_m(&self) -> f64 {
        self.min_ms_per_m
    }

    pub(crate) fn edge_geometry_length_m(&self, utm: &Utm20S, edge: u32) -> f64 {
        let mut total = 0.0;
        let mut prev = self.node_xy(self.edge_source(edge));
        for p in self.edge_intermediate_points(edge) {
            let xy = utm.forward(*p);
            total += distance(prev, xy);
            prev = xy;
        }
        total + distance(prev, self.node_xy(self.edge_target(edge)))
    }
}

fn validate(raw: &RawGraph) -> Result<(), FormatError> {
    let n = raw.node_osm_ids.len();
    let m = raw.targets.len();
    let g = raw.geom_points.len();
    if n >= u32::MAX as usize || m >= u32::MAX as usize || g >= u32::MAX as usize {
        return Err(FormatError::TooLarge);
    }
    let ev = raw.meta.engine_version.as_bytes();
    if ev.len() > ENGINE_VERSION_LEN || ev.contains(&0) {
        return Err(FormatError::InvalidEngineVersion);
    }
    if raw.node_coords.len() != n
        || raw.offsets.len() != n + 1
        || raw.cost_ms.len() != m
        || raw.length_cm.len() != m
        || raw.segment_ids.len() != m
        || raw.geom_offsets.len() != m + 1
    {
        return Err(FormatError::InconsistentLengths);
    }
    for i in 1..n {
        if raw.node_osm_ids[i - 1] >= raw.node_osm_ids[i] {
            return Err(FormatError::NodeIdsNotIncreasing { index: i as u32 });
        }
    }
    if let Some(i) = raw.node_coords.iter().position(|c| !c.is_valid()) {
        return Err(FormatError::CoordinateOutOfRange { index: i as u32 });
    }
    check_offsets(&raw.offsets, m).map_err(|index| FormatError::BadOffsets { index })?;
    if let Some(e) = raw.targets.iter().position(|t| *t as usize >= n) {
        return Err(FormatError::TargetOutOfRange { edge: e as u32 });
    }
    check_offsets(&raw.geom_offsets, g)
        .map_err(|index| FormatError::BadGeometryOffsets { index })?;
    if let Some(i) = raw.geom_points.iter().position(|c| !c.is_valid()) {
        return Err(FormatError::GeometryOutOfRange { index: i as u32 });
    }
    Ok(())
}

/// Comprueba `offsets[0] == 0`, no decrecientes y último == `total`.
fn check_offsets(offsets: &[u32], total: usize) -> Result<(), u32> {
    if offsets.first() != Some(&0) {
        return Err(0);
    }
    for i in 1..offsets.len() {
        if offsets[i] < offsets[i - 1] {
            return Err(i as u32);
        }
    }
    if *offsets.last().unwrap_or(&0) as usize != total {
        return Err(offsets.len().saturating_sub(1) as u32);
    }
    Ok(())
}

/// Sentido de circulación de un tramo (contrato, sección 3).
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Direction {
    /// Doble sentido.
    Both,
    /// Solo origen→destino (`oneway=yes|true|1`, `junction=roundabout`).
    Forward,
    /// Solo destino→origen (`oneway=-1`).
    Backward,
}

/// Una arista dirigida a agregar al constructor.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct EdgeInput {
    /// ID OSM del nodo de origen.
    pub from_osm: i64,
    /// ID OSM del nodo de destino.
    pub to_osm: i64,
    /// Costo en milisegundos.
    pub cost_ms: u32,
    /// Longitud en centímetros.
    pub length_cm: u32,
    /// `IdTramo`.
    pub segment_id: i64,
    /// Puntos intermedios en el sentido origen→destino.
    pub geometry: Vec<Coord>,
}

/// Error al construir un grafo.
#[derive(Clone, Debug, PartialEq, Eq)]
pub enum BuildError {
    /// El mismo ID OSM se agregó dos veces.
    DuplicateNode(i64),
    /// Una arista referencia un nodo no agregado.
    UnknownNode(i64),
    /// Las partes resultantes no pasan la validación del formato.
    Invalid(FormatError),
}

impl fmt::Display for BuildError {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        match self {
            Self::DuplicateNode(id) => write!(f, "nodo OSM duplicado: {id}"),
            Self::UnknownNode(id) => write!(f, "arista con nodo OSM desconocido: {id}"),
            Self::Invalid(e) => write!(f, "grafo inválido: {e}"),
        }
    }
}

impl std::error::Error for BuildError {}

/// Construye un [`Graph`] a partir de nodos y aristas en cualquier orden.
///
/// El resultado es canónico: nodos ordenados por ID OSM; aristas ordenadas por
/// (origen, destino, `IdTramo`, costo, longitud) de forma estable. Dos constructores
/// con el mismo contenido producen el mismo archivo byte a byte.
#[derive(Clone, Debug, Default)]
pub struct GraphBuilder {
    meta: GraphMeta,
    nodes: Vec<(i64, Coord)>,
    edges: Vec<EdgeInput>,
}

impl GraphBuilder {
    /// Constructor vacío con los metadatos dados.
    pub fn new(meta: GraphMeta) -> Self {
        Self {
            meta,
            nodes: Vec::new(),
            edges: Vec::new(),
        }
    }

    /// Agrega un nodo.
    pub fn add_node(&mut self, osm_id: i64, coord: Coord) -> &mut Self {
        self.nodes.push((osm_id, coord));
        self
    }

    /// Agrega una arista dirigida.
    pub fn add_edge(&mut self, edge: EdgeInput) -> &mut Self {
        self.edges.push(edge);
        self
    }

    /// Agrega un tramo con su sentido: una arista (sentido único) o dos gemelas.
    /// `geometry` son los puntos intermedios en el sentido `from_osm → to_osm`.
    #[allow(clippy::too_many_arguments)]
    pub fn add_segment(
        &mut self,
        segment_id: i64,
        from_osm: i64,
        to_osm: i64,
        direction: Direction,
        cost_ms: u32,
        length_cm: u32,
        geometry: &[Coord],
    ) -> &mut Self {
        let forward = EdgeInput {
            from_osm,
            to_osm,
            cost_ms,
            length_cm,
            segment_id,
            geometry: geometry.to_vec(),
        };
        let backward = EdgeInput {
            from_osm: to_osm,
            to_osm: from_osm,
            cost_ms,
            length_cm,
            segment_id,
            geometry: geometry.iter().rev().copied().collect(),
        };
        match direction {
            Direction::Both => {
                self.edges.push(forward);
                self.edges.push(backward);
            }
            Direction::Forward => self.edges.push(forward),
            Direction::Backward => self.edges.push(backward),
        }
        self
    }

    /// Valida y construye el grafo.
    pub fn build(&self) -> Result<Graph, BuildError> {
        let mut nodes = self.nodes.clone();
        nodes.sort_by_key(|(id, _)| *id);
        if let Some(w) = nodes.windows(2).find(|w| w[0].0 == w[1].0) {
            return Err(BuildError::DuplicateNode(w[0].0));
        }
        let index = |osm: i64| {
            nodes
                .binary_search_by_key(&osm, |(id, _)| *id)
                .map(|i| i as u32)
                .map_err(|_| BuildError::UnknownNode(osm))
        };
        let mut edges = Vec::with_capacity(self.edges.len());
        for e in &self.edges {
            edges.push((index(e.from_osm)?, index(e.to_osm)?, e));
        }
        edges.sort_by_key(|(u, v, e)| (*u, *v, e.segment_id, e.cost_ms, e.length_cm));
        let n = nodes.len();
        let mut offsets = vec![0u32; n + 1];
        for (u, _, _) in &edges {
            offsets[*u as usize + 1] += 1;
        }
        for i in 0..n {
            offsets[i + 1] += offsets[i];
        }
        let mut geom_offsets = Vec::with_capacity(edges.len() + 1);
        let mut geom_points = Vec::new();
        geom_offsets.push(0u32);
        for (_, _, e) in &edges {
            geom_points.extend_from_slice(&e.geometry);
            geom_offsets.push(
                u32::try_from(geom_points.len())
                    .map_err(|_| BuildError::Invalid(FormatError::TooLarge))?,
            );
        }
        let raw = RawGraph {
            meta: self.meta.clone(),
            node_osm_ids: nodes.iter().map(|(id, _)| *id).collect(),
            node_coords: nodes.iter().map(|(_, c)| *c).collect(),
            offsets,
            targets: edges.iter().map(|(_, v, _)| *v).collect(),
            cost_ms: edges.iter().map(|(_, _, e)| e.cost_ms).collect(),
            length_cm: edges.iter().map(|(_, _, e)| e.length_cm).collect(),
            segment_ids: edges.iter().map(|(_, _, e)| e.segment_id).collect(),
            geom_offsets,
            geom_points,
        };
        Graph::from_raw(raw).map_err(BuildError::Invalid)
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn c(i: i32) -> Coord {
        Coord::new(-177_800_000 + i * 1000, -631_800_000)
    }

    #[test]
    fn nodes_are_indexed_by_ascending_osm_id() {
        let mut b = GraphBuilder::default();
        b.add_node(30, c(0)).add_node(10, c(1)).add_node(20, c(2));
        b.add_segment(7, 30, 10, Direction::Both, 5, 5, &[]);
        let g = b.build().unwrap();
        assert_eq!(
            (0..3).map(|i| g.node_osm_id(i)).collect::<Vec<_>>(),
            [10, 20, 30]
        );
        assert_eq!(g.node_index(30), Some(2));
        assert_eq!(g.node_index(31), None);
        assert_eq!(g.edge_count(), 2);
        assert_eq!(g.edge_twin(0), Some(1));
        assert_eq!(g.edge_twin(1), Some(0));
        assert_eq!(g.edges_of_segment(7).collect::<Vec<_>>(), [0, 1]);
        assert_eq!(g.edges_of_segment(8).count(), 0);
    }

    #[test]
    fn rejects_duplicate_and_unknown_nodes() {
        let mut b = GraphBuilder::default();
        b.add_node(1, c(0)).add_node(1, c(1));
        assert_eq!(b.build(), Err(BuildError::DuplicateNode(1)));
        let mut b = GraphBuilder::default();
        b.add_node(1, c(0));
        b.add_segment(1, 1, 2, Direction::Forward, 1, 1, &[]);
        assert_eq!(b.build(), Err(BuildError::UnknownNode(2)));
        let mut b = GraphBuilder::default();
        b.add_node(1, Coord::new(900_000_001, 0));
        assert_eq!(
            b.build(),
            Err(BuildError::Invalid(FormatError::CoordinateOutOfRange {
                index: 0
            }))
        );
    }

    #[test]
    fn backward_segment_reverses_geometry() {
        let mut b = GraphBuilder::default();
        b.add_node(1, c(0)).add_node(2, c(4));
        b.add_segment(9, 1, 2, Direction::Backward, 3, 3, &[c(1), c(2)]);
        let g = b.build().unwrap();
        assert_eq!(g.edge_count(), 1);
        assert_eq!(g.edge_source(0), 1);
        assert_eq!(g.edge_intermediate_points(0), &[c(2), c(1)]);
        assert_eq!(g.edge_twin(0), None);
    }
}
