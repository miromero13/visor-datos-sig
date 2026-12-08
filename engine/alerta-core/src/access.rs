//! Accesibilidad: Dijkstra multiorigen ("superfuente") y agregación por hexágono H3.
//!
//! Todos los orígenes (p. ej. hospitales y cuarteles de bomberos ajustados a la red)
//! se conectan a una fuente virtual con costo 0 (o el costo del tramo de acceso), de
//! modo que una sola búsqueda da, para cada nodo, el costo al servicio más cercano.
//! El valor de un hexágono es el mínimo sobre los nodos del grafo que caen dentro
//! de él (centro del nodo en la celda).

use h3o::{LatLng, Resolution};

use crate::graph::Graph;
use crate::restrictions::ActiveRestrictions;
use crate::routing::{RouteError, origin_legs, search};
use crate::snap::Snap;

/// Origen de la búsqueda multiorigen.
#[derive(Clone, Copy, Debug, PartialEq)]
pub enum AccessOrigin {
    /// Un nodo del grafo (índice interno), costo inicial 0.
    Node(u32),
    /// Un punto ajustado; se sale por el tramo con el costo de acceso.
    Snapped(Snap),
}

/// Costo mínimo (ms) desde cualquier origen hasta cada nodo; `None` si no se alcanza.
pub fn multi_source_costs(
    graph: &Graph,
    origins: &[AccessOrigin],
    restrictions: &ActiveRestrictions,
) -> Result<Vec<Option<u64>>, RouteError> {
    let mut sources = Vec::new();
    for o in origins {
        match o {
            AccessOrigin::Node(n) => {
                if *n >= graph.node_count() {
                    return Err(RouteError::NodeOutOfRange(*n));
                }
                sources.push((*n, 0));
            }
            AccessOrigin::Snapped(s) => {
                for (node, leg) in origin_legs(graph, restrictions, s)? {
                    sources.push((node, leg.cost_ms));
                }
            }
        }
    }
    let res = search(graph, restrictions, &sources, &[], None);
    Ok(res
        .dist
        .into_iter()
        .map(|d| (d != u64::MAX).then_some(d))
        .collect())
}

/// Valor de accesibilidad de un hexágono.
#[derive(Clone, Copy, Debug, PartialEq, Eq, PartialOrd, Ord)]
pub struct CellAccess {
    /// Índice H3 de la celda.
    pub cell: u64,
    /// Mínimo costo en ms entre los nodos de la celda; `None` si ninguno se alcanza.
    pub min_cost_ms: Option<u64>,
}

impl CellAccess {
    /// Minutos redondeados hacia arriba, para publicar.
    pub fn minutes_ceil(&self) -> Option<u64> {
        self.min_cost_ms.map(|ms| ms.div_ceil(60_000))
    }
}

/// Celda H3 de cada nodo de un grafo, calculada una vez y reutilizable entre
/// escenarios (Mesa de escenarios).
#[derive(Clone, Debug)]
pub struct NodeCells {
    resolution: Resolution,
    cells: Vec<u64>,
}

impl NodeCells {
    /// Asigna cada nodo a su celda en `resolution`.
    pub fn new(graph: &Graph, resolution: Resolution) -> Self {
        let cells = (0..graph.node_count())
            .map(|n| {
                let c = graph.node_coord(n);
                // Las coordenadas ya están validadas en rango: LatLng::new no falla.
                LatLng::new(c.lat_deg(), c.lon_deg())
                    .map(|ll| u64::from(ll.to_cell(resolution)))
                    .unwrap_or(0)
            })
            .collect();
        Self { resolution, cells }
    }

    /// Resolución H3.
    pub fn resolution(&self) -> Resolution {
        self.resolution
    }

    /// Celda del nodo.
    pub fn cell_of(&self, node: u32) -> u64 {
        self.cells[node as usize]
    }

    /// Agrega costos por nodo en mínimos por celda, ordenados por índice de celda.
    /// Incluye las celdas con nodos no alcanzados (`min_cost_ms: None`).
    pub fn aggregate(&self, node_costs: &[Option<u64>]) -> Vec<CellAccess> {
        let mut pairs: Vec<(u64, Option<u64>)> = self
            .cells
            .iter()
            .zip(node_costs)
            .map(|(c, d)| (*c, *d))
            .collect();
        pairs.sort_unstable();
        let mut out: Vec<CellAccess> = Vec::new();
        for (cell, cost) in pairs {
            match out.last_mut() {
                Some(last) if last.cell == cell => {
                    last.min_cost_ms = match (last.min_cost_ms, cost) {
                        (Some(a), Some(b)) => Some(a.min(b)),
                        (a, b) => a.or(b),
                    };
                }
                _ => out.push(CellAccess {
                    cell,
                    min_cost_ms: cost,
                }),
            }
        }
        out
    }
}

/// Atajo: costos multiorigen agregados por celda H3 en `resolution`.
pub fn accessibility_by_cell(
    graph: &Graph,
    origins: &[AccessOrigin],
    restrictions: &ActiveRestrictions,
    resolution: Resolution,
) -> Result<Vec<CellAccess>, RouteError> {
    let costs = multi_source_costs(graph, origins, restrictions)?;
    Ok(NodeCells::new(graph, resolution).aggregate(&costs))
}
