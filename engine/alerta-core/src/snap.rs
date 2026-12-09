//! Ajuste de un punto al tramo más cercano (contrato, sección 6).
//!
//! Se indexan con un R-tree (`rstar`) los segmentos rectos de la geometría de cada
//! tramo proyectada a UTM 20S, y la distancia se mide en metros sobre esa
//! proyección. Un tramo de doble sentido se indexa una sola vez, por su arista de
//! menor índice ("representante").

use std::fmt;

use rstar::RTree;
use rstar::primitives::{GeomWithData, Line};

use crate::graph::Graph;
use crate::projection::Utm20S;
use crate::units::{Coord, distance};

type Piece = GeomWithData<Line<[f64; 2]>, (u32, u32)>;

/// Resultado del ajuste.
#[derive(Clone, Copy, Debug, PartialEq)]
pub struct Snap {
    /// Arista representante del tramo (la de menor índice entre ella y su gemela).
    pub edge: u32,
    /// `IdTramo`.
    pub segment_id: i64,
    /// Distancia a lo largo de la geometría de `edge` desde su origen, en cm
    /// (`round(fracción × longitud_cm)`).
    pub offset_cm: u32,
    /// Fracción de la geometría de `edge` recorrida hasta el punto ajustado, en [0, 1].
    pub fraction: f64,
    /// Pieza recta de la geometría de `edge` que contiene el punto ajustado: está
    /// entre los vértices `piece` y `piece + 1` de [`Graph::edge_polyline`]. Ante un
    /// punto sobre un vértice compartido, la pieza de menor índice.
    pub piece: u32,
    /// Distancia del punto original al tramo, en cm (redondeada).
    pub distance_cm: u32,
    /// Punto ajustado, redondeado a 10⁻⁷ grados.
    pub snapped: Coord,
    /// Punto ajustado en UTM 20S (metros), sin redondear.
    pub projected: [f64; 2],
}

/// Error de ajuste.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum SnapError {
    /// No hay tramo a la distancia máxima o menos.
    FueraDeRed {
        /// Distancia al tramo más cercano en cm, si existe alguno.
        nearest_cm: Option<u32>,
    },
    /// La coordenada está fuera de rango.
    InvalidCoord,
}

impl fmt::Display for SnapError {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        match self {
            Self::FueraDeRed {
                nearest_cm: Some(d),
            } => {
                write!(f, "FueraDeRed: el tramo más cercano está a {d} cm")
            }
            Self::FueraDeRed { nearest_cm: None } => {
                write!(f, "FueraDeRed: el grafo no tiene tramos")
            }
            Self::InvalidCoord => write!(f, "coordenada inválida"),
        }
    }
}

impl std::error::Error for SnapError {}

/// Índice espacial de los tramos de un grafo.
#[derive(Clone, Debug)]
pub struct SnapIndex {
    tree: RTree<Piece>,
    utm: Utm20S,
}

impl SnapIndex {
    /// Construye el índice para `graph`.
    pub fn new(graph: &Graph) -> Self {
        let utm = Utm20S::new();
        let mut pieces = Vec::new();
        for e in 0..graph.edge_count() {
            if graph.edge_twin(e).is_some_and(|t| t < e) {
                continue;
            }
            let pts: Vec<[f64; 2]> = graph
                .edge_polyline(e)
                .iter()
                .map(|c| utm.forward(*c))
                .collect();
            for (k, w) in pts.windows(2).enumerate() {
                // Fuera de la zona UTM la proyección puede no ser finita; esas piezas
                // no se indexan (el R-tree no admite NaN).
                if !w.iter().flatten().all(|v| v.is_finite()) {
                    continue;
                }
                pieces.push(GeomWithData::new(Line::new(w[0], w[1]), (e, k as u32)));
            }
        }
        Self {
            tree: RTree::bulk_load(pieces),
            utm,
        }
    }

