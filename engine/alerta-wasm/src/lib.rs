//! Paquete WebAssembly de `alerta-core` para el panel (PT-57).
//!
//! Misma API que el enlace .NET (`alerta-ffi`) y el de Android (`alerta-uniffi`):
//! cargar el grafo desde bytes, resolver restricciones, rutear entre nodos o puntos,
//! ajustar a la red, accesibilidad H3 y DBSCAN. Las consultas reciben siempre un
//! `Restrictions` del mismo grafo (`graph.unrestricted()` para la red libre). Los
//! resultados son objetos JSON con el mismo formato que los `expected` de
//! `engine/fixtures/equivalence/` (V38):
//! `SinRuta` y `FueraDeRed` son estados explícitos; los errores de uso lanzan un
//! `Error` con `name = "AlertaError"` y `code` (`FormatError`, `UnknownNode`, …).
//!
//! Los enteros llegan y salen como `number` (IDs OSM, `IdTramo`, costos y
//! longitudes caben en 2⁵³); los índices H3 salen como texto hexadecimal.
//!
//! Solo del panel (no forma parte de la suite de equivalencia): `segmentGeometry`
//! devuelve la geometría de un tramo para dibujar los tramos de un escenario.
//!
//! Compilar: `wasm-pack build --target web` (panel) o `--target nodejs` (pruebas).

use std::rc::Rc;

use alerta_core::access::NodeCells;
use alerta_core::stats::{DbscanError, dbscan as core_dbscan};
use alerta_core::{
    AccessLeg, AccessOrigin, ActiveRestrictions, Algorithm, CellAccess, Coord as CoreCoord,
    FORMAT_VERSION, Graph as CoreGraph, Restriction as CoreRestriction, RestrictionKind, Route,
    RouteError, Snap, SnapError, SnapIndex, multi_source_costs, route_nodes, route_snapped,
};
use serde::{Deserialize, Serialize};
use std::cell::OnceCell;
use wasm_bindgen::prelude::*;

#[wasm_bindgen(typescript_custom_section)]
const TS_TYPES: &str = r#"
export type Algorithm = "dijkstra" | "astar";
export interface Coord { lat_e7: number; lon_e7: number }
export interface Restriction {
  segment_id: number;
  kind: "Bloqueo" | "Penalizacion";
  factor_permille?: number;
  desde: number;
  hasta: number;
}
export interface GraphInfo {
  format_version: number;
  node_count: number;
  edge_count: number;
  osm_snapshot_unix: number;
  source_sha256: string;
  engine_version: string;
}
export interface AccessLeg { segment_id: number; length_cm: number; cost_ms: number }
/** Tramo recorrido con su sentido: la arista va de `from_osm` a `to_osm`. */
export interface TraversedSegment { segment_id: number; from_osm: number; to_osm: number }
export type RouteResult =
  | {
      status: "ok";
      nodes_osm: number[];
      segments: number[];
      start: AccessLeg | null;
      end: AccessLeg | null;
      cost_ms: number;
      length_cm: number;
      /** Polilínea en el orden de recorrido, de punto ajustado a punto ajustado (o de nodo a nodo). */
      geometry: Coord[];
      traversed: TraversedSegment[];
    }
  | { status: "SinRuta" }
  | { status: "OrigenFueraDeRed" | "DestinoFueraDeRed"; nearest_cm: number | null };
export type SnapResult =
  | { status: "ok"; segment_id: number; edge_from_osm: number; edge_to_osm: number; offset_cm: number; distance_cm: number; snapped: Coord }
  | { status: "FueraDeRed"; nearest_cm: number | null };
export interface CellAccess { cell: string; min_cost_ms: number | null }
"#;

