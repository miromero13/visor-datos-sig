//! Enlace Android de `alerta-core` con UniFFI (PT-58).
//!
//! Misma API que el enlace .NET (`alerta-ffi`) y el WebAssembly (`alerta-wasm`):
//! cargar el grafo desde bytes, resolver restricciones, rutear entre nodos o puntos,
//! ajustar a la red, accesibilidad H3 y DBSCAN. `SinRuta` y `FueraDeRed` son
//! resultados explícitos ([`RouteOutcome`], [`SnapOutcome`]); los errores de uso son
//! [`AlertaError`] (excepción en Kotlin). UniFFI atrapa cualquier pánico en el límite
//! y lo entrega como excepción interna, sin abortar el proceso.
//!
//! Kotlin se genera en modo biblioteca desde la `.so`/`.dylib` compilada (ver
//! `engine/bindings/android/README.md`).

use std::fmt;
use std::sync::{Arc, OnceLock};

use alerta_core::access::NodeCells;
use alerta_core::stats::{DbscanError, dbscan as core_dbscan};
use alerta_core::{
    AccessLeg as CoreLeg, AccessOrigin, ActiveRestrictions, Algorithm as CoreAlgorithm,
    CellAccess as CoreCell, Coord as CoreCoord, FORMAT_VERSION, Graph as CoreGraph,
    Restriction as CoreRestriction, RestrictionKind as CoreKind, Route as CoreRoute, RouteError,
    Snap as CoreSnap, SnapError, SnapIndex, multi_source_costs, route_nodes, route_snapped,
};

uniffi::setup_scaffolding!();

/// Coordenada WGS84 en grados × 10⁷.
#[derive(uniffi::Record, Clone, Copy, Debug, PartialEq, Eq)]
pub struct Coord {
    /// Latitud × 10⁷.
    pub lat_e7: i32,
    /// Longitud × 10⁷.
    pub lon_e7: i32,
}

impl From<Coord> for CoreCoord {
    fn from(c: Coord) -> Self {
        CoreCoord::new(c.lat_e7, c.lon_e7)
    }
}

impl From<CoreCoord> for Coord {
    fn from(c: CoreCoord) -> Self {
        Self {
            lat_e7: c.lat_e7,
            lon_e7: c.lon_e7,
        }
    }
}

/// Algoritmo de ruteo (A* da siempre el mismo costo que Dijkstra).
#[derive(uniffi::Enum, Clone, Copy, Debug, PartialEq, Eq)]
pub enum Algorithm {
    /// Dijkstra.
    Dijkstra,
    /// A*.
    AStar,
}

/// Tipo de restricción.
#[derive(uniffi::Enum, Clone, Copy, Debug, PartialEq, Eq)]
pub enum RestrictionKind {
    /// Quita las aristas del tramo.
    Bloqueo,
    /// Multiplica el costo por `factor_permille / 1000` (≥ 1000).
    Penalizacion {
        /// Factor en milésimas.
        factor_permille: u32,
    },
}

/// Restricción sobre un tramo, vigente en `desde ≤ t < hasta` (segundos Unix).
#[derive(uniffi::Record, Clone, Copy, Debug, PartialEq, Eq)]
pub struct Restriction {
    /// `IdTramo`.
    pub segment_id: i64,
    /// Tipo.
    pub kind: RestrictionKind,
    /// Inicio de vigencia (incluido).
    pub desde: i64,
    /// Fin de vigencia (excluido).
    pub hasta: i64,
}

/// Metadatos del grafo.
#[derive(uniffi::Record, Clone, Debug, PartialEq, Eq)]
pub struct GraphInfo {
    /// Versión del formato del archivo de grafo.
    pub format_version: u32,
    /// Cantidad de nodos.
    pub node_count: u32,
    /// Cantidad de aristas dirigidas.
    pub edge_count: u32,
    /// Fecha de la instantánea OSM (segundos Unix).
    pub osm_snapshot_unix: i64,
    /// SHA-256 del `.osm.pbf` de origen, en hexadecimal.
    pub source_sha256: String,
    /// Versión del motor que escribió el archivo.
    pub engine_version: String,
}