    /// Ajusta `point` al tramo más cercano a `max_distance_cm` o menos.
    ///
    /// Ante dos tramos a la misma distancia gana la arista de menor índice (y dentro
    /// de ella, el segmento recto de menor índice).
    pub fn snap(
        &self,
        graph: &Graph,
        point: Coord,
        max_distance_cm: u32,
    ) -> Result<Snap, SnapError> {
        if !point.is_valid() {
            return Err(SnapError::InvalidCoord);
        }
        let p = self.utm.forward(point);
        if !p.iter().all(|v| v.is_finite()) {
            return Err(SnapError::InvalidCoord);
        }
        let mut iter = self.tree.nearest_neighbor_iter_with_distance_2(p);
        let Some((first, d2)) = iter.next() else {
            return Err(SnapError::FueraDeRed { nearest_cm: None });
        };
        let mut best = first.data;
        for (cand, cd2) in iter {
            if cd2 != d2 {
                break;
            }
            best = best.min(cand.data);
        }
        let (edge, piece) = best;
        let pts: Vec<[f64; 2]> = graph
            .edge_polyline(edge)
            .iter()
            .map(|c| self.utm.forward(*c))
            .collect();
        let (a, b) = (pts[piece as usize], pts[piece as usize + 1]);
        let (dx, dy) = (b[0] - a[0], b[1] - a[1]);
        let len2 = dx * dx + dy * dy;
        let t = if len2 > 0.0 {
            (((p[0] - a[0]) * dx + (p[1] - a[1]) * dy) / len2).clamp(0.0, 1.0)
        } else {
            0.0
        };
        let q = [a[0] + t * dx, a[1] + t * dy];
        let dist_cm = libm::round(distance(p, q) * 100.0);
        let dist_cm_u32 = if dist_cm >= f64::from(u32::MAX) {
            u32::MAX
        } else {
            dist_cm as u32
        };
        if dist_cm > f64::from(max_distance_cm) {
            return Err(SnapError::FueraDeRed {
                nearest_cm: Some(dist_cm_u32),
            });
        }
        let mut total = 0.0;
        let mut before = 0.0;
        for (k, w) in pts.windows(2).enumerate() {
            let l = distance(w[0], w[1]);
            if (k as u32) < piece {
                before += l;
            }
            total += l;
        }
        let along = before + t * distance(a, b);
        let fraction = if total > 0.0 {
            (along / total).clamp(0.0, 1.0)
        } else {
            0.0
        };
        let len = graph.edge_length_cm(edge);
        let offset_cm = (libm::round(fraction * f64::from(len)) as u32).min(len);
        Ok(Snap {
            edge,
            segment_id: graph.edge_segment_id(edge),
            offset_cm,
            fraction,
            piece,
            distance_cm: dist_cm_u32,
            snapped: self.utm.inverse(q).ok_or(SnapError::InvalidCoord)?,
            projected: q,
        })
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::graph::{Direction, GraphBuilder};

    // Calle este–oeste de ~106 m sobre la latitud −17.8.
    fn graph() -> Graph {
        let mut b = GraphBuilder::default();
        b.add_node(1, Coord::new(-178_000_000, -631_800_000))
            .add_node(2, Coord::new(-178_000_000, -631_790_000))
            .add_node(3, Coord::new(-178_010_000, -631_800_000));
        b.add_segment(10, 1, 2, Direction::Both, 10_000, 10_600, &[]);
        b.add_segment(20, 1, 3, Direction::Forward, 10_000, 11_000, &[]);
        b.build().unwrap()
    }

    #[test]
    fn snaps_to_nearest_segment_in_metres() {
        let g = graph();
        let idx = SnapIndex::new(&g);
        // ~11 m al norte del punto medio de la calle 10.
        let s = idx
            .snap(&g, Coord::new(-177_999_000, -631_795_000), 5_000)
            .unwrap();
        assert_eq!(s.segment_id, 10);
        assert_eq!(s.edge, 0);
        assert!((1_100..1_110).contains(&s.distance_cm), "{s:?}");
        assert!((s.fraction - 0.5).abs() < 1e-3, "{s:?}");
        assert_eq!(s.offset_cm, 5_300);
        assert!((s.snapped.lat_e7 - (-178_000_000)).abs() <= 1, "{s:?}");
    }

    #[test]
    fn beyond_max_distance_is_fuera_de_red() {
        let g = graph();
        let idx = SnapIndex::new(&g);
        let err = idx
            .snap(&g, Coord::new(-177_999_000, -631_795_000), 1_000)
            .unwrap_err();
        assert!(
            matches!(err, SnapError::FueraDeRed { nearest_cm: Some(d) } if (1_100..1_110).contains(&d))
        );
        assert_eq!(
            idx.snap(&g, Coord::new(i32::MAX, 0), 1).unwrap_err(),
            SnapError::InvalidCoord
        );
        let empty = GraphBuilder::default().build().unwrap();
        let idx = SnapIndex::new(&empty);
        assert_eq!(
            idx.snap(&empty, Coord::new(0, 0), 100).unwrap_err(),
            SnapError::FueraDeRed { nearest_cm: None }
        );
    }

    #[test]
    fn equidistant_tie_goes_to_lowest_edge() {
        let g = graph();
        let idx = SnapIndex::new(&g);
        // El nodo 1 es extremo común: distancia 0 a los dos tramos.
        let s = idx
            .snap(&g, Coord::new(-178_000_000, -631_800_000), 100)
            .unwrap();
        assert_eq!(s.edge, 0);
        assert_eq!(s.distance_cm, 0);
        assert_eq!(s.offset_cm, 0);
    }
}