/// Coordenada en grados × 10⁷.
#[derive(Clone, Copy, Debug, Serialize, Deserialize)]
struct Coord {
    lat_e7: i32,
    lon_e7: i32,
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

#[derive(Deserialize)]
struct RestrictionIn {
    segment_id: i64,
    kind: String,
    factor_permille: Option<u32>,
    desde: i64,
    hasta: i64,
}

#[derive(Serialize)]
struct Info {
    format_version: u32,
    node_count: u32,
    edge_count: u32,
    osm_snapshot_unix: i64,
    source_sha256: String,
    engine_version: String,
}

#[derive(Serialize)]
struct Leg {
    segment_id: i64,
    length_cm: u32,
    cost_ms: u64,
}

#[derive(Serialize)]
struct TraversedOut {
    segment_id: i64,
    from_osm: i64,
    to_osm: i64,
}

#[derive(Serialize)]
#[serde(tag = "status")]
enum RouteOut {
    #[serde(rename = "ok")]
    Ok {
        nodes_osm: Vec<i64>,
        segments: Vec<i64>,
        start: Option<Leg>,
        end: Option<Leg>,
        cost_ms: u64,
        length_cm: u64,
        geometry: Vec<Coord>,
        traversed: Vec<TraversedOut>,
    },
    SinRuta,
    OrigenFueraDeRed {
        nearest_cm: Option<u32>,
    },
    DestinoFueraDeRed {
        nearest_cm: Option<u32>,
    },
}

#[derive(Serialize)]
#[serde(tag = "status")]
enum SnapOut {
    #[serde(rename = "ok")]
    Ok {
        segment_id: i64,
        edge_from_osm: i64,
        edge_to_osm: i64,
        offset_cm: u32,
        distance_cm: u32,
        snapped: Coord,
    },
    FueraDeRed {
        nearest_cm: Option<u32>,
    },
}

#[derive(Serialize)]
struct CellOut {
    cell: String,
    min_cost_ms: Option<u64>,
}

fn error(code: &str, message: impl AsRef<str>) -> JsValue {
    let e = js_sys::Error::new(message.as_ref());
    e.set_name("AlertaError");
    // Un objeto `Error` recién creado siempre acepta propiedades propias.
    let _ = js_sys::Reflect::set(&e, &JsValue::from_str("code"), &JsValue::from_str(code));
    e.into()
}

fn to_js<T: Serialize>(value: &T) -> Result<JsValue, JsValue> {
    value
        .serialize(&serde_wasm_bindgen::Serializer::json_compatible())
        .map_err(|e| error("InvalidArgument", e.to_string()))
}

fn from_js<T: for<'de> Deserialize<'de>>(value: JsValue, what: &str) -> Result<T, JsValue> {
    serde_wasm_bindgen::from_value(value)
        .map_err(|e| error("InvalidArgument", format!("{what}: {e}")))
}

/// Entero exacto desde un `number` de JS.
fn int(value: f64, what: &str) -> Result<i64, JsValue> {
    const MAX_SAFE: f64 = 9_007_199_254_740_991.0;
    if value.is_finite() && value.fract() == 0.0 && value.abs() <= MAX_SAFE {
        Ok(value as i64)
    } else {
        Err(error(
            "InvalidArgument",
            format!("{what}: {value} no es un entero exacto"),
        ))
    }
}

fn uint32(value: f64, what: &str) -> Result<u32, JsValue> {
    u32::try_from(int(value, what)?)
        .map_err(|_| error("InvalidArgument", format!("{what}: {value} fuera de rango")))
}

fn algorithm(name: &str) -> Result<Algorithm, JsValue> {
    match name {
        "dijkstra" => Ok(Algorithm::Dijkstra),
        "astar" => Ok(Algorithm::AStar),
        a => Err(error(
            "InvalidArgument",
            format!("algoritmo desconocido: {a}"),
        )),
    }
}

fn leg(l: Option<AccessLeg>) -> Option<Leg> {
    l.map(|l| Leg {
        segment_id: l.segment_id,
        length_cm: l.length_cm,
        cost_ms: l.cost_ms,
    })
}

struct Engine {
    graph: CoreGraph,
    snap: SnapIndex,
    cells9: OnceCell<NodeCells>,
}

impl Engine {
    fn node(&self, osm_id: i64) -> Result<u32, JsValue> {
        self.graph.node_index(osm_id).ok_or_else(|| {
            error(
                "UnknownNode",
                format!("el nodo OSM {osm_id} no está en el grafo"),
            )
        })
    }

    fn snap_point(&self, p: Coord, max_cm: u32) -> Result<Result<Snap, Option<u32>>, JsValue> {
        match self.snap.snap(&self.graph, p.into(), max_cm) {
            Ok(s) => Ok(Ok(s)),
            Err(SnapError::FueraDeRed { nearest_cm }) => Ok(Err(nearest_cm)),
            Err(SnapError::InvalidCoord) => Err(error("InvalidCoord", "coordenada inválida")),
        }
    }