/// Tramo de acceso de una ruta entre puntos.
#[derive(uniffi::Record, Clone, Copy, Debug, PartialEq, Eq)]
pub struct AccessLeg {
    /// `IdTramo`.
    pub segment_id: i64,
    /// Longitud recorrida en cm.
    pub length_cm: u32,
    /// Costo en ms.
    pub cost_ms: u64,
}

/// Tramo recorrido por una ruta con su sentido: la arista va de `from_osm` a
/// `to_osm` (en un tramo de acceso o directo se recorre solo una parte).
#[derive(uniffi::Record, Clone, Copy, Debug, PartialEq, Eq)]
pub struct TraversedSegment {
    /// `IdTramo`.
    pub segment_id: i64,
    /// ID OSM del nodo de origen de la arista recorrida.
    pub from_osm: i64,
    /// ID OSM del nodo de destino de la arista recorrida.
    pub to_osm: i64,
}

/// Ruta calculada.
#[derive(uniffi::Record, Clone, Debug, PartialEq, Eq)]
pub struct Route {
    /// IDs OSM de los nodos recorridos.
    pub nodes_osm: Vec<i64>,
    /// `IdTramo` en orden: acceso inicial, cada arista y acceso final.
    pub segments: Vec<i64>,
    /// Acceso desde el punto de origen.
    pub start: Option<AccessLeg>,
    /// Acceso hasta el punto de destino.
    pub end: Option<AccessLeg>,
    /// Costo total en ms.
    pub cost_ms: u64,
    /// Longitud total en cm.
    pub length_cm: u64,
    /// Polilínea completa en el orden de recorrido: desde el punto de origen ajustado
    /// (o el nodo de origen) hasta el punto de destino ajustado (o el nodo de
    /// destino), sin vértices consecutivos repetidos.
    pub geometry: Vec<Coord>,
    /// Tramos recorridos en orden con su sentido (mismos `IdTramo` que `segments`).
    pub traversed: Vec<TraversedSegment>,
}

/// Resultado de una consulta de ruta.
#[derive(uniffi::Enum, Clone, Debug, PartialEq, Eq)]
pub enum RouteOutcome {
    /// Hay ruta.
    Found {
        /// La ruta.
        route: Route,
    },
    /// No existe camino con las restricciones vigentes.
    SinRuta,
    /// El origen no se pudo ajustar a la red.
    OrigenFueraDeRed {
        /// Distancia del origen al tramo más cercano en cm, si hay alguno.
        nearest_cm: Option<u32>,
    },
    /// El destino no se pudo ajustar a la red.
    DestinoFueraDeRed {
        /// Distancia del destino al tramo más cercano en cm, si hay alguno.
        nearest_cm: Option<u32>,
    },
}

/// Punto ajustado a la red.
#[derive(uniffi::Record, Clone, Copy, Debug, PartialEq, Eq)]
pub struct Snap {
    /// `IdTramo`.
    pub segment_id: i64,
    /// ID OSM del nodo de origen de la arista.
    pub edge_from_osm: i64,
    /// ID OSM del nodo de destino de la arista.
    pub edge_to_osm: i64,
    /// Distancia en cm desde el origen de la arista hasta el punto ajustado.
    pub offset_cm: u32,
    /// Distancia en cm del punto a la red.
    pub distance_cm: u32,
    /// Punto ajustado.
    pub snapped: Coord,
}

/// Resultado del ajuste a la red.
#[derive(uniffi::Enum, Clone, Copy, Debug, PartialEq, Eq)]
pub enum SnapOutcome {
    /// Ajustado.
    Found {
        /// El ajuste.
        snap: Snap,
    },
    /// No hay tramo a la distancia máxima.
    FueraDeRed {
        /// Distancia al tramo más cercano en cm, si hay alguno.
        nearest_cm: Option<u32>,
    },
}

/// Costo mínimo por celda H3.
#[derive(uniffi::Record, Clone, Copy, Debug, PartialEq, Eq)]
pub struct CellAccess {
    /// Índice H3.
    pub cell: u64,
    /// Costo mínimo en ms; `None` si la celda no es alcanzable.
    pub min_cost_ms: Option<u64>,
}

