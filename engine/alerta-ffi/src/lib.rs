//! ABI C de `alerta-core` para .NET (PT-56).
//!
//! La API llama a estas funciones por P/Invoke; `build.rs` genera las declaraciones
//! de C# con `csbindgen` (`engine/bindings/dotnet/AlertaCore.Native/NativeMethods.g.cs`)
//! y `engine/bindings/dotnet/AlertaCore` las envuelve con `SafeHandle`.
//!
//! # Contrato
//!
//! - Toda función falible devuelve un [`AlertaStatus`]. `ALERTA_OK` (0) es éxito;
//!   `SinRuta` y `FueraDeRed` son resultados explícitos, no errores internos.
//! - Ante cualquier estado distinto de `Ok`, [`alerta_last_error_message`] devuelve
//!   el detalle (por hilo; cada llamada lo reemplaza).
//! - Los objetos opacos ([`AlertaGraph`], [`AlertaRestrictions`]) y los resultados con
//!   memoria propia ([`AlertaRoute`], [`AlertaCellArray`], cadenas) los libera quien
//!   llama con su función `*_free`. Liberar un puntero nulo no hace nada.
//! - Ningún pánico cruza el límite: cada función corre bajo `catch_unwind` y devuelve
//!   [`AlertaStatus::Panic`].
//! - Un [`AlertaGraph`] es inmutable y se puede usar desde varios hilos a la vez; las
//!   restricciones también. Liberar un objeto mientras otro hilo lo usa es error de
//!   quien llama (los `SafeHandle` de .NET lo evitan).
//! - Las restricciones se resuelven para un grafo y un instante; usarlas con otro
//!   grafo devuelve [`AlertaStatus::GraphMismatch`].
#![deny(unsafe_op_in_unsafe_fn)]

use std::cell::RefCell;
use std::ffi::{CString, c_char};
use std::panic::{AssertUnwindSafe, catch_unwind};
use std::ptr;
use std::sync::{Arc, OnceLock};

use alerta_core::access::NodeCells;
use alerta_core::stats::{DbscanError, GiStarError, dbscan, gi_star};
use alerta_core::{
    AccessLeg, AccessOrigin, ActiveRestrictions, Algorithm, CellAccess, Coord, FORMAT_VERSION,
    Graph, Restriction, RestrictionKind, Route, RouteError, Snap, SnapError, SnapIndex,
    TraversedSegment, multi_source_costs, route_nodes, route_snapped,
};

/// Algoritmo Dijkstra.
pub const ALERTA_ALGORITHM_DIJKSTRA: u32 = 0;
/// Algoritmo A* (mismo costo que Dijkstra).
pub const ALERTA_ALGORITHM_ASTAR: u32 = 1;
/// Restricción `Bloqueo`: quita las aristas del tramo.
pub const ALERTA_RESTRICTION_BLOQUEO: u32 = 0;
/// Restricción `Penalizacion`: multiplica el costo por `factor_permille / 1000`.
pub const ALERTA_RESTRICTION_PENALIZACION: u32 = 1;
/// Resolución H3 de accesibilidad del contrato (sección 7).
pub const ALERTA_ACCESS_H3_RESOLUTION: u8 = 9;
/// Etiqueta DBSCAN de ruido.
pub const ALERTA_DBSCAN_NOISE: i64 = -1;
/// `k` máximo de [`alerta_h3_grid_disk`] (331 celdas como mucho).
pub const ALERTA_H3_GRID_DISK_MAX_K: u32 = 10;
/// Cantidad máxima de celdas devueltas por [`alerta_h3_cells_in_bbox`].
pub const ALERTA_H3_BBOX_MAX_CELLS: usize = 50_000;
/// Máximo de vértices del contorno de una celda H3 ([`alerta_h3_cell_boundary`]).
pub const ALERTA_H3_MAX_BOUNDARY: usize = 10;
/// Máximo de anillos de vecindad de [`alerta_gi_star`].
pub const ALERTA_GI_STAR_MAX_RINGS: u32 = 10;

/// Estado de una llamada.
#[repr(i32)]
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum AlertaStatus {
    /// Éxito.
    Ok = 0,
    /// No existe camino con las restricciones vigentes.
    SinRuta = 1,
    /// El punto no está a la distancia máxima de ningún tramo.
    FueraDeRed = 2,
    /// El origen de la ruta no se pudo ajustar a la red.
    OrigenFueraDeRed = 3,
    /// El destino de la ruta no se pudo ajustar a la red.
    DestinoFueraDeRed = 4,
    /// Un puntero obligatorio es nulo.
    NullArgument = 10,
    /// Argumento inválido (algoritmo, tipo de restricción, resolución, parámetros).
    InvalidArgument = 11,
    /// El archivo de grafo es inválido (ver `alerta-core/FORMAT.md`).
    FormatError = 12,
    /// Restricción inválida (penalización con factor menor a 1000).
    InvalidRestriction = 13,
    /// El ID de nodo OSM no existe en el grafo.
    UnknownNode = 14,
    /// Coordenada fuera de rango.
    InvalidCoord = 15,
    /// Las restricciones se resolvieron para otro grafo.
    GraphMismatch = 16,
    /// El búfer de salida es chico; `*out_len` lleva la cantidad necesaria.
    BufferTooSmall = 17,
    /// El valor no es un índice de celda H3 válido.
    InvalidCell = 18,
    /// Pánico interno atrapado en el límite (error del motor).
    Panic = 99,
}

/// Coordenada WGS84 en grados × 10⁷.
#[repr(C)]
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct AlertaCoord {
    /// Latitud × 10⁷.
    pub lat_e7: i32,
    /// Longitud × 10⁷.
    pub lon_e7: i32,
}

/// Restricción de entrada.
#[repr(C)]
#[derive(Clone, Copy, Debug)]
pub struct AlertaRestriction {
    /// `IdTramo`.
    pub segment_id: i64,
    /// `ALERTA_RESTRICTION_BLOQUEO` o `ALERTA_RESTRICTION_PENALIZACION`.
    pub kind: u32,
    /// Factor en milésimas (≥ 1000); se ignora en un bloqueo.
    pub factor_permille: u32,
    /// Inicio de vigencia (segundos Unix, incluido).
    pub desde: i64,
    /// Fin de vigencia (segundos Unix, excluido).
    pub hasta: i64,
}

/// Metadatos del grafo cargado.
#[repr(C)]
#[derive(Clone, Copy, Debug)]
pub struct AlertaGraphInfo {
    /// Versión del formato del archivo de grafo.
    pub format_version: u32,
    /// Cantidad de nodos.
    pub node_count: u32,
    /// Cantidad de aristas dirigidas.
    pub edge_count: u32,
    /// Fecha de la instantánea OSM (segundos Unix).
    pub osm_snapshot_unix: i64,
    /// SHA-256 del `.osm.pbf` de origen.
    pub source_sha256: [u8; 32],
    /// Versión del motor que escribió el archivo (UTF-8 rellenado con NUL).
    pub engine_version: [u8; 32],
}

/// Tramo de acceso de una ruta entre puntos.
#[repr(C)]
#[derive(Clone, Copy, Debug, Default)]
pub struct AlertaLeg {
    /// 1 si el tramo existe, 0 si no.
    pub present: u8,
    /// `IdTramo`.
    pub segment_id: i64,
    /// Longitud recorrida en cm.
    pub length_cm: u32,
    /// Costo en ms.
    pub cost_ms: u64,
}

/// Tramo recorrido por una ruta con su sentido: la arista va de `from_osm` a
/// `to_osm` (en un tramo de acceso o directo se recorre solo una parte).
#[repr(C)]
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct AlertaTraversedSegment {
    /// `IdTramo`.
    pub segment_id: i64,
    /// ID OSM del nodo de origen de la arista recorrida.
    pub from_osm: i64,
    /// ID OSM del nodo de destino de la arista recorrida.
    pub to_osm: i64,
}

/// Distancia a la red de un punto de ruta que no se pudo ajustar
/// (`OrigenFueraDeRed`/`DestinoFueraDeRed`).
#[repr(C)]
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub struct AlertaOffNetwork {
    /// 1 si hay un tramo más cercano (`nearest_cm` válido).
    pub has_nearest: u8,
    /// Distancia al tramo más cercano en cm.
    pub nearest_cm: u32,
}

/// Ruta calculada. La libera [`alerta_route_free`].
#[repr(C)]
#[derive(Debug)]
pub struct AlertaRoute {
    /// IDs OSM de los nodos recorridos.
    pub nodes_osm: *mut i64,
    /// Cantidad de nodos.
    pub nodes_len: usize,
    /// `IdTramo` en orden: acceso inicial, cada arista y acceso final.
    pub segments: *mut i64,
    /// Cantidad de tramos.
    pub segments_len: usize,
    /// Acceso desde el punto de origen.
    pub start: AlertaLeg,
    /// Acceso hasta el punto de destino.
    pub end: AlertaLeg,
    /// Costo total en ms.
    pub cost_ms: u64,
    /// Longitud total en cm.
    pub length_cm: u64,
    /// Polilínea completa en el orden de recorrido (grados × 10⁷): desde el punto de
    /// origen ajustado (o el nodo de origen) hasta el punto de destino ajustado (o el
    /// nodo de destino), sin vértices consecutivos repetidos.
    pub geometry: *mut AlertaCoord,
    /// Cantidad de vértices.
    pub geometry_len: usize,
    /// Tramos recorridos en orden con su sentido (mismos `IdTramo` que `segments`).
    pub traversed: *mut AlertaTraversedSegment,
    /// Cantidad de tramos recorridos.
    pub traversed_len: usize,
}

/// Resultado del ajuste a la red.
#[repr(C)]
#[derive(Clone, Copy, Debug, Default)]
pub struct AlertaSnap {
    /// `IdTramo` del tramo ajustado.
    pub segment_id: i64,
    /// ID OSM del nodo de origen de la arista.
    pub edge_from_osm: i64,
    /// ID OSM del nodo de destino de la arista.
    pub edge_to_osm: i64,
    /// Distancia en cm desde el origen de la arista hasta el punto ajustado.
    pub offset_cm: u32,
    /// Distancia en cm del punto a la red.
    pub distance_cm: u32,
    /// Punto ajustado (latitud × 10⁷).
    pub snapped_lat_e7: i32,
    /// Punto ajustado (longitud × 10⁷).
    pub snapped_lon_e7: i32,
    /// Con `FueraDeRed`: 1 si hay un tramo más cercano (`nearest_cm` válido).
    pub has_nearest: u8,
    /// Con `FueraDeRed`: distancia al tramo más cercano en cm.
    pub nearest_cm: u32,
}

