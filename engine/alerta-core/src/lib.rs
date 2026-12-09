//! `alerta-core`: motor geoespacial de Alerta Cruceña.
//!
//! Implementa el contrato de la red vial (`docs/fair/etapa-0/contrato-red-vial.md`):
//!
//! - [`graph`]: grafo vial CSR con índices internos ordenados por ID de nodo OSM y su
//!   constructor ([`GraphBuilder`]).
//! - [`format`]: lectura y escritura del archivo de grafo v1 (ver `FORMAT.md`).
//! - [`routing`]: Dijkstra y A* con costos enteros en milisegundos, `Bloqueo` y
//!   `Penalizacion` con vigencia ([`restrictions`]) y `SinRuta` explícito.
//! - [`snap`]: ajuste a la red con R-tree midiendo en UTM 20S ([`projection`]).
//! - [`access`]: Dijkstra multiorigen y agregación por hexágono H3.
//! - [`stats`]: Getis-Ord Gi* sobre hexágonos H3 y DBSCAN sobre puntos proyectados.
//!
//! El crate no hace E/S propia salvo leer y escribir el archivo de grafo desde
//! `&[u8]`, [`std::io::Read`] o [`std::io::Write`]. Toda la trigonometría usa el
//! crate `libm` (implementación en Rust puro) para que .NET, WebAssembly y Android
//! obtengan bit a bit los mismos resultados (V38).
#![forbid(unsafe_code)]
#![warn(missing_docs)]

pub mod access;
pub mod format;
pub mod graph;
pub mod projection;
pub mod restrictions;
pub mod routing;
pub mod snap;
pub mod stats;
pub mod units;

pub use access::{AccessOrigin, CellAccess, accessibility_by_cell, multi_source_costs};
pub use format::{FORMAT_VERSION, FormatError, GraphReadError, MAGIC};
pub use graph::{BuildError, Direction, EdgeInput, Graph, GraphBuilder, GraphMeta};
pub use restrictions::{ActiveRestrictions, Restriction, RestrictionError, RestrictionKind};
pub use routing::{
    AccessLeg, Algorithm, Route, RouteError, TraversedSegment, route_nodes, route_snapped,
};
pub use snap::{Snap, SnapError, SnapIndex};
pub use units::Coord;

/// Versión del motor que se graba por defecto en el encabezado del archivo de grafo.
pub const ENGINE_VERSION: &str = env!("CARGO_PKG_VERSION");

/// Resolución H3 de accesibilidad y población (contrato, sección 7).
pub const ACCESS_H3_RESOLUTION: h3o::Resolution = h3o::Resolution::Nine;
