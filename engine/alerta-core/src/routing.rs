//! Dijkstra y A* sobre costos enteros en milisegundos.
//!
//! # Determinismo
//!
//! - La cola de prioridad ordena por (clave, índice interno de nodo): ante claves
//!   iguales sale primero el nodo de menor índice (índices = orden de ID OSM).
//! - Si dos caminos llegan a un nodo abierto con el mismo costo, se conserva el que
//!   entra por la arista de menor índice. Como las aristas están ordenadas por nodo
//!   de origen, eso equivale a "gana el predecesor de menor índice interno".
//! - No hay aritmética de coma flotante en los costos; A* solo usa coma flotante
//!   (con `libm`) en la heurística, que no cambia el costo óptimo.
//!
//! # A*
//!
//! `h(v) = max(0, ⌊r′ · d(v, destino)⌋ − S)`, con `d` la distancia euclidiana en UTM
//! 20S, `r′ = r · (1 − 10⁻⁹)` y `r` = mín(costo / longitud geométrica) sobre todas las
//! aristas del grafo. Las penalizaciones solo suben costos (factor ≥ 1000) y los
//! bloqueos quitan aristas, así que `r` sigue siendo cota inferior. `S` es el mayor
//! costo base de las aristas del tramo destino: compensa que el destino esté en
//! medio de un tramo. La heurística es admisible y la búsqueda reabre nodos si
//! encuentra un costo menor, así que el costo devuelto es siempre el mismo que el
//! de Dijkstra. Ante empates de costo, el camino puede diferir del de Dijkstra.

use std::cmp::Reverse;
use std::collections::BinaryHeap;
use std::fmt;

use crate::graph::{Graph, NO_EDGE};
use crate::restrictions::ActiveRestrictions;
use crate::snap::Snap;
use crate::units::distance;

/// Algoritmo de búsqueda.
#[derive(Clone, Copy, Debug, PartialEq, Eq, Hash)]
pub enum Algorithm {
    /// Dijkstra.
    Dijkstra,
    /// A* con heurística euclidiana admisible.
    AStar,
}

/// Error de ruteo.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum RouteError {
    /// No existe camino con las restricciones vigentes.
    SinRuta,
    /// Índice de nodo fuera de rango.
    NodeOutOfRange(u32),
    /// Índice de arista fuera de rango (ajuste hecho sobre otro grafo).
    EdgeOutOfRange(u32),
}

impl fmt::Display for RouteError {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        match self {
            Self::SinRuta => write!(f, "SinRuta"),
            Self::NodeOutOfRange(n) => write!(f, "nodo fuera de rango: {n}"),
            Self::EdgeOutOfRange(e) => write!(f, "arista fuera de rango: {e}"),
        }
    }
}

impl std::error::Error for RouteError {}

/// Parte de una arista recorrida para llegar desde o hasta un punto ajustado.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct AccessLeg {
    /// Arista parcialmente recorrida.
    pub edge: u32,
    /// `IdTramo` de la arista.
    pub segment_id: i64,
    /// Longitud recorrida en cm.
    pub length_cm: u32,
    /// Costo de la parte recorrida en ms (`⌈costo_efectivo × parte / longitud⌉`).
    pub cost_ms: u64,
}

/// Ruta encontrada.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct Route {
    /// Nodos del grafo recorridos, en orden (índices internos). Vacío si origen y
    /// destino están sobre la misma arista y se va directo.
    pub nodes: Vec<u32>,
    /// Aristas completas recorridas, en orden.
    pub edges: Vec<u32>,
    /// Tramo de acceso desde el punto de origen ajustado (o el tramo directo).
    pub start: Option<AccessLeg>,
    /// Tramo de acceso hasta el punto de destino ajustado.
    pub end: Option<AccessLeg>,
    /// Costo total en ms, incluidos los tramos de acceso.
    pub cost_ms: u64,
    /// Longitud total en cm, incluidos los tramos de acceso.
    pub length_cm: u64,
}

impl Route {
    /// IDs OSM de los nodos recorridos.
    pub fn node_osm_ids(&self, graph: &Graph) -> Vec<i64> {
        self.nodes.iter().map(|n| graph.node_osm_id(*n)).collect()
    }

