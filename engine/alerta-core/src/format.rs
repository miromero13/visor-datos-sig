//! Archivo de grafo v1 (detalle byte a byte en `FORMAT.md`).
//!
//! El lector nunca entra en pánico ante bytes malformados: valida el tamaño total
//! contra los conteos del encabezado antes de reservar memoria y luego valida el
//! contenido (IDs crecientes, coordenadas en rango, `offsets` monótonos, destinos
//! en rango).

use std::fmt;
use std::io::{self, Read, Write};

use crate::graph::{ENGINE_VERSION_LEN, Graph, GraphMeta, RawGraph};
use crate::units::Coord;

/// Encabezado mágico del archivo.
pub const MAGIC: [u8; 8] = *b"ALERTAGR";
/// Versión del formato (`VersionFormato`).
pub const FORMAT_VERSION: u32 = 1;
/// Tamaño del encabezado fijo en bytes.
pub const HEADER_LEN: usize = 104;

/// Error de formato del archivo de grafo.
#[derive(Clone, Debug, PartialEq, Eq)]
pub enum FormatError {
    /// Los bytes no alcanzan para el encabezado o las secciones declaradas.
    Truncated {
        /// Bytes esperados (o `u64::MAX` si el encabezado no alcanza).
        expected: u64,
        /// Bytes recibidos.
        actual: u64,
    },
    /// Sobran bytes después de la última sección.
    TrailingBytes {
        /// Bytes esperados.
        expected: u64,
        /// Bytes recibidos.
        actual: u64,
    },
    /// El encabezado mágico no coincide.
    BadMagic,
    /// Versión de formato no soportada.
    UnsupportedVersion(u32),
    /// Un campo reservado no es cero.
    NonZeroReserved,
    /// La versión del motor no es UTF-8 válido, contiene NUL o excede 32 bytes.
    InvalidEngineVersion,
    /// Los conteos exceden los límites del formato.
    TooLarge,
    /// Las longitudes de las secciones no son coherentes.
    InconsistentLengths,
    /// Los IDs OSM de nodo no son estrictamente crecientes.
    NodeIdsNotIncreasing {
        /// Índice del primer nodo fuera de orden.
        index: u32,
    },
    /// Coordenada de nodo fuera de rango.
    CoordinateOutOfRange {
        /// Índice del nodo.
        index: u32,
    },
    /// `offsets` no empieza en 0, decrece o no termina en la cantidad de aristas.
    BadOffsets {
        /// Posición del primer valor inválido.
        index: u32,
    },
    /// Destino de arista fuera de rango.
    TargetOutOfRange {
        /// Índice de la arista.
        edge: u32,
    },
    /// `geom_offsets` no empieza en 0, decrece o no termina en la cantidad de puntos.
    BadGeometryOffsets {
        /// Posición del primer valor inválido.
        index: u32,
    },
    /// Punto de geometría fuera de rango.
    GeometryOutOfRange {
        /// Índice del punto.
        index: u32,
    },
}

impl fmt::Display for FormatError {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        match self {
            Self::Truncated { expected, actual } => {
                write!(
                    f,
                    "archivo truncado: se esperaban {expected} bytes, hay {actual}"
                )
            }
            Self::TrailingBytes { expected, actual } => {
                write!(
                    f,
                    "bytes sobrantes: se esperaban {expected} bytes, hay {actual}"
                )
            }
            Self::BadMagic => write!(f, "encabezado mágico inválido"),
            Self::UnsupportedVersion(v) => write!(f, "versión de formato no soportada: {v}"),
            Self::NonZeroReserved => write!(f, "campo reservado distinto de cero"),
            Self::InvalidEngineVersion => write!(f, "versión del motor inválida"),
            Self::TooLarge => write!(f, "conteos fuera de los límites del formato"),
            Self::InconsistentLengths => write!(f, "longitudes de sección incoherentes"),
            Self::NodeIdsNotIncreasing { index } => {
                write!(f, "IDs de nodo no crecientes en el índice {index}")
            }
            Self::CoordinateOutOfRange { index } => {
                write!(f, "coordenada fuera de rango en el nodo {index}")
            }
            Self::BadOffsets { index } => write!(f, "offsets inválidos en la posición {index}"),
            Self::TargetOutOfRange { edge } => {
                write!(f, "destino fuera de rango en la arista {edge}")
            }
            Self::BadGeometryOffsets { index } => {
                write!(f, "offsets de geometría inválidos en la posición {index}")
            }
            Self::GeometryOutOfRange { index } => {
                write!(f, "punto de geometría fuera de rango: {index}")
            }
        }
    }
}

impl std::error::Error for FormatError {}