/// Costo mínimo por celda H3.
#[repr(C)]
#[derive(Clone, Copy, Debug)]
pub struct AlertaCellAccess {
    /// Índice H3.
    pub cell: u64,
    /// 1 si la celda es alcanzable (`min_cost_ms` válido).
    pub reachable: u8,
    /// Costo mínimo en ms.
    pub min_cost_ms: u64,
}

/// Celdas de accesibilidad ordenadas por índice. La libera [`alerta_cells_free`].
#[repr(C)]
#[derive(Debug)]
pub struct AlertaCellArray {
    /// Celdas.
    pub items: *mut AlertaCellAccess,
    /// Cantidad de celdas.
    pub len: usize,
}

/// Resultado de Getis-Ord Gi* por celda ([`alerta_gi_star`]).
#[repr(C)]
#[derive(Clone, Copy, Debug, Default, PartialEq)]
pub struct AlertaGiStar {
    /// Índice H3.
    pub cell: u64,
    /// Valor observado.
    pub value: f64,
    /// Vecinos dentro del área de estudio (incluida la celda).
    pub neighbors: u32,
    /// 1 si `z` y `p` están definidos (si no, valen 0).
    pub has_z: u8,
    /// Puntaje z `G*_i`.
    pub z: f64,
    /// Valor p bilateral.
    pub p: f64,
}

/// Grafo cargado con su índice de ajuste (opaco).
pub struct AlertaGraph {
    engine: Arc<Engine>,
}

/// Restricciones resueltas para un grafo y un instante (opaco).
pub struct AlertaRestrictions {
    engine: Arc<Engine>,
    active: ActiveRestrictions,
}

struct Engine {
    graph: Graph,
    snap: SnapIndex,
    cells9: OnceLock<NodeCells>,
}

impl Engine {
    /// Agrega costos por celda; las celdas de la resolución del contrato se calculan
    /// una sola vez por grafo (Mesa de escenarios).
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

thread_local! {
    static LAST_ERROR: RefCell<Option<CString>> = const { RefCell::new(None) };
}

struct Failure(AlertaStatus, String);

type Outcome = Result<AlertaStatus, Failure>;

fn fail<T>(status: AlertaStatus, message: impl Into<String>) -> Result<T, Failure> {
    Err(Failure(status, message.into()))
}

fn set_error(message: String) {
    let c = CString::new(message.replace('\0', " ")).unwrap_or_default();
    LAST_ERROR.with(|e| *e.borrow_mut() = Some(c));
}

/// Corre `f` sin dejar que un pánico cruce la ABI y registra el mensaje de error.
fn guard(f: impl FnOnce() -> Outcome) -> AlertaStatus {
    LAST_ERROR.with(|e| *e.borrow_mut() = None);
    match catch_unwind(AssertUnwindSafe(f)) {
        Ok(Ok(AlertaStatus::Ok)) => AlertaStatus::Ok,
        Ok(Ok(status)) => {
            set_error(format!("{status:?}"));
            status
        }
        Ok(Err(Failure(status, message))) => {
            set_error(message);
            status
        }
        Err(payload) => {
            let msg = payload
                .downcast_ref::<&str>()
                .map(|s| (*s).to_owned())
                .or_else(|| payload.downcast_ref::<String>().cloned())
                .unwrap_or_else(|| "pánico sin mensaje".to_owned());
            set_error(format!("pánico interno de alerta-core: {msg}"));
            AlertaStatus::Panic
        }
    }
}

/// Vista de `len` elementos desde `ptr`; con `len == 0` acepta un puntero nulo.
///
/// # Safety
///
/// Si `len > 0`, `ptr` debe apuntar a `len` valores `T` inicializados, alineados y
/// válidos (sin escrituras concurrentes) durante `'a`.
unsafe fn slice<'a, T>(ptr: *const T, len: usize, name: &str) -> Result<&'a [T], Failure> {
    if len == 0 {
        return Ok(&[]);
    }
    if ptr.is_null() {
        return fail(AlertaStatus::NullArgument, format!("{name} es nulo"));
    }
    // SAFETY: `ptr` no es nulo y quien llama garantiza `len` elementos válidos y
    // alineados durante `'a` (contrato de esta función).
    Ok(unsafe { std::slice::from_raw_parts(ptr, len) })
}

/// # Safety
///
/// `graph` debe ser nulo o un puntero devuelto por [`alerta_graph_load`] y aún no
/// liberado.
unsafe fn graph_ref<'a>(graph: *const AlertaGraph) -> Result<&'a Arc<Engine>, Failure> {
    // SAFETY: por contrato `graph` es nulo o apunta a un `AlertaGraph` vivo.
    match unsafe { graph.as_ref() } {
        Some(g) => Ok(&g.engine),
        None => fail(AlertaStatus::NullArgument, "graph es nulo"),
    }
}

/// # Safety
///
/// `restrictions` debe ser nulo o un puntero devuelto por [`alerta_restrictions_new`]
/// y aún no liberado.
unsafe fn restrictions_for<'a>(
    engine: &Arc<Engine>,
    restrictions: *const AlertaRestrictions,
    none: &'a ActiveRestrictions,
) -> Result<&'a ActiveRestrictions, Failure> {
    // SAFETY: por contrato `restrictions` es nulo o apunta a restricciones vivas.
    match unsafe { restrictions.as_ref() } {
        None => Ok(none),
        Some(r) if Arc::ptr_eq(&r.engine, engine) => Ok(&r.active),
        Some(_) => fail(
            AlertaStatus::GraphMismatch,
            "las restricciones se resolvieron para otro grafo",
        ),
    }
}

/// Escribe `value` en `out`.
///
/// # Safety
///
/// `out` debe ser nulo o válido para escribir un `T` alineado.
unsafe fn write_out<T>(out: *mut T, value: T, name: &str) -> Result<(), Failure> {
    if out.is_null() {
        return fail(AlertaStatus::NullArgument, format!("{name} es nulo"));
    }
    // SAFETY: `out` no es nulo y quien llama garantiza que es válido y alineado; se
    // usa `write` para no soltar un valor previo sin inicializar.
    unsafe { out.write(value) };
    Ok(())
}

fn algorithm(value: u32) -> Result<Algorithm, Failure> {
    match value {
        ALERTA_ALGORITHM_DIJKSTRA => Ok(Algorithm::Dijkstra),
        ALERTA_ALGORITHM_ASTAR => Ok(Algorithm::AStar),
        v => fail(
            AlertaStatus::InvalidArgument,
            format!("algoritmo desconocido: {v}"),
        ),
    }
}

fn coord(c: AlertaCoord) -> Coord {
    Coord::new(c.lat_e7, c.lon_e7)
}

fn node(graph: &Graph, osm_id: i64) -> Result<u32, Failure> {
    graph.node_index(osm_id).map_or_else(
        || {
            fail(
                AlertaStatus::UnknownNode,
                format!("el nodo OSM {osm_id} no está en el grafo"),
            )
        },
        Ok,
    )
}

fn snap_point(
    e: &Engine,
    point: AlertaCoord,
    max_cm: u32,
    off_network: AlertaStatus,
    what: &str,
) -> Result<Snap, Failure> {
    match e.snap.snap(&e.graph, coord(point), max_cm) {
        Ok(s) => Ok(s),
        Err(SnapError::InvalidCoord) => fail(
            AlertaStatus::InvalidCoord,
            format!("{what}: coordenada inválida"),
        ),
        Err(err @ SnapError::FueraDeRed { .. }) => fail(off_network, format!("{what}: {err}")),
    }
}

/// Ajusta un extremo de ruta: `Ok(Err(nearest_cm))` si queda fuera de la red.
fn snap_route_point(
    e: &Engine,
    point: AlertaCoord,
    max_cm: u32,
    what: &str,
) -> Result<Result<Snap, Option<u32>>, Failure> {
    match e.snap.snap(&e.graph, coord(point), max_cm) {
        Ok(s) => Ok(Ok(s)),
        Err(SnapError::FueraDeRed { nearest_cm }) => Ok(Err(nearest_cm)),
        Err(SnapError::InvalidCoord) => fail(
            AlertaStatus::InvalidCoord,
            format!("{what}: coordenada inválida"),
        ),
    }
}

fn traversed(t: TraversedSegment) -> AlertaTraversedSegment {
    AlertaTraversedSegment {
        segment_id: t.segment_id,
        from_osm: t.from_osm,
        to_osm: t.to_osm,
    }
}

fn leg(l: Option<AccessLeg>) -> AlertaLeg {
    l.map_or_else(AlertaLeg::default, |l| AlertaLeg {
        present: 1,
        segment_id: l.segment_id,
        length_cm: l.length_cm,
        cost_ms: l.cost_ms,
    })
}

fn boxed<T>(v: Vec<T>) -> (*mut T, usize) {
    let b = v.into_boxed_slice();
    let len = b.len();
    (Box::into_raw(b).cast::<T>(), len)
}

/// # Safety
///
/// `(ptr, len)` debe venir de [`boxed`] y no haberse liberado.
unsafe fn unboxed<T>(ptr: *mut T, len: usize) {
    if !ptr.is_null() {
        // SAFETY: `ptr`/`len` son exactamente los de un `Box<[T]>` creado por `boxed`
        // y no liberado (contrato de esta función).
        drop(unsafe { Box::from_raw(ptr::slice_from_raw_parts_mut(ptr, len)) });
    }
}

/// # Safety
///
/// `out` debe ser nulo o válido para escribir un puntero.
unsafe fn deliver_route(
    graph: &Graph,
    result: Result<Route, RouteError>,
    out: *mut *mut AlertaRoute,
) -> Outcome {
    match result {
        Ok(r) => {
            let (nodes_osm, nodes_len) = boxed(r.node_osm_ids(graph));
            let (segments, segments_len) = boxed(r.segment_ids(graph));
            let (geometry, geometry_len) = boxed(
                r.geometry
                    .iter()
                    .map(|c| AlertaCoord {
                        lat_e7: c.lat_e7,
                        lon_e7: c.lon_e7,
                    })
                    .collect(),
            );
            let (traversed, traversed_len) = boxed(
                r.traversed_segments(graph)
                    .into_iter()
                    .map(traversed)
                    .collect(),
            );
            let route = Box::into_raw(Box::new(AlertaRoute {
                nodes_osm,
                nodes_len,
                segments,
                segments_len,
                start: leg(r.start),
                end: leg(r.end),
                cost_ms: r.cost_ms,
                length_cm: r.length_cm,
                geometry,
                geometry_len,
                traversed,
                traversed_len,
            }));
            // SAFETY: `out` es nulo o válido por contrato de esta función.
            if let Err(e) = unsafe { write_out(out, route, "out") } {
                // SAFETY: `route` se acaba de crear con `Box::into_raw` y no salió.
                unsafe { alerta_route_free(route) };
                return Err(e);
            }
            Ok(AlertaStatus::Ok)
        }
        Err(RouteError::SinRuta) => Ok(AlertaStatus::SinRuta),
        Err(e) => fail(AlertaStatus::InvalidArgument, e.to_string()),
    }
}