/// Error de uso del motor.
#[derive(uniffi::Error, Clone, Debug, PartialEq, Eq)]
pub enum AlertaError {
    /// El archivo de grafo es inválido.
    Format {
        /// Detalle.
        detail: String,
    },
    /// Argumento inválido.
    InvalidArgument {
        /// Detalle.
        detail: String,
    },
    /// Restricción inválida (penalización con factor menor a 1000).
    InvalidRestriction {
        /// Detalle.
        detail: String,
    },
    /// El nodo OSM no está en el grafo.
    UnknownNode {
        /// ID OSM.
        osm_id: i64,
    },
    /// Coordenada fuera de rango.
    InvalidCoord {
        /// Detalle.
        detail: String,
    },
    /// Un punto de origen de accesibilidad no se pudo ajustar a la red.
    FueraDeRed {
        /// Detalle.
        detail: String,
    },
    /// Las restricciones se resolvieron para otro grafo.
    GraphMismatch,
}

impl fmt::Display for AlertaError {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        match self {
            Self::Format { detail }
            | Self::InvalidArgument { detail }
            | Self::InvalidRestriction { detail }
            | Self::InvalidCoord { detail }
            | Self::FueraDeRed { detail } => f.write_str(detail),
            Self::UnknownNode { osm_id } => write!(f, "el nodo OSM {osm_id} no está en el grafo"),
            Self::GraphMismatch => f.write_str("las restricciones se resolvieron para otro grafo"),
        }
    }
}

impl std::error::Error for AlertaError {}

fn invalid(detail: impl ToString) -> AlertaError {
    AlertaError::InvalidArgument {
        detail: detail.to_string(),
    }
}

/// Grafo vial cargado con su índice de ajuste a la red. Inmutable y seguro entre
/// hilos.
#[derive(uniffi::Object)]
pub struct Graph {
    graph: CoreGraph,
    snap: SnapIndex,
    cells9: OnceLock<NodeCells>,
}

/// Restricciones resueltas para un grafo y un instante.
#[derive(uniffi::Object)]
pub struct Restrictions {
    graph: Arc<Graph>,
    active: ActiveRestrictions,
}

#[uniffi::export]
impl Restrictions {
    /// `IdTramo` de restricciones que no están en el grafo (se ignoran).
    pub fn unknown_segments(&self) -> Vec<i64> {
        self.active.unknown_segments().to_vec()
    }
}

fn leg(l: Option<CoreLeg>) -> Option<AccessLeg> {
    l.map(|l| AccessLeg {
        segment_id: l.segment_id,
        length_cm: l.length_cm,
        cost_ms: l.cost_ms,
    })
}

fn algorithm(a: Algorithm) -> CoreAlgorithm {
    match a {
        Algorithm::Dijkstra => CoreAlgorithm::Dijkstra,
        Algorithm::AStar => CoreAlgorithm::AStar,
    }
}

impl Graph {
    fn node(&self, osm_id: i64) -> Result<u32, AlertaError> {
        self.graph
            .node_index(osm_id)
            .ok_or(AlertaError::UnknownNode { osm_id })
    }