/// Error al leer el grafo desde un [`Read`].
#[derive(Debug)]
pub enum GraphReadError {
    /// Error de E/S del lector.
    Io(io::Error),
    /// Contenido inválido.
    Format(FormatError),
}

impl fmt::Display for GraphReadError {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        match self {
            Self::Io(e) => write!(f, "error de lectura: {e}"),
            Self::Format(e) => write!(f, "{e}"),
        }
    }
}

impl std::error::Error for GraphReadError {
    fn source(&self) -> Option<&(dyn std::error::Error + 'static)> {
        match self {
            Self::Io(e) => Some(e),
            Self::Format(e) => Some(e),
        }
    }
}

/// Tamaño exacto en bytes de un archivo con `n` nodos, `m` aristas y `g` puntos.
pub fn expected_len(n: u32, m: u32, g: u32) -> u64 {
    let (n, m, g) = (u64::from(n), u64::from(m), u64::from(g));
    HEADER_LEN as u64 + 16 * n + 4 * (n + 1) + 20 * m + 4 * (m + 1) + 8 * g
}

struct Cursor<'a> {
    bytes: &'a [u8],
    pos: usize,
}

impl Cursor<'_> {
    // El tamaño total se validó antes de leer, así que los cortes no fallan.
    fn take<const N: usize>(&mut self) -> [u8; N] {
        let mut out = [0u8; N];
        out.copy_from_slice(&self.bytes[self.pos..self.pos + N]);
        self.pos += N;
        out
    }
    fn u32(&mut self) -> u32 {
        u32::from_le_bytes(self.take())
    }
    fn i32(&mut self) -> i32 {
        i32::from_le_bytes(self.take())
    }
    fn i64(&mut self) -> i64 {
        i64::from_le_bytes(self.take())
    }
    fn vec_u32(&mut self, count: usize) -> Vec<u32> {
        (0..count).map(|_| self.u32()).collect()
    }
    fn vec_i32(&mut self, count: usize) -> Vec<i32> {
        (0..count).map(|_| self.i32()).collect()
    }
    fn vec_i64(&mut self, count: usize) -> Vec<i64> {
        (0..count).map(|_| self.i64()).collect()
    }
}

fn zip_coords(lat: Vec<i32>, lon: Vec<i32>) -> Vec<Coord> {
    lat.into_iter()
        .zip(lon)
        .map(|(a, b)| Coord::new(a, b))
        .collect()
}

impl Graph {
    /// Lee y valida un archivo de grafo desde bytes.
    pub fn from_bytes(bytes: &[u8]) -> Result<Self, FormatError> {
        if bytes.len() < HEADER_LEN {
            if bytes.len() >= 8 && bytes[..8] != MAGIC {
                return Err(FormatError::BadMagic);
            }
            return Err(FormatError::Truncated {
                expected: HEADER_LEN as u64,
                actual: bytes.len() as u64,
            });
        }
        let mut c = Cursor { bytes, pos: 0 };
        if c.take::<8>() != MAGIC {
            return Err(FormatError::BadMagic);
        }
        let version = c.u32();
        if version != FORMAT_VERSION {
            return Err(FormatError::UnsupportedVersion(version));
        }
        let flags = c.u32();
        let n = c.u32();
        let m = c.u32();
        let g = c.u32();
        let reserved = c.u32();
        if flags != 0 || reserved != 0 {
            return Err(FormatError::NonZeroReserved);
        }
        if n == u32::MAX || m == u32::MAX || g == u32::MAX {
            return Err(FormatError::TooLarge);
        }
        let osm_snapshot_unix = c.i64();
        let source_sha256 = c.take::<32>();
        let ev_raw = c.take::<ENGINE_VERSION_LEN>();
        let ev_len = ev_raw
            .iter()
            .position(|b| *b == 0)
            .unwrap_or(ENGINE_VERSION_LEN);
        if ev_raw[ev_len..].iter().any(|b| *b != 0) {
            return Err(FormatError::InvalidEngineVersion);
        }
        let engine_version = std::str::from_utf8(&ev_raw[..ev_len])
            .map_err(|_| FormatError::InvalidEngineVersion)?
            .to_owned();
        let expected = expected_len(n, m, g);
        let actual = bytes.len() as u64;
        if actual < expected {
            return Err(FormatError::Truncated { expected, actual });
        }
        if actual > expected {
            return Err(FormatError::TrailingBytes { expected, actual });
        }
        let (n, m, g) = (n as usize, m as usize, g as usize);
        let node_osm_ids = c.vec_i64(n);
        let node_lat = c.vec_i32(n);
        let node_lon = c.vec_i32(n);
        let offsets = c.vec_u32(n + 1);
        let targets = c.vec_u32(m);
        let cost_ms = c.vec_u32(m);
        let length_cm = c.vec_u32(m);
        let segment_ids = c.vec_i64(m);
        let geom_offsets = c.vec_u32(m + 1);
        let geom_lat = c.vec_i32(g);
        let geom_lon = c.vec_i32(g);
        Graph::from_raw(RawGraph {
            meta: GraphMeta {
                osm_snapshot_unix,
                source_sha256,
                engine_version,
            },
            node_osm_ids,
            node_coords: zip_coords(node_lat, node_lon),
            offsets,
            targets,
            cost_ms,
            length_cm,
            segment_ids,
            geom_offsets,
            geom_points: zip_coords(geom_lat, geom_lon),
        })
    }