/// Versión de `alerta-ffi` (cadena estática terminada en NUL; no liberar).
#[unsafe(no_mangle)]
pub extern "C" fn alerta_version() -> *const c_char {
    static VERSION: &str = concat!(env!("CARGO_PKG_VERSION"), "\0");
    VERSION.as_ptr().cast()
}

/// Mensaje del último error de este hilo, o nulo si la última llamada tuvo éxito.
/// Lo libera [`alerta_string_free`].
#[unsafe(no_mangle)]
pub extern "C" fn alerta_last_error_message() -> *mut c_char {
    catch_unwind(|| {
        LAST_ERROR.with(|e| {
            e.borrow()
                .as_ref()
                .map_or(ptr::null_mut(), |c| c.clone().into_raw())
        })
    })
    .unwrap_or(ptr::null_mut())
}

/// Libera una cadena devuelta por esta biblioteca.
///
/// # Safety
///
/// `s` debe ser nulo o una cadena devuelta por [`alerta_last_error_message`] y aún
/// no liberada.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn alerta_string_free(s: *mut c_char) {
    if !s.is_null() {
        // SAFETY: por contrato `s` viene de `CString::into_raw` y no se liberó.
        let _ = catch_unwind(AssertUnwindSafe(|| drop(unsafe { CString::from_raw(s) })));
    }
}

/// Carga un grafo desde los bytes del archivo de grafo v1 y construye su índice de
/// ajuste. Los bytes se copian; quien llama los puede liberar al volver.
///
/// # Safety
///
/// `bytes` debe apuntar a `len` bytes legibles (o ser nulo con `len == 0`) y `out`
/// debe ser válido para escribir un puntero.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn alerta_graph_load(
    bytes: *const u8,
    len: usize,
    out: *mut *mut AlertaGraph,
) -> AlertaStatus {
    guard(|| {
        // SAFETY: por contrato `bytes` apunta a `len` bytes legibles.
        let data = unsafe { slice(bytes, len, "bytes") }?;
        let graph = match Graph::from_bytes(data) {
            Ok(g) => g,
            Err(e) => return fail(AlertaStatus::FormatError, e.to_string()),
        };
        let snap = SnapIndex::new(&graph);
        let handle = Box::into_raw(Box::new(AlertaGraph {
            engine: Arc::new(Engine {
                graph,
                snap,
                cells9: OnceLock::new(),
            }),
        }));
        // SAFETY: por contrato `out` es válido para escribir un puntero.
        if let Err(e) = unsafe { write_out(out, handle, "out") } {
            // SAFETY: `handle` viene de `Box::into_raw` y no se entregó.
            unsafe { alerta_graph_free(handle) };
            return Err(e);
        }
        Ok(AlertaStatus::Ok)
    })
}

/// Libera un grafo. Las restricciones creadas con él siguen siendo válidas (lo
/// mantienen vivo) hasta que se liberen.
///
/// # Safety
///
/// `graph` debe ser nulo o un puntero de [`alerta_graph_load`] aún no liberado, sin
/// uso concurrente.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn alerta_graph_free(graph: *mut AlertaGraph) {
    if !graph.is_null() {
        // SAFETY: por contrato `graph` viene de `Box::into_raw` y no se liberó.
        let _ = catch_unwind(AssertUnwindSafe(|| drop(unsafe { Box::from_raw(graph) })));
    }
}

/// Metadatos del grafo.
///
/// # Safety
///
/// `graph` debe ser un grafo vivo y `out` válido para escribir un
/// [`AlertaGraphInfo`].
#[unsafe(no_mangle)]
pub unsafe extern "C" fn alerta_graph_info(
    graph: *const AlertaGraph,
    out: *mut AlertaGraphInfo,
) -> AlertaStatus {
    guard(|| {
        // SAFETY: por contrato `graph` es un grafo vivo.
        let e = unsafe { graph_ref(graph) }?;
        let meta = e.graph.meta();
        let mut engine_version = [0u8; 32];
        let v = meta.engine_version.as_bytes();
        let n = v.len().min(engine_version.len());
        engine_version[..n].copy_from_slice(&v[..n]);
        let info = AlertaGraphInfo {
            format_version: FORMAT_VERSION,
            node_count: e.graph.node_count(),
            edge_count: e.graph.edge_count(),
            osm_snapshot_unix: meta.osm_snapshot_unix,
            source_sha256: meta.source_sha256,
            engine_version,
        };
        // SAFETY: por contrato `out` es válido para escribir.
        unsafe { write_out(out, info, "out") }?;
        Ok(AlertaStatus::Ok)
    })
}

/// Resuelve las restricciones vigentes en `t` (segundos Unix) para `graph`. Los
/// tramos desconocidos se ignoran y se listan con
/// [`alerta_restrictions_unknown_segments`].
///
/// # Safety
///
/// `graph` debe ser un grafo vivo, `items` debe apuntar a `len` restricciones (o ser
/// nulo con `len == 0`) y `out` debe ser válido para escribir un puntero.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn alerta_restrictions_new(
    graph: *const AlertaGraph,
    items: *const AlertaRestriction,
    len: usize,
    t: i64,
    out: *mut *mut AlertaRestrictions,
) -> AlertaStatus {
    guard(|| {
        // SAFETY: por contrato `graph` es un grafo vivo.
        let e = unsafe { graph_ref(graph) }?;
        // SAFETY: por contrato `items` apunta a `len` restricciones.
        let raw = unsafe { slice(items, len, "items") }?;
        let mut list = Vec::with_capacity(raw.len());
        for (i, r) in raw.iter().enumerate() {
            let kind = match r.kind {
                ALERTA_RESTRICTION_BLOQUEO => RestrictionKind::Bloqueo,
                ALERTA_RESTRICTION_PENALIZACION => RestrictionKind::Penalizacion {
                    factor_permille: r.factor_permille,
                },
                k => {
                    return fail(
                        AlertaStatus::InvalidArgument,
                        format!("restricción {i}: tipo desconocido {k}"),
                    );
                }
            };
            list.push(Restriction {
                segment_id: r.segment_id,
                kind,
                desde: r.desde,
                hasta: r.hasta,
            });
        }
        let active = match ActiveRestrictions::new(&e.graph, &list, t) {
            Ok(a) => a,
            Err(err) => return fail(AlertaStatus::InvalidRestriction, err.to_string()),
        };
        let handle = Box::into_raw(Box::new(AlertaRestrictions {
            engine: Arc::clone(e),
            active,
        }));
        // SAFETY: por contrato `out` es válido para escribir un puntero.
        if let Err(err) = unsafe { write_out(out, handle, "out") } {
            // SAFETY: `handle` viene de `Box::into_raw` y no se entregó.
            unsafe { alerta_restrictions_free(handle) };
            return Err(err);
        }
        Ok(AlertaStatus::Ok)
    })
}

/// Libera restricciones.
///
/// # Safety
///
/// `restrictions` debe ser nulo o un puntero de [`alerta_restrictions_new`] aún no
/// liberado, sin uso concurrente.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn alerta_restrictions_free(restrictions: *mut AlertaRestrictions) {
    if !restrictions.is_null() {
        let _ = catch_unwind(AssertUnwindSafe(|| {
            // SAFETY: por contrato `restrictions` viene de `Box::into_raw` y no se
            // liberó.
            drop(unsafe { Box::from_raw(restrictions) })
        }));
    }
}

/// `IdTramo` de restricciones que no están en el grafo (ignorados), ordenados. El
/// arreglo pertenece a `restrictions` y vale mientras no se libere; no liberarlo.
///
/// # Safety
///
/// `restrictions` debe ser un puntero vivo y `out_len` válido para escribir.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn alerta_restrictions_unknown_segments(
    restrictions: *const AlertaRestrictions,
    out_len: *mut usize,
) -> *const i64 {
    let mut result = ptr::null();
    let status = guard(|| {
        // SAFETY: por contrato `restrictions` es nulo o está vivo.
        let Some(r) = (unsafe { restrictions.as_ref() }) else {
            return fail(AlertaStatus::NullArgument, "restrictions es nulo");
        };
        let unknown = r.active.unknown_segments();
        // SAFETY: por contrato `out_len` es válido para escribir.
        unsafe { write_out(out_len, unknown.len(), "out_len") }?;
        result = unknown.as_ptr();
        Ok(AlertaStatus::Ok)
    });
    if status == AlertaStatus::Ok {
        result
    } else {
        ptr::null()
    }
}

/// Ruta entre dos nodos por su ID OSM. `restrictions` puede ser nulo (sin
/// restricciones). Devuelve `Ok` con `*out` lleno, `SinRuta`, `UnknownNode`, …
///
/// # Safety
///
/// `graph` debe ser un grafo vivo, `restrictions` nulo o vivo, y `out` válido para
/// escribir un puntero (que se libera con [`alerta_route_free`]).
#[unsafe(no_mangle)]
pub unsafe extern "C" fn alerta_route_nodes(
    graph: *const AlertaGraph,
    from_osm: i64,
    to_osm: i64,
    restrictions: *const AlertaRestrictions,
    algorithm_id: u32,
    out: *mut *mut AlertaRoute,
) -> AlertaStatus {
    guard(|| {
        // SAFETY: por contrato `graph` es un grafo vivo.
        let e = unsafe { graph_ref(graph) }?;
        let none = ActiveRestrictions::none();
        // SAFETY: por contrato `restrictions` es nulo o vivo.
        let r = unsafe { restrictions_for(e, restrictions, &none) }?;
        let alg = algorithm(algorithm_id)?;
        let from = node(&e.graph, from_osm)?;
        let to = node(&e.graph, to_osm)?;
        let result = route_nodes(&e.graph, from, to, r, alg);
        // SAFETY: por contrato `out` es válido para escribir un puntero.
        unsafe { deliver_route(&e.graph, result, out) }
    })
}