    fn route_out(&self, r: Result<Route, RouteError>) -> Result<RouteOut, JsValue> {
        match r {
            Ok(r) => Ok(RouteOut::Ok {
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
                    .map(|t| TraversedOut {
                        segment_id: t.segment_id,
                        from_osm: t.from_osm,
                        to_osm: t.to_osm,
                    })
                    .collect(),
            }),
            Err(RouteError::SinRuta) => Ok(RouteOut::SinRuta),
            Err(e) => Err(error("InvalidArgument", e.to_string())),
        }
    }

    fn aggregate(&self, resolution: h3o::Resolution, costs: &[Option<u64>]) -> Vec<CellAccess> {
        if resolution == alerta_core::ACCESS_H3_RESOLUTION {
            self.cells9
                .get_or_init(|| NodeCells::new(&self.graph, resolution))
                .aggregate(costs)
        } else {
            NodeCells::new(&self.graph, resolution).aggregate(costs)
        }
    }
}

/// Grafo vial cargado con su índice de ajuste a la red.
#[wasm_bindgen]
pub struct Graph {
    engine: Rc<Engine>,
}

/// Restricciones (`Bloqueo`, `Penalizacion`) resueltas para un grafo y un instante.
#[wasm_bindgen]
pub struct Restrictions {
    engine: Rc<Engine>,
    active: ActiveRestrictions,
}

#[wasm_bindgen]
impl Restrictions {
    /// `IdTramo` de restricciones que no están en el grafo (se ignoran).
    #[wasm_bindgen(js_name = unknownSegments, unchecked_return_type = "number[]")]
    pub fn unknown_segments(&self) -> Result<JsValue, JsValue> {
        to_js(&self.active.unknown_segments())
    }
}

impl Graph {
    fn restrictions_for<'a>(&self, r: &'a Restrictions) -> Result<&'a ActiveRestrictions, JsValue> {
        if Rc::ptr_eq(&r.engine, &self.engine) {
            Ok(&r.active)
        } else {
            Err(error(
                "GraphMismatch",
                "las restricciones se resolvieron para otro grafo",
            ))
        }
    }
}

#[wasm_bindgen]
impl Graph {
    /// Carga el archivo de grafo v1 (`alerta-core/FORMAT.md`).
    #[wasm_bindgen(js_name = fromBytes)]
    pub fn from_bytes(bytes: &[u8]) -> Result<Graph, JsValue> {
        let graph =
            CoreGraph::from_bytes(bytes).map_err(|e| error("FormatError", e.to_string()))?;
        let snap = SnapIndex::new(&graph);
        Ok(Self {
            engine: Rc::new(Engine {
                graph,
                snap,
                cells9: OnceCell::new(),
            }),
        })
    }

    /// Metadatos del grafo.
    #[wasm_bindgen(unchecked_return_type = "GraphInfo")]
    pub fn info(&self) -> Result<JsValue, JsValue> {
        let g = &self.engine.graph;
        let meta = g.meta();
        to_js(&Info {
            format_version: FORMAT_VERSION,
            node_count: g.node_count(),
            edge_count: g.edge_count(),
            osm_snapshot_unix: meta.osm_snapshot_unix,
            source_sha256: meta
                .source_sha256
                .iter()
                .map(|b| format!("{b:02x}"))
                .collect(),
            engine_version: meta.engine_version.clone(),
        })
    }

    /// Conjunto vacío de restricciones para este grafo (red libre).
    pub fn unrestricted(&self) -> Restrictions {
        Restrictions {
            engine: Rc::clone(&self.engine),
            active: ActiveRestrictions::none(),
        }
    }