    /// Lee el archivo completo desde `reader` y lo valida.
    pub fn read_from<R: Read>(mut reader: R) -> Result<Self, GraphReadError> {
        let mut bytes = Vec::new();
        reader.read_to_end(&mut bytes).map_err(GraphReadError::Io)?;
        Self::from_bytes(&bytes).map_err(GraphReadError::Format)
    }

    /// Serializa el grafo en el formato v1.
    pub fn to_bytes(&self) -> Vec<u8> {
        let r = &self.raw;
        let mut out = Vec::with_capacity(expected_len(
            self.node_count(),
            self.edge_count(),
            r.geom_points.len() as u32,
        ) as usize);
        out.extend_from_slice(&MAGIC);
        out.extend_from_slice(&FORMAT_VERSION.to_le_bytes());
        out.extend_from_slice(&0u32.to_le_bytes());
        out.extend_from_slice(&self.node_count().to_le_bytes());
        out.extend_from_slice(&self.edge_count().to_le_bytes());
        out.extend_from_slice(&(r.geom_points.len() as u32).to_le_bytes());
        out.extend_from_slice(&0u32.to_le_bytes());
        out.extend_from_slice(&r.meta.osm_snapshot_unix.to_le_bytes());
        out.extend_from_slice(&r.meta.source_sha256);
        let mut ev = [0u8; ENGINE_VERSION_LEN];
        let evb = r.meta.engine_version.as_bytes();
        ev[..evb.len()].copy_from_slice(evb);
        out.extend_from_slice(&ev);
        debug_assert_eq!(out.len(), HEADER_LEN);
        r.node_osm_ids
            .iter()
            .for_each(|v| out.extend_from_slice(&v.to_le_bytes()));
        r.node_coords
            .iter()
            .for_each(|c| out.extend_from_slice(&c.lat_e7.to_le_bytes()));
        r.node_coords
            .iter()
            .for_each(|c| out.extend_from_slice(&c.lon_e7.to_le_bytes()));
        r.offsets
            .iter()
            .for_each(|v| out.extend_from_slice(&v.to_le_bytes()));
        r.targets
            .iter()
            .for_each(|v| out.extend_from_slice(&v.to_le_bytes()));
        r.cost_ms
            .iter()
            .for_each(|v| out.extend_from_slice(&v.to_le_bytes()));
        r.length_cm
            .iter()
            .for_each(|v| out.extend_from_slice(&v.to_le_bytes()));
        r.segment_ids
            .iter()
            .for_each(|v| out.extend_from_slice(&v.to_le_bytes()));
        r.geom_offsets
            .iter()
            .for_each(|v| out.extend_from_slice(&v.to_le_bytes()));
        r.geom_points
            .iter()
            .for_each(|c| out.extend_from_slice(&c.lat_e7.to_le_bytes()));
        r.geom_points
            .iter()
            .for_each(|c| out.extend_from_slice(&c.lon_e7.to_le_bytes()));
        out
    }