/// Ruta entre dos puntos: ajusta origen y destino a `max_snap_cm` o menos e incluye
/// los tramos de acceso. Devuelve `Ok`, `SinRuta`, `OrigenFueraDeRed`,
/// `DestinoFueraDeRed`, `InvalidCoord`, …
///
/// Si `out_off_network` no es nulo, siempre se escribe: con `OrigenFueraDeRed` o
/// `DestinoFueraDeRed` lleva la distancia del punto rechazado al tramo más cercano
/// (`has_nearest = 0` si no hay ninguno); con cualquier otro estado queda en cero.
///
/// # Safety
///
/// Igual que [`alerta_route_nodes`]; además `out_off_network` debe ser nulo o válido
/// para escribir un [`AlertaOffNetwork`].
#[unsafe(no_mangle)]
#[allow(clippy::too_many_arguments)]
pub unsafe extern "C" fn alerta_route_points(
    graph: *const AlertaGraph,
    from: AlertaCoord,
    to: AlertaCoord,
    max_snap_cm: u32,
    restrictions: *const AlertaRestrictions,
    algorithm_id: u32,
    out: *mut *mut AlertaRoute,
    out_off_network: *mut AlertaOffNetwork,
) -> AlertaStatus {
    guard(|| {
        if !out_off_network.is_null() {
            // SAFETY: no es nulo y por contrato es válido para escribir.
            unsafe { out_off_network.write(AlertaOffNetwork::default()) };
        }
        // SAFETY: por contrato `graph` es un grafo vivo.
        let e = unsafe { graph_ref(graph) }?;
        let none = ActiveRestrictions::none();
        // SAFETY: por contrato `restrictions` es nulo o vivo.
        let r = unsafe { restrictions_for(e, restrictions, &none) }?;
        let alg = algorithm(algorithm_id)?;
        let off_network = |status: AlertaStatus, nearest_cm: Option<u32>| -> Outcome {
            if !out_off_network.is_null() {
                let value = AlertaOffNetwork {
                    has_nearest: u8::from(nearest_cm.is_some()),
                    nearest_cm: nearest_cm.unwrap_or(0),
                };
                // SAFETY: no es nulo y por contrato es válido para escribir.
                unsafe { out_off_network.write(value) };
            }
            Ok(status)
        };
        let so = match snap_route_point(e, from, max_snap_cm, "origen")? {
            Ok(s) => s,
            Err(nearest) => return off_network(AlertaStatus::OrigenFueraDeRed, nearest),
        };
        let sd = match snap_route_point(e, to, max_snap_cm, "destino")? {
            Ok(s) => s,
            Err(nearest) => return off_network(AlertaStatus::DestinoFueraDeRed, nearest),
        };
        let result = route_snapped(&e.graph, &so, &sd, r, alg);
        // SAFETY: por contrato `out` es válido para escribir un puntero.
        unsafe { deliver_route(&e.graph, result, out) }
    })
}

/// Libera una ruta.
///
/// # Safety
///
/// `route` debe ser nulo o una ruta devuelta por esta biblioteca y aún no liberada.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn alerta_route_free(route: *mut AlertaRoute) {
    if route.is_null() {
        return;
    }
    let _ = catch_unwind(AssertUnwindSafe(|| {
        // SAFETY: por contrato `route` viene de `Box::into_raw` y no se liberó.
        let r = unsafe { Box::from_raw(route) };
        // SAFETY: los arreglos vienen de `boxed` con estas longitudes.
        unsafe { unboxed(r.nodes_osm, r.nodes_len) };
        // SAFETY: ídem.
        unsafe { unboxed(r.segments, r.segments_len) };
        // SAFETY: ídem.
        unsafe { unboxed(r.geometry, r.geometry_len) };
        // SAFETY: ídem.
        unsafe { unboxed(r.traversed, r.traversed_len) };
    }));
}

/// Ajusta `point` al tramo más cercano a `max_distance_cm` o menos. Devuelve `Ok`
/// (todos los campos), `FueraDeRed` (solo `has_nearest`/`nearest_cm`) o
/// `InvalidCoord`.
///
/// # Safety
///
/// `graph` debe ser un grafo vivo y `out` válido para escribir un [`AlertaSnap`].
#[unsafe(no_mangle)]
pub unsafe extern "C" fn alerta_snap(
    graph: *const AlertaGraph,
    point: AlertaCoord,
    max_distance_cm: u32,
    out: *mut AlertaSnap,
) -> AlertaStatus {
    guard(|| {
        // SAFETY: por contrato `graph` es un grafo vivo.
        let e = unsafe { graph_ref(graph) }?;
        let (value, status) = match e.snap.snap(&e.graph, coord(point), max_distance_cm) {
            Ok(s) => (
                AlertaSnap {
                    segment_id: s.segment_id,
                    edge_from_osm: e.graph.node_osm_id(e.graph.edge_source(s.edge)),
                    edge_to_osm: e.graph.node_osm_id(e.graph.edge_target(s.edge)),
                    offset_cm: s.offset_cm,
                    distance_cm: s.distance_cm,
                    snapped_lat_e7: s.snapped.lat_e7,
                    snapped_lon_e7: s.snapped.lon_e7,
                    has_nearest: 0,
                    nearest_cm: 0,
                },
                AlertaStatus::Ok,
            ),
            Err(SnapError::FueraDeRed { nearest_cm }) => (
                AlertaSnap {
                    has_nearest: u8::from(nearest_cm.is_some()),
                    nearest_cm: nearest_cm.unwrap_or(0),
                    ..AlertaSnap::default()
                },
                AlertaStatus::FueraDeRed,
            ),
            Err(SnapError::InvalidCoord) => {
                return fail(AlertaStatus::InvalidCoord, "coordenada inválida");
            }
        };
        // SAFETY: por contrato `out` es válido para escribir.
        unsafe { write_out(out, value, "out") }?;
        Ok(status)
    })
}

/// Accesibilidad: costo mínimo (ms) desde cualquier origen hasta cada celda H3 de
/// `resolution` que contiene nodos. Los orígenes son nodos por ID OSM y puntos que se
/// ajustan a `max_snap_cm` o menos (un punto fuera de la red es `FueraDeRed`).
///
/// # Safety
///
/// `graph` debe ser un grafo vivo, `restrictions` nulo o vivo, los arreglos válidos
/// para sus longitudes (o nulos con longitud 0) y `out` válido para escribir un
/// puntero (que se libera con [`alerta_cells_free`]).
#[unsafe(no_mangle)]
#[allow(clippy::too_many_arguments)]
pub unsafe extern "C" fn alerta_accessibility(
    graph: *const AlertaGraph,
    origins_osm: *const i64,
    origins_len: usize,
    origin_points: *const AlertaCoord,
    points_len: usize,
    max_snap_cm: u32,
    restrictions: *const AlertaRestrictions,
    resolution: u8,
    out: *mut *mut AlertaCellArray,
) -> AlertaStatus {
    guard(|| {
        // SAFETY: por contrato `graph` es un grafo vivo.
        let e = unsafe { graph_ref(graph) }?;
        let none = ActiveRestrictions::none();
        // SAFETY: por contrato `restrictions` es nulo o vivo.
        let r = unsafe { restrictions_for(e, restrictions, &none) }?;
        // SAFETY: por contrato `origins_osm` apunta a `origins_len` valores.
        let ids = unsafe { slice(origins_osm, origins_len, "origins_osm") }?;
        // SAFETY: por contrato `origin_points` apunta a `points_len` valores.
        let pts = unsafe { slice(origin_points, points_len, "origin_points") }?;
        let Ok(res) = h3o::Resolution::try_from(resolution) else {
            return fail(
                AlertaStatus::InvalidArgument,
                format!("resolución H3 inválida: {resolution}"),
            );
        };
        let mut origins = Vec::with_capacity(ids.len() + pts.len());
        for id in ids {
            origins.push(AccessOrigin::Node(node(&e.graph, *id)?));
        }
        for (i, p) in pts.iter().enumerate() {
            let what = format!("origen {i}");
            let s = snap_point(e, *p, max_snap_cm, AlertaStatus::FueraDeRed, &what)?;
            origins.push(AccessOrigin::Snapped(s));
        }
        let costs = match multi_source_costs(&e.graph, &origins, r) {
            Ok(c) => c,
            Err(err) => return fail(AlertaStatus::InvalidArgument, err.to_string()),
        };
        let cells: Vec<AlertaCellAccess> = e
            .aggregate(res, &costs)
            .into_iter()
            .map(|c| AlertaCellAccess {
                cell: c.cell,
                reachable: u8::from(c.min_cost_ms.is_some()),
                min_cost_ms: c.min_cost_ms.unwrap_or(0),
            })
            .collect();
        let (items, len) = boxed(cells);
        let array = Box::into_raw(Box::new(AlertaCellArray { items, len }));
        // SAFETY: por contrato `out` es válido para escribir un puntero.
        if let Err(err) = unsafe { write_out(out, array, "out") } {
            // SAFETY: `array` viene de `Box::into_raw` y no se entregó.
            unsafe { alerta_cells_free(array) };
            return Err(err);
        }
        Ok(AlertaStatus::Ok)
    })
}

/// Libera un arreglo de celdas.
///
/// # Safety
///
/// `cells` debe ser nulo o devuelto por [`alerta_accessibility`] y aún no liberado.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn alerta_cells_free(cells: *mut AlertaCellArray) {
    if cells.is_null() {
        return;
    }
    let _ = catch_unwind(AssertUnwindSafe(|| {
        // SAFETY: por contrato `cells` viene de `Box::into_raw` y no se liberó.
        let a = unsafe { Box::from_raw(cells) };
        // SAFETY: `items`/`len` vienen de `boxed`.
        unsafe { unboxed(a.items, a.len) };
    }));
}

/// DBSCAN sobre puntos WGS84 medidos en UTM 20S. Escribe en `out_labels` (de `len`
/// elementos, reservado por quien llama) la etiqueta de grupo de cada punto o
/// `ALERTA_DBSCAN_NOISE` (-1).
///
/// # Safety
///
/// `points` debe apuntar a `len` coordenadas y `out_labels` a `len` `i64` escribibles
/// (ambos pueden ser nulos con `len == 0`); no deben solaparse.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn alerta_dbscan(
    points: *const AlertaCoord,
    len: usize,
    eps_m: f64,
    min_points: u32,
    out_labels: *mut i64,
) -> AlertaStatus {
    guard(|| {
        // SAFETY: por contrato `points` apunta a `len` coordenadas.
        let pts = unsafe { slice(points, len, "points") }?;
        let coords: Vec<Coord> = pts.iter().map(|p| coord(*p)).collect();
        let labels = match dbscan(&coords, eps_m, min_points as usize) {
            Ok(l) => l,
            Err(err @ DbscanError::InvalidCoord(_)) => {
                return fail(AlertaStatus::InvalidCoord, err.to_string());
            }
            Err(err) => return fail(AlertaStatus::InvalidArgument, err.to_string()),
        };
        if len == 0 {
            return Ok(AlertaStatus::Ok);
        }
        if out_labels.is_null() {
            return fail(AlertaStatus::NullArgument, "out_labels es nulo");
        }
        // SAFETY: `out_labels` no es nulo y por contrato tiene `len` `i64` escribibles
        // y alineados que no se solapan con `points`.
        let out = unsafe { std::slice::from_raw_parts_mut(out_labels, len) };
        for (o, l) in out.iter_mut().zip(labels) {
            *o = l.map_or(ALERTA_DBSCAN_NOISE, i64::from);
        }
        Ok(AlertaStatus::Ok)
    })
}