    /// Resuelve las restricciones vigentes en `t` (segundos Unix).
    pub fn restrictions(
        &self,
        #[wasm_bindgen(unchecked_param_type = "Restriction[]")] items: JsValue,
        t: f64,
    ) -> Result<Restrictions, JsValue> {
        let t = int(t, "t")?;
        let raw: Vec<RestrictionIn> = from_js(items, "restricciones")?;
        let mut list = Vec::with_capacity(raw.len());
        for (i, r) in raw.into_iter().enumerate() {
            let kind = match (r.kind.as_str(), r.factor_permille) {
                ("Bloqueo", _) => RestrictionKind::Bloqueo,
                ("Penalizacion", Some(factor_permille)) => {
                    RestrictionKind::Penalizacion { factor_permille }
                }
                ("Penalizacion", None) => {
                    return Err(error(
                        "InvalidArgument",
                        format!("restricción {i}: falta factor_permille"),
                    ));
                }
                (k, _) => {
                    return Err(error(
                        "InvalidArgument",
                        format!("restricción {i}: tipo desconocido {k}"),
                    ));
                }
            };
            list.push(CoreRestriction {
                segment_id: r.segment_id,
                kind,
                desde: r.desde,
                hasta: r.hasta,
            });
        }
        let active = ActiveRestrictions::new(&self.engine.graph, &list, t)
            .map_err(|e| error("InvalidRestriction", e.to_string()))?;
        Ok(Restrictions {
            engine: Rc::clone(&self.engine),
            active,
        })
    }

    /// Ruta entre dos nodos por su ID OSM.
    #[wasm_bindgen(js_name = routeNodes, unchecked_return_type = "RouteResult")]
    pub fn route_nodes(
        &self,
        from_osm: f64,
        to_osm: f64,
        #[wasm_bindgen(unchecked_param_type = "Algorithm")] algorithm_name: &str,
        restrictions: &Restrictions,
    ) -> Result<JsValue, JsValue> {
        let r = self.restrictions_for(restrictions)?;
        let alg = algorithm(algorithm_name)?;
        let e = &self.engine;
        let from = e.node(int(from_osm, "fromOsm")?)?;
        let to = e.node(int(to_osm, "toOsm")?)?;
        to_js(&e.route_out(route_nodes(&e.graph, from, to, r, alg))?)
    }

    /// Ruta entre dos puntos ajustados a `maxSnapCm` o menos, con tramos de acceso. Si
    /// un extremo queda fuera de la red, `nearest_cm` da su distancia al tramo más
    /// cercano.
    #[wasm_bindgen(js_name = routePoints, unchecked_return_type = "RouteResult")]
    pub fn route_points(
        &self,
        #[wasm_bindgen(unchecked_param_type = "Coord")] from: JsValue,
        #[wasm_bindgen(unchecked_param_type = "Coord")] to: JsValue,
        max_snap_cm: f64,
        #[wasm_bindgen(unchecked_param_type = "Algorithm")] algorithm_name: &str,
        restrictions: &Restrictions,
    ) -> Result<JsValue, JsValue> {
        let r = self.restrictions_for(restrictions)?;
        let alg = algorithm(algorithm_name)?;
        let from: Coord = from_js(from, "from")?;
        let to: Coord = from_js(to, "to")?;
        let max = uint32(max_snap_cm, "maxSnapCm")?;
        let e = &self.engine;
        let so = match e.snap_point(from, max)? {
            Ok(s) => s,
            Err(nearest_cm) => return to_js(&RouteOut::OrigenFueraDeRed { nearest_cm }),
        };
        let sd = match e.snap_point(to, max)? {
            Ok(s) => s,
            Err(nearest_cm) => return to_js(&RouteOut::DestinoFueraDeRed { nearest_cm }),
        };
        to_js(&e.route_out(route_snapped(&e.graph, &so, &sd, r, alg))?)
    }

    /// Ajusta `point` al tramo más cercano a `maxDistanceCm` o menos.
    #[wasm_bindgen(unchecked_return_type = "SnapResult")]
    pub fn snap(
        &self,
        #[wasm_bindgen(unchecked_param_type = "Coord")] point: JsValue,
        max_distance_cm: f64,
    ) -> Result<JsValue, JsValue> {
        let p: Coord = from_js(point, "point")?;
        let max = uint32(max_distance_cm, "maxDistanceCm")?;
        let e = &self.engine;
        let out = match e.snap_point(p, max)? {
            Ok(s) => SnapOut::Ok {
                segment_id: s.segment_id,
                edge_from_osm: e.graph.node_osm_id(e.graph.edge_source(s.edge)),
                edge_to_osm: e.graph.node_osm_id(e.graph.edge_target(s.edge)),
                offset_cm: s.offset_cm,
                distance_cm: s.distance_cm,
                snapped: s.snapped.into(),
            },
            Err(nearest_cm) => SnapOut::FueraDeRed { nearest_cm },
        };
        to_js(&out)
    }