    /// `IdTramo` de cada pieza en orden: acceso inicial, aristas y acceso final.
    pub fn segment_ids(&self, graph: &Graph) -> Vec<i64> {
        self.start
            .iter()
            .map(|l| l.segment_id)
            .chain(self.edges.iter().map(|e| graph.edge_segment_id(*e)))
            .chain(self.end.iter().map(|l| l.segment_id))
            .collect()
    }
}

pub(crate) struct Heuristic {
    target: [f64; 2],
    ratio: f64,
    slack: u64,
}

impl Heuristic {
    fn new(graph: &Graph, target: [f64; 2], slack: u64) -> Self {
        Self {
            target,
            ratio: graph.min_ms_per_m() * (1.0 - 1e-9),
            slack,
        }
    }

    #[inline]
    fn h(&self, graph: &Graph, v: u32) -> u64 {
        let est = libm::floor(self.ratio * distance(graph.node_xy(v), self.target));
        if est.is_nan() || est <= 0.0 {
            return 0;
        }
        let est = if est >= u64::MAX as f64 {
            u64::MAX
        } else {
            est as u64
        };
        est.saturating_sub(self.slack)
    }
}

pub(crate) struct SearchResult {
    pub dist: Vec<u64>,
    pub pred: Vec<u32>,
    /// (costo, nodo por el que se llega, índice de la entrada de sumidero).
    pub sink: Option<(u64, u32, usize)>,
}

/// Búsqueda de costo mínimo desde varias fuentes (nodo, costo inicial) hasta un
/// sumidero virtual alcanzable desde los nodos `sinks` (nodo, costo adicional).
/// Sin sumideros explora todo el grafo (Dijkstra multiorigen).
pub(crate) fn search(
    graph: &Graph,
    restrictions: &ActiveRestrictions,
    sources: &[(u32, u64)],
    sinks: &[(u32, u64)],
    heuristic: Option<&Heuristic>,
) -> SearchResult {
    let n = graph.node_count() as usize;
    let sink_id = n as u32;
    let h = |v: u32| heuristic.map_or(0, |hh| hh.h(graph, v));
    let mut dist = vec![u64::MAX; n];
    let mut pred = vec![NO_EDGE; n];
    let mut closed = vec![false; n];
    let mut heap: BinaryHeap<Reverse<(u64, u32)>> = BinaryHeap::new();
    for &(s, c) in sources {
        if c < dist[s as usize] {
            dist[s as usize] = c;
            heap.push(Reverse((c.saturating_add(h(s)), s)));
        }
    }
    let mut best_sink: Option<(u64, u32, usize)> = None;
    while let Some(Reverse((key, u))) = heap.pop() {
        if u == sink_id {
            if best_sink.is_some_and(|(c, _, _)| c == key) {
                break;
            }
            continue;
        }
        let ui = u as usize;
        if closed[ui] || key != dist[ui].saturating_add(h(u)) {
            continue;
        }
        closed[ui] = true;
        let du = dist[ui];
        for (i, &(node, extra)) in sinks.iter().enumerate() {
            if node == u {
                let cand = du.saturating_add(extra);
                if best_sink.is_none_or(|(c, via, _)| cand < c || (cand == c && u < via)) {
                    best_sink = Some((cand, u, i));
                    heap.push(Reverse((cand, sink_id)));
                }
            }
        }
        for e in graph.out_edges(u) {
            let Some(c) = restrictions.effective_cost(graph, e) else {
                continue;
            };
            let v = graph.edge_target(e);
            let vi = v as usize;
            let nd = du.saturating_add(c);
            if nd < dist[vi] {
                dist[vi] = nd;
                pred[vi] = e;
                closed[vi] = false;
                heap.push(Reverse((nd.saturating_add(h(v)), v)));
            } else if nd == dist[vi] && !closed[vi] && pred[vi] != NO_EDGE && e < pred[vi] {
                pred[vi] = e;
            }
        }
    }
    SearchResult {
        dist,
        pred,
        sink: best_sink,
    }
}