/// Celda H3 de `resolution` (0..=15) que contiene el punto WGS84 en grados × 10⁷
/// (misma convención que [`AlertaCoord`]). Usa el mismo `h3o` que el motor y no
/// necesita un grafo cargado. Devuelve `Ok` con `*out_cell` lleno, `InvalidCoord`
/// (latitud fuera de ±90° o longitud fuera de ±180°), `InvalidArgument`
/// (resolución inválida) o `NullArgument`; ante un error `*out_cell` no se escribe.
///
/// # Safety
///
/// `out_cell` debe ser nulo o válido para escribir un `u64` alineado.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn alerta_h3_cell(
    lat_e7: i32,
    lon_e7: i32,
    resolution: u8,
    out_cell: *mut u64,
) -> AlertaStatus {
    guard(|| {
        let c = Coord::new(lat_e7, lon_e7);
        if !c.is_valid() {
            return fail(
                AlertaStatus::InvalidCoord,
                format!("coordenada inválida: ({lat_e7}, {lon_e7}) × 10⁻⁷"),
            );
        }
        let Ok(res) = h3o::Resolution::try_from(resolution) else {
            return fail(
                AlertaStatus::InvalidArgument,
                format!("resolución H3 inválida: {resolution}"),
            );
        };
        // Misma conversión que `alerta_core::access::NodeCells`.
        let Ok(ll) = h3o::LatLng::new(c.lat_deg(), c.lon_deg()) else {
            return fail(AlertaStatus::InvalidCoord, "coordenada inválida");
        };
        let cell = u64::from(ll.to_cell(res));
        // SAFETY: por contrato `out_cell` es nulo (se rechaza) o válido para escribir.
        unsafe { write_out(out_cell, cell, "out_cell") }?;
        Ok(AlertaStatus::Ok)
    })
}

/// Disco H3 de radio `k` (0..=[`ALERTA_H3_GRID_DISK_MAX_K`]) alrededor de `cell`: la
/// celda y todas las que están a `k` pasos o menos, en orden ascendente de índice
/// (determinista en toda plataforma). Usa el mismo `h3o` que el motor y no necesita
/// un grafo cargado.
///
/// Para dimensionar el búfer se llama primero con `cap = 0` (y `out_buf` nulo): si
/// `cap` es menor que la cantidad de celdas devuelve `BufferTooSmall`, escribe en
/// `*out_len` la cantidad necesaria y no toca `out_buf`. Con `cap` suficiente
/// devuelve `Ok`, escribe las celdas en `out_buf[..*out_len]` y no toca el resto.
/// Devuelve `InvalidCell` (índice H3 inválido), `InvalidArgument` (`k` mayor que el
/// máximo) o `NullArgument` (`out_len` nulo, o `out_buf` nulo con `cap > 0`); ante
/// un error no escribe ni `*out_len` ni `out_buf`.
///
/// # Safety
///
/// `out_len` debe ser nulo o válido para escribir un `usize` alineado; `out_buf`
/// debe ser nulo o apuntar a `cap` `u64` escribibles y alineados que no se solapen
/// con `out_len`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn alerta_h3_grid_disk(
    cell: u64,
    k: u32,
    out_buf: *mut u64,
    cap: usize,
    out_len: *mut usize,
) -> AlertaStatus {
    guard(|| {
        if out_len.is_null() {
            return fail(AlertaStatus::NullArgument, "out_len es nulo");
        }
        if cap > 0 && out_buf.is_null() {
            return fail(AlertaStatus::NullArgument, "out_buf es nulo con cap > 0");
        }
        let Ok(center) = h3o::CellIndex::try_from(cell) else {
            return fail(
                AlertaStatus::InvalidCell,
                format!("celda H3 inválida: {cell:#x}"),
            );
        };
        if k > ALERTA_H3_GRID_DISK_MAX_K {
            return fail(
                AlertaStatus::InvalidArgument,
                format!("k inválido: {k} (máximo {ALERTA_H3_GRID_DISK_MAX_K})"),
            );
        }
        let mut cells: Vec<u64> = center
            .grid_disk::<Vec<_>>(k)
            .into_iter()
            .map(u64::from)
            .collect();
        cells.sort_unstable();
        cells.dedup();
        let len = cells.len();
        // SAFETY: `out_len` no es nulo (se comprobó) y por contrato es válido.
        unsafe { write_out(out_len, len, "out_len") }?;
        if cap < len {
            return fail(
                AlertaStatus::BufferTooSmall,
                format!("búfer chico: hacen falta {len} celdas, cap = {cap}"),
            );
        }
        // SAFETY: `cap >= len >= 1`, así que `out_buf` no es nulo (se comprobó) y por
        // contrato tiene `cap` `u64` escribibles y alineados que no se solapan con
        // `cells` (memoria propia) ni con `out_len`.
        let out = unsafe { std::slice::from_raw_parts_mut(out_buf, len) };
        out.copy_from_slice(&cells);
        Ok(AlertaStatus::Ok)
    })
}

/// Centro y contorno de una celda H3, en grados × 10⁻⁷ (redondeo al entero más
/// cercano, como `Coord::from_degrees`). Usa el mismo `h3o` que el motor. El contorno
/// tiene de 5 a [`ALERTA_H3_MAX_BOUNDARY`] vértices, sin repetir el primero.
///
/// Si `cap` es menor que la cantidad de vértices devuelve `BufferTooSmall` con la
/// cantidad necesaria en `*out_len` y no escribe `out_center` ni `out_vertices`. Con
/// `cap` suficiente devuelve `Ok` y escribe `*out_center`, `out_vertices[..*out_len]`
/// y `*out_len`. Devuelve `InvalidCell` (índice inválido) o `NullArgument` (`out_len`
/// u `out_center` nulos, o `out_vertices` nulo con `cap > 0`) sin escribir nada.
///
/// # Safety
///
/// `out_center` y `out_len` deben ser nulos o válidos para escribir; `out_vertices`
/// debe ser nulo o apuntar a `cap` [`AlertaCoord`] escribibles; no deben solaparse.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn alerta_h3_cell_boundary(
    cell: u64,
    out_center: *mut AlertaCoord,
    out_vertices: *mut AlertaCoord,
    cap: usize,
    out_len: *mut usize,
) -> AlertaStatus {
    guard(|| {
        if out_len.is_null() {
            return fail(AlertaStatus::NullArgument, "out_len es nulo");
        }
        if out_center.is_null() {
            return fail(AlertaStatus::NullArgument, "out_center es nulo");
        }
        if cap > 0 && out_vertices.is_null() {
            return fail(
                AlertaStatus::NullArgument,
                "out_vertices es nulo con cap > 0",
            );
        }
        let Ok(c) = h3o::CellIndex::try_from(cell) else {
            return fail(
                AlertaStatus::InvalidCell,
                format!("celda H3 inválida: {cell:#x}"),
            );
        };
        let to_coord = |ll: h3o::LatLng| -> Result<AlertaCoord, Failure> {
            match Coord::from_degrees(ll.lat(), ll.lng()) {
                Some(p) => Ok(AlertaCoord {
                    lat_e7: p.lat_e7,
                    lon_e7: p.lon_e7,
                }),
                None => fail(
                    AlertaStatus::InvalidCell,
                    "coordenada de la celda fuera de rango",
                ),
            }
        };
        let center = to_coord(h3o::LatLng::from(c))?;
        let vertices = c
            .boundary()
            .iter()
            .map(|ll| to_coord(*ll))
            .collect::<Result<Vec<_>, _>>()?;
        let len = vertices.len();
        // SAFETY: `out_len` no es nulo (se comprobó) y por contrato es válido.
        unsafe { write_out(out_len, len, "out_len") }?;
        if cap < len {
            return fail(
                AlertaStatus::BufferTooSmall,
                format!("búfer chico: hacen falta {len} vértices, cap = {cap}"),
            );
        }
        // SAFETY: `out_center` no es nulo (se comprobó) y por contrato es válido.
        unsafe { write_out(out_center, center, "out_center") }?;
        // SAFETY: `cap >= len >= 5`, así que `out_vertices` no es nulo (se comprobó) y
        // por contrato tiene `cap` elementos escribibles que no se solapan.
        let out = unsafe { std::slice::from_raw_parts_mut(out_vertices, len) };
        out.copy_from_slice(&vertices);
        Ok(AlertaStatus::Ok)
    })
}