    /// Escribe el grafo en `writer`.
    pub fn write_to<W: Write>(&self, mut writer: W) -> io::Result<()> {
        writer.write_all(&self.to_bytes())
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::graph::{Direction, GraphBuilder};

    fn sample() -> Graph {
        let mut b = GraphBuilder::new(GraphMeta {
            osm_snapshot_unix: 1_765_152_000,
            source_sha256: [7; 32],
            engine_version: "0.1.0".into(),
        });
        b.add_node(100, Coord::new(-177_800_000, -631_800_000))
            .add_node(200, Coord::new(-177_810_000, -631_800_000))
            .add_node(300, Coord::new(-177_810_000, -631_810_000));
        b.add_segment(
            1,
            100,
            200,
            Direction::Both,
            1500,
            1100,
            &[Coord::new(-177_805_000, -631_799_000)],
        );
        b.add_segment(2, 200, 300, Direction::Forward, 1600, 1060, &[]);
        b.build().unwrap()
    }

    fn put_u32(bytes: &mut [u8], at: usize, v: u32) {
        bytes[at..at + 4].copy_from_slice(&v.to_le_bytes());
    }

    #[test]
    fn round_trip_is_identity() {
        let g = sample();
        let bytes = g.to_bytes();
        assert_eq!(bytes.len() as u64, expected_len(3, 3, 2));
        assert_eq!(bytes.len(), 260);
        let back = Graph::from_bytes(&bytes).unwrap();
        assert_eq!(back, g);
        assert_eq!(back.to_bytes(), bytes);
        let mut buf = Vec::new();
        g.write_to(&mut buf).unwrap();
        assert_eq!(Graph::read_from(buf.as_slice()).unwrap(), g);
        assert_eq!(back.meta().engine_version, "0.1.0");
        assert_eq!(back.meta().osm_snapshot_unix, 1_765_152_000);
    }

    #[test]
    fn header_errors() {
        let bytes = sample().to_bytes();
        assert_eq!(
            Graph::from_bytes(&[]),
            Err(FormatError::Truncated {
                expected: 104,
                actual: 0
            })
        );
        let mut b = bytes.clone();
        b[0] = b'X';
        assert_eq!(Graph::from_bytes(&b), Err(FormatError::BadMagic));
        assert_eq!(Graph::from_bytes(&b[..20]), Err(FormatError::BadMagic));
        let mut b = bytes.clone();
        put_u32(&mut b, 8, 2);
        assert_eq!(
            Graph::from_bytes(&b),
            Err(FormatError::UnsupportedVersion(2))
        );
        let mut b = bytes.clone();
        put_u32(&mut b, 12, 1);
        assert_eq!(Graph::from_bytes(&b), Err(FormatError::NonZeroReserved));
        let mut b = bytes.clone();
        b[72] = 0xFF;
        assert_eq!(
            Graph::from_bytes(&b),
            Err(FormatError::InvalidEngineVersion)
        );
        let mut b = bytes.clone();
        put_u32(&mut b, 16, u32::MAX);
        assert_eq!(Graph::from_bytes(&b), Err(FormatError::TooLarge));
        // Conteo de nodos enorme: se rechaza por tamaño sin reservar memoria.
        let mut b = bytes.clone();
        put_u32(&mut b, 16, 1_000_000_000);
        assert!(matches!(
            Graph::from_bytes(&b),
            Err(FormatError::Truncated { .. })
        ));
        let n = bytes.len() as u64;
        assert_eq!(
            Graph::from_bytes(&bytes[..bytes.len() - 1]),
            Err(FormatError::Truncated {
                expected: n,
                actual: n - 1
            })
        );
        let mut b = bytes.clone();
        b.push(0);
        assert_eq!(
            Graph::from_bytes(&b),
            Err(FormatError::TrailingBytes {
                expected: n,
                actual: n + 1
            })
        );
    }

    #[test]
    fn content_errors() {
        let bytes = sample().to_bytes();
        let ids = HEADER_LEN;
        let lat = ids + 24;
        let offsets = ids + 16 * 3;
        let targets = offsets + 16;
        let geom_offsets = targets + 20 * 3;
        // IDs no crecientes.
        let mut b = bytes.clone();
        b[ids + 8..ids + 16].copy_from_slice(&50i64.to_le_bytes());
        assert_eq!(
            Graph::from_bytes(&b),
            Err(FormatError::NodeIdsNotIncreasing { index: 1 })
        );
        // Coordenada fuera de rango.
        let mut b = bytes.clone();
        b[lat..lat + 4].copy_from_slice(&i32::MAX.to_le_bytes());
        assert_eq!(
            Graph::from_bytes(&b),
            Err(FormatError::CoordinateOutOfRange { index: 0 })
        );
        // offsets no monótonos.
        let mut b = bytes.clone();
        put_u32(&mut b, offsets + 8, 0);
        assert_eq!(
            Graph::from_bytes(&b),
            Err(FormatError::BadOffsets { index: 2 })
        );
        let mut b = bytes.clone();
        put_u32(&mut b, offsets, 1);
        assert_eq!(
            Graph::from_bytes(&b),
            Err(FormatError::BadOffsets { index: 0 })
        );
        // Destino fuera de rango.
        let mut b = bytes.clone();
        put_u32(&mut b, targets, 3);
        assert_eq!(
            Graph::from_bytes(&b),
            Err(FormatError::TargetOutOfRange { edge: 0 })
        );
        // offsets de geometría que no terminan en la cantidad de puntos.
        let mut b = bytes.clone();
        put_u32(&mut b, geom_offsets + 12, 1);
        assert_eq!(
            Graph::from_bytes(&b),
            Err(FormatError::BadGeometryOffsets { index: 3 })
        );
    }
}