    fn active<'a>(
        &self,
        r: &'a Option<Arc<Restrictions>>,
        none: &'a ActiveRestrictions,
    ) -> Result<&'a ActiveRestrictions, AlertaError> {
        match r {
            None => Ok(none),
            Some(r) if std::ptr::eq(Arc::as_ptr(&r.graph), self) => Ok(&r.active),
            Some(_) => Err(AlertaError::GraphMismatch),
        }
    }

    fn snap_point(
        &self,
        p: Coord,
        max_cm: u32,
    ) -> Result<Result<CoreSnap, Option<u32>>, AlertaError> {
        match self.snap.snap(&self.graph, p.into(), max_cm) {
            Ok(s) => Ok(Ok(s)),
            Err(SnapError::FueraDeRed { nearest_cm }) => Ok(Err(nearest_cm)),
            Err(e @ SnapError::InvalidCoord) => Err(AlertaError::InvalidCoord {
                detail: e.to_string(),
            }),
        }
    }

    fn outcome(&self, r: Result<CoreRoute, RouteError>) -> Result<RouteOutcome, AlertaError> {
        match r {
            Ok(r) => Ok(RouteOutcome::Found {
                route: Route {
                    nodes_osm: r.node_osm_ids(&self.graph),
                    segments: r.segment_ids(&self.graph),
                    start: leg(r.start),
                    end: leg(r.end),
                    cost_ms: r.cost_ms,
                    length_cm: r.length_cm,
                    geometry: r.geometry.iter().map(|c| Coord::from(*c)).collect(),
                    traversed: r
                        .traversed_segments(&self.graph)
                        .into_iter()
                        .map(|t| TraversedSegment {
                            segment_id: t.segment_id,
                            from_osm: t.from_osm,
                            to_osm: t.to_osm,
                        })
                        .collect(),
                },
            }),
            Err(RouteError::SinRuta) => Ok(RouteOutcome::SinRuta),
            Err(e) => Err(invalid(e)),
        }
    }

    fn aggregate(&self, resolution: h3o::Resolution, costs: &[Option<u64>]) -> Vec<CoreCell> {
        if resolution == alerta_core::ACCESS_H3_RESOLUTION {
            self.cells9
                .get_or_init(|| NodeCells::new(&self.graph, resolution))
                .aggregate(costs)
        } else {
            NodeCells::new(&self.graph, resolution).aggregate(costs)
        }
    }
}

#[uniffi::export]
impl Graph {
    /// Carga el archivo de grafo v1 (`alerta-core/FORMAT.md`).
    #[uniffi::constructor]
    pub fn from_bytes(bytes: Vec<u8>) -> Result<Arc<Self>, AlertaError> {
        let graph = CoreGraph::from_bytes(&bytes).map_err(|e| AlertaError::Format {
            detail: e.to_string(),
        })?;
        let snap = SnapIndex::new(&graph);
        Ok(Arc::new(Self {
            graph,
            snap,
            cells9: OnceLock::new(),
        }))
    }

    /// Metadatos del grafo.
    pub fn info(&self) -> GraphInfo {
        let meta = self.graph.meta();
        GraphInfo {
            format_version: FORMAT_VERSION,
            node_count: self.graph.node_count(),
            edge_count: self.graph.edge_count(),
            osm_snapshot_unix: meta.osm_snapshot_unix,
            source_sha256: meta
                .source_sha256
                .iter()
                .map(|b| format!("{b:02x}"))
                .collect(),
            engine_version: meta.engine_version.clone(),
        }
    }

    /// Resuelve las restricciones vigentes en `t` (segundos Unix).
    pub fn restrictions(
        self: Arc<Self>,
        items: Vec<Restriction>,
        t: i64,
    ) -> Result<Arc<Restrictions>, AlertaError> {
        let list: Vec<CoreRestriction> = items
            .iter()
            .map(|r| CoreRestriction {
                segment_id: r.segment_id,
                kind: match r.kind {
                    RestrictionKind::Bloqueo => CoreKind::Bloqueo,
                    RestrictionKind::Penalizacion { factor_permille } => {
                        CoreKind::Penalizacion { factor_permille }
                    }
                },
                desde: r.desde,
                hasta: r.hasta,
            })
            .collect();
        let active = ActiveRestrictions::new(&self.graph, &list, t).map_err(|e| {
            AlertaError::InvalidRestriction {
                detail: e.to_string(),
            }
        })?;
        Ok(Arc::new(Restrictions {
            graph: self,
            active,
        }))
    }

    /// Ruta entre dos nodos por su ID OSM.
    pub fn route_nodes(
        &self,
        from_osm: i64,
        to_osm: i64,
        algorithm_kind: Algorithm,
        restrictions: Option<Arc<Restrictions>>,
    ) -> Result<RouteOutcome, AlertaError> {
        let none = ActiveRestrictions::none();
        let r = self.active(&restrictions, &none)?;
        let from = self.node(from_osm)?;
        let to = self.node(to_osm)?;
        self.outcome(route_nodes(
            &self.graph,
            from,
            to,
            r,
            algorithm(algorithm_kind),
        ))
    }