/// Celdas H3 de `resolution` (0..=15) cuyo centro cae dentro del rectángulo WGS84
/// `[south, north] × [west, east]` (grados × 10⁷), en orden ascendente de índice.
/// Si el rectángulo es más chico que una celda y no encierra ningún centro, devuelve la
/// celda que contiene el centro del rectángulo. Limita el resultado a `max_cells`
/// (1..=[`ALERTA_H3_BBOX_MAX_CELLS`]).
///
/// Usa el mismo patrón de dimensionado que [`alerta_h3_grid_disk`]: llamar primero con
/// `cap = 0` devuelve `BufferTooSmall` y escribe en `*out_len` la cantidad necesaria.
///
/// # Safety
///
/// `out_len` debe ser nulo o válido para escribir un `usize` alineado; `out_buf` debe
/// ser nulo o apuntar a `cap` `u64` escribibles y alineados que no se solapen con
/// `out_len`.
#[unsafe(no_mangle)]
#[allow(clippy::too_many_arguments)]
pub unsafe extern "C" fn alerta_h3_cells_in_bbox(
    south_e7: i32,
    west_e7: i32,
    north_e7: i32,
    east_e7: i32,
    resolution: u8,
    max_cells: usize,
    out_buf: *mut u64,
    cap: usize,
    out_len: *mut usize,
) -> AlertaStatus {
    guard(|| {
        if out_len.is_null() {
            return fail(AlertaStatus::NullArgument, "out_len es nulo");
        }
        if cap > 0 && out_buf.is_null() {
            return fail(AlertaStatus::NullArgument, "out_buf es nulo con cap > 0");
        }
        let sw = Coord::new(south_e7, west_e7);
        let ne = Coord::new(north_e7, east_e7);
        if !sw.is_valid() || !ne.is_valid() || south_e7 > north_e7 || west_e7 > east_e7 {
            return fail(
                AlertaStatus::InvalidCoord,
                "rectángulo inválido: coordenadas fuera de rango o sur > norte / oeste > este",
            );
        }
        let Ok(res) = h3o::Resolution::try_from(resolution) else {
            return fail(
                AlertaStatus::InvalidArgument,
                format!("resolución H3 inválida: {resolution}"),
            );
        };
        if max_cells == 0 || max_cells > ALERTA_H3_BBOX_MAX_CELLS {
            return fail(
                AlertaStatus::InvalidArgument,
                format!(
                    "max_cells inválido: {max_cells} (rango 1..={ALERTA_H3_BBOX_MAX_CELLS})"
                ),
            );
        }

        let south = sw.lat_deg();
        let west = sw.lon_deg();
        let north = ne.lat_deg();
        let east = ne.lon_deg();
        let mid_lat = (south + north) * 0.5;
        let mid_lon = (west + east) * 0.5;

        // Margen de exploración de ~1 celda para no cortar BFS en bordes diagonales.
        let edge_deg = (res.edge_length_km() / 111.0).max(0.002);
        let pad_lat = edge_deg * 2.5;
        let pad_lon = (edge_deg * 2.5) / mid_lat.to_radians().cos().abs().max(0.2);

        let seeds = [
            (mid_lat, mid_lon),
            (south, west),
            (south, east),
            (north, west),
            (north, east),
            (south, mid_lon),
            (north, mid_lon),
            (mid_lat, west),
            (mid_lat, east),
        ];

        let mut visited = std::collections::HashSet::<h3o::CellIndex>::new();
        let mut queue = std::collections::VecDeque::<h3o::CellIndex>::new();
        for (lat, lon) in seeds {
            if let Ok(ll) = h3o::LatLng::new(lat, lon) {
                let cell = ll.to_cell(res);
                if visited.insert(cell) {
                    queue.push_back(cell);
                }
            }
        }

        let max_visited = max_cells.saturating_mul(4).saturating_add(256);
        let mut cells = Vec::<u64>::new();
        while let Some(cell) = queue.pop_front() {
            let ll = h3o::LatLng::from(cell);
            let lat = ll.lat();
            let lon = ll.lng();
            if lat >= south && lat <= north && lon >= west && lon <= east {
                cells.push(u64::from(cell));
                if cells.len() > max_cells {
                    return fail(
                        AlertaStatus::InvalidArgument,
                        format!("el rectángulo supera el máximo de {max_cells} celdas H3"),
                    );
                }
            }
            for neighbor in cell.grid_disk::<Vec<_>>(1) {
                if !visited.insert(neighbor) {
                    continue;
                }
                if visited.len() > max_visited {
                    return fail(
                        AlertaStatus::InvalidArgument,
                        format!("el rectángulo supera el máximo de {max_cells} celdas H3"),
                    );
                }
                let nll = h3o::LatLng::from(neighbor);
                if nll.lat() >= south - pad_lat
                    && nll.lat() <= north + pad_lat
                    && nll.lng() >= west - pad_lon
                    && nll.lng() <= east + pad_lon
                {
                    queue.push_back(neighbor);
                }
            }
        }

        if cells.is_empty()
            && let Ok(ll) = h3o::LatLng::new(mid_lat, mid_lon)
        {
            cells.push(u64::from(ll.to_cell(res)));
        }

        cells.sort_unstable();
        cells.dedup();
        let len = cells.len();
        // SAFETY: `out_len` no es nulo (se comprobó) y por contrato es válido.
        unsafe { write_out(out_len, len, "out_len") }?;
        if cap < len {
            return fail(
                AlertaStatus::BufferTooSmall,
                format!("búfer chico: hacen falta {len} celdas, cap = {cap}"),
            );
        }
        // SAFETY: `cap >= len >= 1`, así que `out_buf` no es nulo y tiene `cap` `u64`
        // escribibles que no se solapan con `cells` ni con `out_len`.
        let out = unsafe { std::slice::from_raw_parts_mut(out_buf, len) };
        out.copy_from_slice(&cells);
        Ok(AlertaStatus::Ok)
    })
}

/// Getis-Ord Gi* (`alerta_core::stats::gi_star`) sobre `len` celdas H3 de la misma
/// resolución con sus valores (conteos), con vecindad de `rings` anillos
/// (0..=[`ALERTA_GI_STAR_MAX_RINGS`]). Escribe en `out` (de `len` elementos,
/// reservado por quien llama) un resultado por celda **ordenado por índice de celda**.
/// Las celdas sin reportes deben ir con valor 0.
///
/// Devuelve `InvalidCell` (índice inválido), `InvalidArgument` (menos de dos celdas,
/// celda repetida, resoluciones distintas, valor no finito o `rings` mayor que el
/// máximo) o `NullArgument`; ante un error no escribe `out`.
///
/// # Safety
///
/// `cells` y `values` deben apuntar a `len` valores (o ser nulos con `len == 0`) y
/// `out` a `len` [`AlertaGiStar`] escribibles que no se solapen con las entradas.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn alerta_gi_star(
    cells: *const u64,
    values: *const f64,
    len: usize,
    rings: u32,
    out: *mut AlertaGiStar,
) -> AlertaStatus {
    guard(|| {
        if rings > ALERTA_GI_STAR_MAX_RINGS {
            return fail(
                AlertaStatus::InvalidArgument,
                format!("anillos inválidos: {rings} (máximo {ALERTA_GI_STAR_MAX_RINGS})"),
            );
        }
        // SAFETY: por contrato `cells` apunta a `len` valores.
        let cs = unsafe { slice(cells, len, "cells") }?;
        // SAFETY: por contrato `values` apunta a `len` valores.
        let vs = unsafe { slice(values, len, "values") }?;
        let input: Vec<(u64, f64)> = cs.iter().copied().zip(vs.iter().copied()).collect();
        let result = match gi_star(&input, rings) {
            Ok(r) => r,
            Err(err @ GiStarError::InvalidCell(_)) => {
                return fail(AlertaStatus::InvalidCell, err.to_string());
            }
            Err(err) => return fail(AlertaStatus::InvalidArgument, err.to_string()),
        };
        if out.is_null() {
            return fail(AlertaStatus::NullArgument, "out es nulo");
        }
        // SAFETY: `out` no es nulo y por contrato tiene `len` elementos escribibles
        // que no se solapan con `cells` ni `values`; `result.len() == len`.
        let dst = unsafe { std::slice::from_raw_parts_mut(out, len) };
        for (d, g) in dst.iter_mut().zip(result) {
            *d = AlertaGiStar {
                cell: g.cell,
                value: g.value,
                neighbors: g.neighbors,
                has_z: u8::from(g.z.is_some()),
                z: g.z.unwrap_or(0.0),
                p: g.p.unwrap_or(0.0),
            };
        }
        Ok(AlertaStatus::Ok)
    })
}

#[cfg(test)]
mod tests {
    use super::*;

    /// Celda por la ABI; `Err` con el estado si falla.
    fn h3_cell(lat_e7: i32, lon_e7: i32, resolution: u8) -> Result<u64, AlertaStatus> {
        let mut cell = 0u64;
        // SAFETY: `cell` es una variable local válida para escribir.
        let status = unsafe { alerta_h3_cell(lat_e7, lon_e7, resolution, &mut cell) };
        if status == AlertaStatus::Ok {
            Ok(cell)
        } else {
            Err(status)
        }
    }

    #[test]
    fn h3_cell_matches_h3o_in_santa_cruz() {
        let points = [
            (-177_834_000, -631_821_000), // Plaza 24 de Septiembre
            (-177_620_000, -631_960_000), // norte
            (-178_300_000, -631_500_000), // sur
            (-177_800_000, -631_760_000),
        ];
        for (lat_e7, lon_e7) in points {
            for res in [7u8, 9] {
                let c = Coord::new(lat_e7, lon_e7);
                let expected = h3o::LatLng::new(c.lat_deg(), c.lon_deg())
                    .expect("coordenada válida")
                    .to_cell(h3o::Resolution::try_from(res).expect("resolución válida"));
                assert_eq!(h3_cell(lat_e7, lon_e7, res), Ok(u64::from(expected)));
            }
        }
    }

    #[test]
    fn h3_cell_reference_values_for_plaza_24_de_septiembre() {
        // Mismos valores que `AlertaCore.Tests/H3Tests.cs`.
        assert_eq!(
            h3_cell(-177_834_000, -631_821_000, 7),
            Ok(0x0878_b221_a4ff_ffff)
        );
        assert_eq!(
            h3_cell(-177_834_000, -631_821_000, 9),
            Ok(0x0898_b221_a42f_ffff)
        );
    }

    #[test]
    fn h3_cell_rejects_invalid_input_without_writing() {
        assert_eq!(
            h3_cell(-177_834_000, -631_821_000, 16),
            Err(AlertaStatus::InvalidArgument)
        );
        assert_eq!(h3_cell(900_000_001, 0, 9), Err(AlertaStatus::InvalidCoord));
        assert_eq!(
            h3_cell(0, -1_800_000_001, 9),
            Err(AlertaStatus::InvalidCoord)
        );
        assert!(h3_cell(900_000_000, 1_800_000_000, 0).is_ok());
        let mut cell = 7u64;
        // SAFETY: `cell` es local; la coordenada inválida no debe escribirse.
        let status = unsafe { alerta_h3_cell(i32::MAX, 0, 9, &mut cell) };
        assert_eq!(status, AlertaStatus::InvalidCoord);
        assert_eq!(cell, 7);
        // SAFETY: `out_cell` nulo; la función debe rechazarlo sin escribir.
        let status = unsafe { alerta_h3_cell(-177_834_000, -631_821_000, 9, ptr::null_mut()) };
        assert_eq!(status, AlertaStatus::NullArgument);
        let msg = alerta_last_error_message();
        assert!(!msg.is_null());
        // SAFETY: `msg` viene de `alerta_last_error_message`.
        unsafe { alerta_string_free(msg) };
    }