/// Reconstruye nodos y aristas desde una fuente hasta `last`.
fn path_to(graph: &Graph, pred: &[u32], last: u32) -> (Vec<u32>, Vec<u32>) {
    let mut nodes = vec![last];
    let mut edges = Vec::new();
    let mut v = last;
    while pred[v as usize] != NO_EDGE && edges.len() <= pred.len() {
        let e = pred[v as usize];
        edges.push(e);
        v = graph.edge_source(e);
        nodes.push(v);
    }
    nodes.reverse();
    edges.reverse();
    (nodes, edges)
}

fn heuristic_for(
    algorithm: Algorithm,
    graph: &Graph,
    target: [f64; 2],
    slack: u64,
) -> Option<Heuristic> {
    match algorithm {
        Algorithm::Dijkstra => None,
        Algorithm::AStar => Some(Heuristic::new(graph, target, slack)),
    }
}

/// Ruta entre dos nodos del grafo (índices internos).
pub fn route_nodes(
    graph: &Graph,
    from: u32,
    to: u32,
    restrictions: &ActiveRestrictions,
    algorithm: Algorithm,
) -> Result<Route, RouteError> {
    for n in [from, to] {
        if n >= graph.node_count() {
            return Err(RouteError::NodeOutOfRange(n));
        }
    }
    let hh = heuristic_for(algorithm, graph, graph.node_xy(to), 0);
    let res = search(graph, restrictions, &[(from, 0)], &[(to, 0)], hh.as_ref());
    let (cost, via, _) = res.sink.ok_or(RouteError::SinRuta)?;
    let (nodes, edges) = path_to(graph, &res.pred, via);
    let length_cm = edges
        .iter()
        .map(|e| u64::from(graph.edge_length_cm(*e)))
        .sum();
    Ok(Route {
        nodes,
        edges,
        start: None,
        end: None,
        cost_ms: cost,
        length_cm,
    })
}

/// Costo de recorrer `part` cm de una arista de `len` cm con costo `cost`.
pub(crate) fn portion_cost(cost: u64, part: u32, len: u32) -> u64 {
    if len == 0 {
        return 0;
    }
    (u128::from(cost) * u128::from(part))
        .div_ceil(u128::from(len))
        .min(u128::from(u64::MAX)) as u64
}

/// Aristas dirigidas del tramo ajustado con la posición del punto (cm desde el
/// origen de cada arista): la representante y, si existe, su gemela.
pub(crate) fn snap_candidates(graph: &Graph, snap: &Snap) -> Result<Vec<(u32, u32)>, RouteError> {
    if snap.edge >= graph.edge_count() {
        return Err(RouteError::EdgeOutOfRange(snap.edge));
    }
    let len = graph.edge_length_cm(snap.edge);
    let pos = snap.offset_cm.min(len);
    let mut out = vec![(snap.edge, pos)];
    if let Some(t) = graph.edge_twin(snap.edge) {
        let tlen = graph.edge_length_cm(t);
        let along = if len == 0 {
            0
        } else {
            ((u64::from(pos) * u64::from(tlen) + u64::from(len) / 2) / u64::from(len)) as u32
        };
        out.push((t, tlen - along.min(tlen)));
    }
    out.sort_unstable();
    Ok(out)
}

/// Fuentes desde un punto ajustado: se sale por cada arista no bloqueada hacia su
/// destino recorriendo la parte que falta.
pub(crate) fn origin_legs(
    graph: &Graph,
    restrictions: &ActiveRestrictions,
    snap: &Snap,
) -> Result<Vec<(u32, AccessLeg)>, RouteError> {
    let mut legs = Vec::new();
    for (e, pos) in snap_candidates(graph, snap)? {
        if let Some(c) = restrictions.effective_cost(graph, e) {
            let len = graph.edge_length_cm(e);
            let part = len - pos;
            legs.push((
                graph.edge_target(e),
                AccessLeg {
                    edge: e,
                    segment_id: graph.edge_segment_id(e),
                    length_cm: part,
                    cost_ms: portion_cost(c, part, len),
                },
            ));
        }
    }
    Ok(legs)
}