    /// Ruta entre dos puntos ajustados a `max_snap_cm` o menos, con tramos de acceso.
    pub fn route_points(
        &self,
        from: Coord,
        to: Coord,
        max_snap_cm: u32,
        algorithm_kind: Algorithm,
        restrictions: Option<Arc<Restrictions>>,
    ) -> Result<RouteOutcome, AlertaError> {
        let none = ActiveRestrictions::none();
        let r = self.active(&restrictions, &none)?;
        let so = match self.snap_point(from, max_snap_cm)? {
            Ok(s) => s,
            Err(nearest_cm) => return Ok(RouteOutcome::OrigenFueraDeRed { nearest_cm }),
        };
        let sd = match self.snap_point(to, max_snap_cm)? {
            Ok(s) => s,
            Err(nearest_cm) => return Ok(RouteOutcome::DestinoFueraDeRed { nearest_cm }),
        };
        self.outcome(route_snapped(
            &self.graph,
            &so,
            &sd,
            r,
            algorithm(algorithm_kind),
        ))
    }

    /// Ajusta `point` al tramo más cercano a `max_distance_cm` o menos.
    pub fn snap(&self, point: Coord, max_distance_cm: u32) -> Result<SnapOutcome, AlertaError> {
        Ok(match self.snap_point(point, max_distance_cm)? {
            Ok(s) => SnapOutcome::Found {
                snap: Snap {
                    segment_id: s.segment_id,
                    edge_from_osm: self.graph.node_osm_id(self.graph.edge_source(s.edge)),
                    edge_to_osm: self.graph.node_osm_id(self.graph.edge_target(s.edge)),
                    offset_cm: s.offset_cm,
                    distance_cm: s.distance_cm,
                    snapped: s.snapped.into(),
                },
            },
            Err(nearest_cm) => SnapOutcome::FueraDeRed { nearest_cm },
        })
    }

    /// Costo mínimo (ms) por celda H3 de `resolution` desde nodos (ID OSM) y puntos de
    /// origen ajustados a `max_snap_cm` o menos, ordenado por celda.
    pub fn accessibility(
        &self,
        origins_osm: Vec<i64>,
        origin_points: Vec<Coord>,
        max_snap_cm: u32,
        resolution: u8,
        restrictions: Option<Arc<Restrictions>>,
    ) -> Result<Vec<CellAccess>, AlertaError> {
        let none = ActiveRestrictions::none();
        let r = self.active(&restrictions, &none)?;
        let res = h3o::Resolution::try_from(resolution)
            .map_err(|_| invalid(format!("resolución H3 inválida: {resolution}")))?;
        let mut origins = Vec::with_capacity(origins_osm.len() + origin_points.len());
        for id in origins_osm {
            origins.push(AccessOrigin::Node(self.node(id)?));
        }
        for (i, p) in origin_points.into_iter().enumerate() {
            match self.snap_point(p, max_snap_cm)? {
                Ok(s) => origins.push(AccessOrigin::Snapped(s)),
                Err(nearest) => {
                    return Err(AlertaError::FueraDeRed {
                        detail: format!("origen {i} fuera de la red (más cercano: {nearest:?} cm)"),
                    });
                }
            }
        }
        let costs = multi_source_costs(&self.graph, &origins, r).map_err(invalid)?;
        Ok(self
            .aggregate(res, &costs)
            .into_iter()
            .map(|c| CellAccess {
                cell: c.cell,
                min_cost_ms: c.min_cost_ms,
            })
            .collect())
    }
}

/// DBSCAN sobre puntos WGS84 medidos en UTM 20S: etiqueta de grupo por punto o
/// `None` (ruido).
#[uniffi::export]
pub fn dbscan(
    points: Vec<Coord>,
    eps_m: f64,
    min_points: u32,
) -> Result<Vec<Option<u32>>, AlertaError> {
    let coords: Vec<CoreCoord> = points.into_iter().map(Into::into).collect();
    core_dbscan(&coords, eps_m, min_points as usize).map_err(|e| match e {
        DbscanError::InvalidCoord(_) => AlertaError::InvalidCoord {
            detail: e.to_string(),
        },
        _ => invalid(e),
    })
}

/// Versión del enlace.
#[uniffi::export]
pub fn engine_version() -> String {
    env!("CARGO_PKG_VERSION").to_owned()
}