    /// Celda de la Plaza 24 de Septiembre en resolución 9.
    const PLAZA_RES9: u64 = 0x0898_b221_a42f_ffff;
    /// Disco `k = 1` de [`PLAZA_RES9`] (ordenado; comprobado contra `h3o` abajo).
    const PLAZA_DISK_K1: [u64; 7] = [
        0x0898_b221_a093_ffff,
        0x0898_b221_a097_ffff,
        0x0898_b221_a423_ffff,
        0x0898_b221_a427_ffff,
        0x0898_b221_a42b_ffff,
        0x0898_b221_a42f_ffff,
        0x0898_b221_a55b_ffff,
    ];
    /// Disco `k = 2` de [`PLAZA_RES9`] (ordenado; comprobado contra `h3o` abajo).
    const PLAZA_DISK_K2: [u64; 19] = [
        0x0898_b221_a083_ffff,
        0x0898_b221_a087_ffff,
        0x0898_b221_a093_ffff,
        0x0898_b221_a097_ffff,
        0x0898_b221_a09b_ffff,
        0x0898_b221_a423_ffff,
        0x0898_b221_a427_ffff,
        0x0898_b221_a42b_ffff,
        0x0898_b221_a42f_ffff,
        0x0898_b221_a433_ffff,
        0x0898_b221_a437_ffff,
        0x0898_b221_a43b_ffff,
        0x0898_b221_a467_ffff,
        0x0898_b221_a477_ffff,
        0x0898_b221_a543_ffff,
        0x0898_b221_a54b_ffff,
        0x0898_b221_a553_ffff,
        0x0898_b221_a55b_ffff,
        0x0898_b221_a5cb_ffff,
    ];

    /// Disco por la ABI con la llamada doble (tamaño y luego datos); `Err` con el
    /// estado si falla.
    fn grid_disk(cell: u64, k: u32) -> Result<Vec<u64>, AlertaStatus> {
        let mut len = usize::MAX;
        // SAFETY: `cap == 0` con búfer nulo; `len` es local y válido para escribir.
        let status = unsafe { alerta_h3_grid_disk(cell, k, ptr::null_mut(), 0, &mut len) };
        if status != AlertaStatus::BufferTooSmall {
            return Err(status);
        }
        let mut buf = vec![0u64; len];
        let mut written = usize::MAX;
        // SAFETY: `buf` tiene `buf.len()` `u64` escribibles y `written` es local.
        let status =
            unsafe { alerta_h3_grid_disk(cell, k, buf.as_mut_ptr(), buf.len(), &mut written) };
        if status != AlertaStatus::Ok {
            return Err(status);
        }
        assert_eq!(written, len);
        Ok(buf)
    }

    /// Disco calculado con `h3o` directamente, ordenado.
    fn h3o_disk(cell: u64, k: u32) -> Vec<u64> {
        let c = h3o::CellIndex::try_from(cell).expect("celda válida");
        let mut v: Vec<u64> = c
            .grid_disk::<Vec<_>>(k)
            .into_iter()
            .map(u64::from)
            .collect();
        v.sort_unstable();
        v
    }

    #[test]
    fn grid_disk_k0_is_only_the_cell() {
        assert_eq!(grid_disk(PLAZA_RES9, 0), Ok(vec![PLAZA_RES9]));
    }

    #[test]
    fn grid_disk_k1_of_a_hexagon_has_seven_cells_and_of_a_pentagon_six() {
        let disk = grid_disk(PLAZA_RES9, 1).expect("disco");
        assert_eq!(disk.len(), 7);
        assert!(disk.contains(&PLAZA_RES9));
        // 0x8009fffffffffff es un pentágono de resolución 0.
        let pentagon = 0x0800_9fff_ffff_ffff;
        assert!(
            h3o::CellIndex::try_from(pentagon)
                .expect("celda válida")
                .is_pentagon()
        );
        assert_eq!(grid_disk(pentagon, 1).expect("disco").len(), 6);
    }

    #[test]
    fn grid_disk_is_sorted_and_matches_h3o_at_plaza() {
        for k in [1u32, 2] {
            let disk = grid_disk(PLAZA_RES9, k).expect("disco");
            assert!(disk.windows(2).all(|w| w[0] < w[1]), "orden ascendente");
            assert_eq!(disk, h3o_disk(PLAZA_RES9, k));
        }
    }

    #[test]
    fn grid_disk_reference_values_for_plaza_24_de_septiembre() {
        // Mismos valores que `AlertaCore.Tests/H3Tests.cs`.
        assert_eq!(grid_disk(PLAZA_RES9, 1), Ok(PLAZA_DISK_K1.to_vec()));
        assert_eq!(grid_disk(PLAZA_RES9, 2), Ok(PLAZA_DISK_K2.to_vec()));
    }

    #[test]
    fn grid_disk_reports_required_size_when_capacity_is_short() {
        let mut buf = [7u64; 6];
        let mut len = 0usize;
        // SAFETY: `buf` tiene 6 `u64` escribibles y `len` es local.
        let status =
            unsafe { alerta_h3_grid_disk(PLAZA_RES9, 1, buf.as_mut_ptr(), buf.len(), &mut len) };
        assert_eq!(status, AlertaStatus::BufferTooSmall);
        assert_eq!(len, 7);
        assert_eq!(buf, [7u64; 6], "no escribe en un búfer insuficiente");
        // Capacidad mayor que la necesaria: escribe solo `len` celdas.
        let mut big = [7u64; 10];
        // SAFETY: `big` tiene 10 `u64` escribibles y `len` es local.
        let status =
            unsafe { alerta_h3_grid_disk(PLAZA_RES9, 1, big.as_mut_ptr(), big.len(), &mut len) };
        assert_eq!(status, AlertaStatus::Ok);
        assert_eq!(len, 7);
        assert_eq!(big[..7], PLAZA_DISK_K1);
        assert_eq!(big[7..], [7u64; 3]);
    }

    #[test]
    fn grid_disk_rejects_invalid_input_without_writing() {
        let mut buf = [7u64; 8];
        let mut len = 7usize;
        for cell in [0u64, u64::MAX, PLAZA_RES9 | (1 << 63)] {
            // SAFETY: `buf` tiene 8 `u64` escribibles y `len` es local.
            let status =
                unsafe { alerta_h3_grid_disk(cell, 1, buf.as_mut_ptr(), buf.len(), &mut len) };
            assert_eq!(status, AlertaStatus::InvalidCell);
        }
        // SAFETY: ídem.
        let status = unsafe {
            alerta_h3_grid_disk(
                PLAZA_RES9,
                ALERTA_H3_GRID_DISK_MAX_K + 1,
                buf.as_mut_ptr(),
                buf.len(),
                &mut len,
            )
        };
        assert_eq!(status, AlertaStatus::InvalidArgument);
        assert_eq!((buf, len), ([7u64; 8], 7));
        let msg = alerta_last_error_message();
        assert!(!msg.is_null());
        // SAFETY: `msg` viene de `alerta_last_error_message`.
        unsafe { alerta_string_free(msg) };

        // SAFETY: `out_len` nulo; la función debe rechazarlo sin escribir.
        let status = unsafe {
            alerta_h3_grid_disk(PLAZA_RES9, 1, buf.as_mut_ptr(), buf.len(), ptr::null_mut())
        };
        assert_eq!(status, AlertaStatus::NullArgument);
        // SAFETY: `out_buf` nulo con `cap > 0`; debe rechazarlo sin desreferenciar.
        let status = unsafe { alerta_h3_grid_disk(PLAZA_RES9, 1, ptr::null_mut(), 8, &mut len) };
        assert_eq!(status, AlertaStatus::NullArgument);
        assert_eq!((buf, len), ([7u64; 8], 7));

        // El máximo documentado es válido.
        let max = grid_disk(PLAZA_RES9, ALERTA_H3_GRID_DISK_MAX_K).expect("disco");
        assert_eq!(max.len(), 331);
        assert_eq!(max, h3o_disk(PLAZA_RES9, ALERTA_H3_GRID_DISK_MAX_K));
    }

    // ---- Contorno de celda y Gi* (T25) ----

    fn boundary(cell: u64) -> Result<(AlertaCoord, Vec<AlertaCoord>), AlertaStatus> {
        let mut center = AlertaCoord {
            lat_e7: 7,
            lon_e7: 7,
        };
        let mut len = usize::MAX;
        // SAFETY: `cap == 0` con búfer nulo; salidas locales válidas.
        let status =
            unsafe { alerta_h3_cell_boundary(cell, &mut center, ptr::null_mut(), 0, &mut len) };
        if status != AlertaStatus::BufferTooSmall {
            return Err(status);
        }
        assert_eq!(
            (center.lat_e7, center.lon_e7),
            (7, 7),
            "no escribe el centro"
        );
        let mut buf = vec![
            AlertaCoord {
                lat_e7: 0,
                lon_e7: 0
            };
            ALERTA_H3_MAX_BOUNDARY
        ];
        let mut written = 0usize;
        // SAFETY: `buf` tiene `buf.len()` coordenadas escribibles; salidas locales.
        let status = unsafe {
            alerta_h3_cell_boundary(cell, &mut center, buf.as_mut_ptr(), buf.len(), &mut written)
        };
        if status != AlertaStatus::Ok {
            return Err(status);
        }
        assert_eq!(written, len);
        buf.truncate(written);
        Ok((center, buf))
    }

    #[test]
    fn cell_boundary_matches_h3o_for_plaza_cell() {
        let (center, vertices) = boundary(PLAZA_RES9).expect("contorno");
        let c = h3o::CellIndex::try_from(PLAZA_RES9).expect("celda válida");
        let ll = h3o::LatLng::from(c);
        let expected = Coord::from_degrees(ll.lat(), ll.lng()).expect("en rango");
        assert_eq!(
            (center.lat_e7, center.lon_e7),
            (expected.lat_e7, expected.lon_e7)
        );
        assert_eq!(vertices.len(), 6);
        for (v, b) in vertices.iter().zip(c.boundary().iter()) {
            let e = Coord::from_degrees(b.lat(), b.lng()).expect("en rango");
            assert_eq!((v.lat_e7, v.lon_e7), (e.lat_e7, e.lon_e7));
        }
        // El centro de la celda vuelve a caer en la misma celda.
        assert_eq!(h3_cell(center.lat_e7, center.lon_e7, 9), Ok(PLAZA_RES9));
    }