fn destination_legs(
    graph: &Graph,
    restrictions: &ActiveRestrictions,
    snap: &Snap,
) -> Result<Vec<(u32, AccessLeg)>, RouteError> {
    let mut legs = Vec::new();
    for (e, pos) in snap_candidates(graph, snap)? {
        if let Some(c) = restrictions.effective_cost(graph, e) {
            legs.push((
                graph.edge_source(e),
                AccessLeg {
                    edge: e,
                    segment_id: graph.edge_segment_id(e),
                    length_cm: pos,
                    cost_ms: portion_cost(c, pos, graph.edge_length_cm(e)),
                },
            ));
        }
    }
    Ok(legs)
}

/// Ruta entre dos puntos ajustados a la red.
///
/// Incluye los tramos de acceso: desde el punto de origen hasta el primer nodo y
/// desde el último nodo hasta el punto de destino; sus costos y longitudes se suman
/// al total. Si ambos puntos están sobre el mismo tramo y se puede ir directo en el
/// sentido de la arista, se compara con la ruta por la red y gana la directa ante
/// empate.
pub fn route_snapped(
    graph: &Graph,
    origin: &Snap,
    destination: &Snap,
    restrictions: &ActiveRestrictions,
    algorithm: Algorithm,
) -> Result<Route, RouteError> {
    let starts = origin_legs(graph, restrictions, origin)?;
    let ends = destination_legs(graph, restrictions, destination)?;

    let mut direct: Option<AccessLeg> = None;
    if origin.edge == destination.edge {
        let o = snap_candidates(graph, origin)?;
        let d = snap_candidates(graph, destination)?;
        for ((e, po), (_, pd)) in o.iter().zip(d.iter()) {
            if po > pd {
                continue;
            }
            let Some(c) = restrictions.effective_cost(graph, *e) else {
                continue;
            };
            let part = pd - po;
            let cost = portion_cost(c, part, graph.edge_length_cm(*e));
            if direct.is_none_or(|l| cost < l.cost_ms) {
                direct = Some(AccessLeg {
                    edge: *e,
                    segment_id: graph.edge_segment_id(*e),
                    length_cm: part,
                    cost_ms: cost,
                });
            }
        }
    }

    let sources: Vec<(u32, u64)> = starts.iter().map(|(n, l)| (*n, l.cost_ms)).collect();
    let sinks: Vec<(u32, u64)> = ends.iter().map(|(n, l)| (*n, l.cost_ms)).collect();
    let slack = snap_candidates(graph, destination)?
        .iter()
        .map(|(e, _)| u64::from(graph.edge_cost_ms(*e)))
        .max()
        .unwrap_or(0);
    let hh = heuristic_for(algorithm, graph, destination.projected, slack);
    let res = search(graph, restrictions, &sources, &sinks, hh.as_ref());

    match (res.sink, direct) {
        (None, None) => Err(RouteError::SinRuta),
        (Some((cost, _, _)), Some(leg)) if leg.cost_ms <= cost => Ok(direct_route(leg)),
        (None, Some(leg)) => Ok(direct_route(leg)),
        (Some((cost, via, sink_i)), _) => {
            let (nodes, edges) = path_to(graph, &res.pred, via);
            let first = nodes[0];
            let start = starts
                .iter()
                .find(|(n, l)| *n == first && l.cost_ms == res.dist[first as usize])
                .map(|(_, l)| *l)
                .ok_or(RouteError::SinRuta)?;
            let end = ends[sink_i].1;
            let length_cm = u64::from(start.length_cm)
                + edges
                    .iter()
                    .map(|e| u64::from(graph.edge_length_cm(*e)))
                    .sum::<u64>()
                + u64::from(end.length_cm);
            Ok(Route {
                nodes,
                edges,
                start: Some(start),
                end: Some(end),
                cost_ms: cost,
                length_cm,
            })
        }
    }
}

fn direct_route(leg: AccessLeg) -> Route {
    Route {
        nodes: Vec::new(),
        edges: Vec::new(),
        start: Some(leg),
        end: None,
        cost_ms: leg.cost_ms,
        length_cm: u64::from(leg.length_cm),
    }
}