    /// Geometría del tramo `segmentId` para dibujarlo: una polilínea por arista del tramo
    /// (grados × 10⁷), en orden creciente de índice de arista; de cada par de aristas
    /// gemelas (doble sentido) sale solo la de menor índice. `[]` si el tramo no está en
    /// el grafo.
    #[wasm_bindgen(js_name = segmentGeometry, unchecked_return_type = "Coord[][]")]
    pub fn segment_geometry(&self, segment_id: f64) -> Result<JsValue, JsValue> {
        let id = int(segment_id, "segmentId")?;
        let g = &self.engine.graph;
        let lines: Vec<Vec<Coord>> = g
            .edges_of_segment(id)
            .filter(|&e| g.edge_twin(e).is_none_or(|t| e < t))
            .map(|e| g.edge_polyline(e).into_iter().map(Coord::from).collect())
            .collect();
        to_js(&lines)
    }

    /// Costo mínimo (ms) por celda H3 desde nodos (ID OSM) y puntos de origen. Un
    /// punto de origen fuera de la red lanza `FueraDeRed`.
    #[wasm_bindgen(unchecked_return_type = "CellAccess[]")]
    pub fn accessibility(
        &self,
        #[wasm_bindgen(unchecked_param_type = "number[]")] origins_osm: JsValue,
        #[wasm_bindgen(unchecked_param_type = "Coord[]")] origin_points: JsValue,
        max_snap_cm: f64,
        resolution: u8,
        restrictions: &Restrictions,
    ) -> Result<JsValue, JsValue> {
        let r = self.restrictions_for(restrictions)?;
        let ids: Vec<i64> = from_js(origins_osm, "originsOsm")?;
        let pts: Vec<Coord> = from_js(origin_points, "originPoints")?;
        let max = uint32(max_snap_cm, "maxSnapCm")?;
        let res = h3o::Resolution::try_from(resolution).map_err(|_| {
            error(
                "InvalidArgument",
                format!("resolución H3 inválida: {resolution}"),
            )
        })?;
        let e = &self.engine;
        let mut origins = Vec::with_capacity(ids.len() + pts.len());
        for id in ids {
            origins.push(AccessOrigin::Node(e.node(id)?));
        }
        for (i, p) in pts.into_iter().enumerate() {
            match e.snap_point(p, max)? {
                Ok(s) => origins.push(AccessOrigin::Snapped(s)),
                Err(nearest) => {
                    return Err(error(
                        "FueraDeRed",
                        format!("origen {i} fuera de la red (más cercano: {nearest:?} cm)"),
                    ));
                }
            }
        }
        let costs = multi_source_costs(&e.graph, &origins, r)
            .map_err(|err| error("InvalidArgument", err.to_string()))?;
        let cells: Vec<CellOut> = e
            .aggregate(res, &costs)
            .into_iter()
            .map(|c| CellOut {
                cell: format!("{:x}", c.cell),
                min_cost_ms: c.min_cost_ms,
            })
            .collect();
        to_js(&cells)
    }
}

/// DBSCAN sobre puntos WGS84 medidos en UTM 20S: etiqueta de grupo por punto o
/// `null` (ruido).
#[wasm_bindgen(unchecked_return_type = "(number | null)[]")]
pub fn dbscan(
    #[wasm_bindgen(unchecked_param_type = "Coord[]")] points: JsValue,
    eps_m: f64,
    min_points: u32,
) -> Result<JsValue, JsValue> {
    let pts: Vec<Coord> = from_js(points, "points")?;
    let coords: Vec<CoreCoord> = pts.into_iter().map(Into::into).collect();
    let labels = core_dbscan(&coords, eps_m, min_points as usize).map_err(|e| match e {
        DbscanError::InvalidCoord(_) => error("InvalidCoord", e.to_string()),
        _ => error("InvalidArgument", e.to_string()),
    })?;
    to_js(&labels)
}

/// Versión del paquete.
#[wasm_bindgen]
pub fn version() -> String {
    env!("CARGO_PKG_VERSION").to_owned()
}