    #[test]
    fn cell_boundary_rejects_invalid_input_without_writing() {
        let mut center = AlertaCoord {
            lat_e7: 7,
            lon_e7: 7,
        };
        let mut buf = [AlertaCoord {
            lat_e7: 7,
            lon_e7: 7,
        }; 10];
        let mut len = 3usize;
        // SAFETY: salidas locales válidas.
        let status = unsafe {
            alerta_h3_cell_boundary(0, &mut center, buf.as_mut_ptr(), buf.len(), &mut len)
        };
        assert_eq!(status, AlertaStatus::InvalidCell);
        assert_eq!(len, 3);
        // SAFETY: `out_center` nulo; debe rechazarlo sin escribir.
        let status = unsafe {
            alerta_h3_cell_boundary(PLAZA_RES9, ptr::null_mut(), buf.as_mut_ptr(), 10, &mut len)
        };
        assert_eq!(status, AlertaStatus::NullArgument);
        // SAFETY: `out_vertices` nulo con `cap > 0`.
        let status = unsafe {
            alerta_h3_cell_boundary(PLAZA_RES9, &mut center, ptr::null_mut(), 10, &mut len)
        };
        assert_eq!(status, AlertaStatus::NullArgument);
        assert_eq!((center.lat_e7, len), (7, 3));
    }

    fn gi(cells: &[u64], values: &[f64], rings: u32) -> Result<Vec<AlertaGiStar>, AlertaStatus> {
        let mut out = vec![AlertaGiStar::default(); cells.len()];
        // SAFETY: entradas y salida locales de la misma longitud.
        let status = unsafe {
            alerta_gi_star(
                cells.as_ptr(),
                values.as_ptr(),
                cells.len(),
                rings,
                out.as_mut_ptr(),
            )
        };
        if status == AlertaStatus::Ok {
            Ok(out)
        } else {
            Err(status)
        }
    }

    #[test]
    fn gi_star_matches_alerta_core_and_is_sorted_by_cell() {
        // Centro con 10 reportes y su primer anillo en 0 (el caso a mano de
        // `alerta_core::stats`): centro sin z, anillo con z = √3/2.
        let mut cells = PLAZA_DISK_K1.to_vec();
        cells.reverse();
        let values: Vec<f64> = cells
            .iter()
            .map(|c| if *c == PLAZA_RES9 { 10.0 } else { 0.0 })
            .collect();
        let out = gi(&cells, &values, 1).expect("gi*");
        let expected = gi_star(
            &cells
                .iter()
                .copied()
                .zip(values.iter().copied())
                .collect::<Vec<_>>(),
            1,
        )
        .expect("gi* core");
        assert_eq!(out.len(), 7);
        assert!(out.windows(2).all(|w| w[0].cell < w[1].cell));
        for (o, e) in out.iter().zip(expected) {
            assert_eq!(o.cell, e.cell);
            assert_eq!(o.value, e.value);
            assert_eq!(o.neighbors, e.neighbors);
            assert_eq!(o.has_z, u8::from(e.z.is_some()));
            assert_eq!(o.z, e.z.unwrap_or(0.0));
            assert_eq!(o.p, e.p.unwrap_or(0.0));
        }
        let center = out.iter().find(|g| g.cell == PLAZA_RES9).expect("centro");
        assert_eq!((center.has_z, center.neighbors), (0, 7));
        let ring = out.iter().find(|g| g.cell != PLAZA_RES9).expect("anillo");
        assert!((ring.z - 3f64.sqrt() / 2.0).abs() < 1e-12);
    }

    #[test]
    fn gi_star_rejects_invalid_input_without_writing() {
        let sentinel = AlertaGiStar {
            cell: 7,
            ..AlertaGiStar::default()
        };
        let mut out = [sentinel; 2];
        let call = |cells: &[u64], values: &[f64], rings: u32, out: &mut [AlertaGiStar]| {
            // SAFETY: entradas y salida locales de la misma longitud.
            unsafe {
                alerta_gi_star(
                    cells.as_ptr(),
                    values.as_ptr(),
                    cells.len(),
                    rings,
                    out.as_mut_ptr(),
                )
            }
        };
        assert_eq!(
            call(&[PLAZA_RES9, 0], &[1.0, 2.0], 1, &mut out),
            AlertaStatus::InvalidCell
        );
        assert_eq!(
            call(&[PLAZA_RES9, PLAZA_RES9], &[1.0, 2.0], 1, &mut out),
            AlertaStatus::InvalidArgument
        );
        assert_eq!(
            call(&PLAZA_DISK_K1[..2], &[1.0, f64::NAN], 1, &mut out),
            AlertaStatus::InvalidArgument
        );
        assert_eq!(
            call(
                &PLAZA_DISK_K1[..2],
                &[1.0, 2.0],
                ALERTA_GI_STAR_MAX_RINGS + 1,
                &mut out
            ),
            AlertaStatus::InvalidArgument
        );
        assert_eq!(
            call(&PLAZA_DISK_K1[..1], &[1.0], 1, &mut out[..1]),
            AlertaStatus::InvalidArgument
        );
        assert_eq!(out, [sentinel; 2]);
        // SAFETY: `out` nulo con entradas válidas: debe rechazarlo.
        let status = unsafe {
            alerta_gi_star(
                PLAZA_DISK_K1.as_ptr(),
                [1.0, 2.0].as_ptr(),
                2,
                1,
                ptr::null_mut(),
            )
        };
        assert_eq!(status, AlertaStatus::NullArgument);
    }

    #[test]
    fn null_arguments_are_reported_not_dereferenced() {
        // SAFETY: punteros nulos con longitud 0 y `out` nulo: la función debe
        // rechazarlos sin desreferenciar.
        let status = unsafe { alerta_graph_load(ptr::null(), 0, ptr::null_mut()) };
        assert_eq!(status, AlertaStatus::FormatError);
        let mut g = ptr::null_mut();
        // SAFETY: `g` es una variable local válida para escribir.
        let status = unsafe { alerta_graph_load(b"ALERTAGR".as_ptr(), 8, &mut g) };
        assert_eq!(status, AlertaStatus::FormatError);
        assert!(g.is_null());
        let msg = alerta_last_error_message();
        assert!(!msg.is_null());
        // SAFETY: `msg` viene de `alerta_last_error_message`.
        unsafe { alerta_string_free(msg) };
        let mut info = std::mem::MaybeUninit::<AlertaGraphInfo>::uninit();
        // SAFETY: grafo nulo; debe devolver `NullArgument`.
        let status = unsafe { alerta_graph_info(ptr::null(), info.as_mut_ptr()) };
        assert_eq!(status, AlertaStatus::NullArgument);
    }

    #[test]
    fn route_points_reports_geometry_and_off_network_distance() {
        let bytes = include_bytes!("../../fixtures/equivalence/geometria.graph");
        let mut g = ptr::null_mut();
        // SAFETY: `bytes` es un arreglo estático y `g` una variable local.
        let status = unsafe { alerta_graph_load(bytes.as_ptr(), bytes.len(), &mut g) };
        assert_eq!(status, AlertaStatus::Ok);
        let node2 = AlertaCoord {
            lat_e7: -177_800_000,
            lon_e7: -631_760_000,
        };
        let far = AlertaCoord {
            lat_e7: -170_000_000,
            lon_e7: -630_000_000,
        };
        let mut route = ptr::null_mut();
        let mut off = AlertaOffNetwork {
            has_nearest: 7,
            nearest_cm: 7,
        };
        // SAFETY: grafo vivo, restricciones nulas y salidas locales válidas.
        let status = unsafe {
            alerta_route_points(g, node2, far, 3_000, ptr::null(), 0, &mut route, &mut off)
        };
        assert_eq!(status, AlertaStatus::DestinoFueraDeRed);
        assert!(route.is_null());
        assert_eq!(off.has_nearest, 1);
        assert!(off.nearest_cm > 3_000);

        // Con `out_off_network` nulo se acepta y se devuelve la ruta con su geometría.
        let origin = AlertaCoord {
            lat_e7: -177_800_000,
            lon_e7: -631_800_000,
        };
        // SAFETY: ídem; `out_off_network` nulo es válido.
        let status = unsafe {
            alerta_route_points(
                g,
                origin,
                node2,
                3_000,
                ptr::null(),
                1,
                &mut route,
                ptr::null_mut(),
            )
        };
        assert_eq!(status, AlertaStatus::Ok);
        // SAFETY: `route` se acaba de entregar con estado `Ok`.
        let r = unsafe { &*route };
        // SAFETY: arreglos de la ruta con sus longitudes.
        let geometry = unsafe { std::slice::from_raw_parts(r.geometry, r.geometry_len) };
        // SAFETY: ídem.
        let traversed = unsafe { std::slice::from_raw_parts(r.traversed, r.traversed_len) };
        assert_eq!(geometry.first(), Some(&origin));
        assert_eq!(geometry.last(), Some(&node2));
        assert_eq!(geometry.len(), 5);
        assert_eq!(
            traversed,
            [AlertaTraversedSegment {
                segment_id: 7,
                from_osm: 1,
                to_osm: 2,
            }]
        );
        // SAFETY: `route` viene de esta biblioteca y no se liberó.
        unsafe { alerta_route_free(route) };
        // SAFETY: `g` viene de esta biblioteca y no se liberó.
        unsafe { alerta_graph_free(g) };
    }

    #[test]
    fn h3_cells_in_bbox_matches_santa_cruz_and_enforces_limits() {
        let mut len = 0usize;
        // BBox chico en Santa Cruz centro (~2 km × 2 km).
        // SAFETY: `len` es una variable local válida; `out_buf` nulo con `cap = 0` es válido.
        let status = unsafe {
            alerta_h3_cells_in_bbox(
                -177_900_000,
                -631_900_000,
                -177_700_000,
                -631_700_000,
                9,
                1_000,
                ptr::null_mut(),
                0,
                &mut len,
            )
        };
        assert_eq!(status, AlertaStatus::BufferTooSmall);
        assert!((30..=80).contains(&len), "cantidad esperada ~45, obtenida {len}");

        let mut buf = vec![0u64; len];
        let mut written = 0usize;
        // SAFETY: `buf` tiene `len` elementos escribibles y `written` es local.
        let status = unsafe {
            alerta_h3_cells_in_bbox(
                -177_900_000,
                -631_900_000,
                -177_700_000,
                -631_700_000,
                9,
                1_000,
                buf.as_mut_ptr(),
                buf.len(),
                &mut written,
            )
        };
        assert_eq!(status, AlertaStatus::Ok);
        assert_eq!(written, len);
        assert!(buf.windows(2).all(|w| w[0] < w[1]));

        // Límite superado devuelve InvalidArgument.
        let mut over = 0usize;
        // SAFETY: `over` es una variable local válida.
        let status = unsafe {
            alerta_h3_cells_in_bbox(
                -178_600_000,
                -632_400_000,
                -177_200_000,
                -631_000_000,
                9,
                100,
                ptr::null_mut(),
                0,
                &mut over,
            )
        };
        assert_eq!(status, AlertaStatus::InvalidArgument);
    }
}
