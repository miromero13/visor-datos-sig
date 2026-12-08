//! Restricciones de ruteo por tramo con vigencia (contrato, sección 4).

use std::fmt;

use crate::graph::Graph;
use crate::units::penalized_cost;

/// Tipo de restricción.
#[derive(Clone, Copy, Debug, PartialEq, Eq, Hash)]
pub enum RestrictionKind {
    /// La arista no se recorre mientras la restricción esté vigente.
    Bloqueo,
    /// Costo penalizado = ⌈costo × factor / 1000⌉; `factor_permille ≥ 1000`.
    Penalizacion {
        /// Factor en milésimas (1000 = sin cambio).
        factor_permille: u32,
    },
}

/// Restricción sobre todas las aristas de un tramo (`IdTramo`), en ambos sentidos.
#[derive(Clone, Copy, Debug, PartialEq, Eq, Hash)]
pub struct Restriction {
    /// `IdTramo` afectado.
    pub segment_id: i64,
    /// Bloqueo o penalización.
    pub kind: RestrictionKind,
    /// Inicio de vigencia, segundos Unix (incluido).
    pub desde: i64,
    /// Fin de vigencia, segundos Unix (excluido).
    pub hasta: i64,
}

impl Restriction {
    /// La restricción aplica en `t` si `desde ≤ t < hasta`.
    pub fn is_active(&self, t: i64) -> bool {
        self.desde <= t && t < self.hasta
    }
}

/// Error de validación de restricciones.
#[derive(Clone, Debug, PartialEq, Eq)]
pub enum RestrictionError {
    /// Una penalización con factor menor a 1000 bajaría el costo; no se admite.
    FactorBelowOne {
        /// Tramo de la restricción.
        segment_id: i64,
        /// Factor recibido.
        factor_permille: u32,
    },
}

impl fmt::Display for RestrictionError {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        match self {
            Self::FactorBelowOne {
                segment_id,
                factor_permille,
            } => write!(
                f,
                "factor de penalización {factor_permille} < 1000 en el tramo {segment_id}"
            ),
        }
    }
}

impl std::error::Error for RestrictionError {}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
enum EdgeState {
    Blocked,
    Penalized(u32),
}

/// Restricciones vigentes en un instante, resueltas a aristas del grafo.
///
/// Reglas de combinación sobre un mismo tramo: un `Bloqueo` vigente domina; entre
/// varias `Penalizacion` vigentes se aplica el factor mayor (no se multiplican).
/// Las restricciones sobre tramos que no existen en el grafo se ignoran y se
/// informan en [`ActiveRestrictions::unknown_segments`].
#[derive(Clone, Debug, Default)]
pub struct ActiveRestrictions {
    /// Bit por arista: 1 si tiene una restricción vigente.
    mask: Vec<u64>,
    /// (arista, estado) ordenado por arista.
    entries: Vec<(u32, EdgeState)>,
    unknown: Vec<i64>,
}

impl ActiveRestrictions {
    /// Sin restricciones.
    pub fn none() -> Self {
        Self::default()
    }

    /// Resuelve las restricciones vigentes en `t` (segundos Unix).
    pub fn new(
        graph: &Graph,
        restrictions: &[Restriction],
        t: i64,
    ) -> Result<Self, RestrictionError> {
        for r in restrictions {
            if let RestrictionKind::Penalizacion { factor_permille } = r.kind
                && factor_permille < 1000
            {
                return Err(RestrictionError::FactorBelowOne {
                    segment_id: r.segment_id,
                    factor_permille,
                });
            }
        }
        let mut entries: Vec<(u32, EdgeState)> = Vec::new();
        let mut unknown = Vec::new();
        for r in restrictions.iter().filter(|r| r.is_active(t)) {
            let mut found = false;
            for e in graph.edges_of_segment(r.segment_id) {
                found = true;
                entries.push((
                    e,
                    match r.kind {
                        RestrictionKind::Bloqueo => EdgeState::Blocked,
                        RestrictionKind::Penalizacion { factor_permille } => {
                            EdgeState::Penalized(factor_permille)
                        }
                    },
                ));
            }
            if !found {
                unknown.push(r.segment_id);
            }
        }
        entries.sort_by_key(|(e, _)| *e);
        let mut merged: Vec<(u32, EdgeState)> = Vec::with_capacity(entries.len());
        for (e, s) in entries {
            match merged.last_mut() {
                Some((last, prev)) if *last == e => *prev = combine(*prev, s),
                _ => merged.push((e, s)),
            }
        }
        let mut mask = vec![0u64; (graph.edge_count() as usize).div_ceil(64)];
        for (e, _) in &merged {
            mask[*e as usize / 64] |= 1u64 << (*e % 64);
        }
        unknown.sort_unstable();
        unknown.dedup();
        Ok(Self {
            mask,
            entries: merged,
            unknown,
        })
    }

    /// `IdTramo` de restricciones vigentes que no existen en el grafo.
    pub fn unknown_segments(&self) -> &[i64] {
        &self.unknown
    }

    /// `true` si no hay ninguna restricción vigente.
    pub fn is_empty(&self) -> bool {
        self.entries.is_empty()
    }

    /// `true` si la arista está bloqueada.
    pub fn is_blocked(&self, edge: u32) -> bool {
        matches!(self.state(edge), Some(EdgeState::Blocked))
    }

    /// Costo efectivo de la arista en ms, o `None` si está bloqueada.
    #[inline]
    pub fn effective_cost(&self, graph: &Graph, edge: u32) -> Option<u64> {
        let base = u64::from(graph.edge_cost_ms(edge));
        match self.state(edge) {
            None => Some(base),
            Some(EdgeState::Blocked) => None,
            Some(EdgeState::Penalized(f)) => Some(penalized_cost(base, f)),
        }
    }

    #[inline]
    fn state(&self, edge: u32) -> Option<EdgeState> {
        let word = self.mask.get(edge as usize / 64)?;
        if word & (1u64 << (edge % 64)) == 0 {
            return None;
        }
        self.entries
            .binary_search_by_key(&edge, |(e, _)| *e)
            .ok()
            .map(|i| self.entries[i].1)
    }
}

fn combine(a: EdgeState, b: EdgeState) -> EdgeState {
    match (a, b) {
        (EdgeState::Blocked, _) | (_, EdgeState::Blocked) => EdgeState::Blocked,
        (EdgeState::Penalized(x), EdgeState::Penalized(y)) => EdgeState::Penalized(x.max(y)),
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::graph::{Direction, GraphBuilder};
    use crate::units::Coord;

    fn graph() -> Graph {
        let mut b = GraphBuilder::default();
        b.add_node(1, Coord::new(-177_800_000, -631_800_000))
            .add_node(2, Coord::new(-177_810_000, -631_800_000));
        b.add_segment(10, 1, 2, Direction::Both, 1000, 1000, &[]);
        b.build().unwrap()
    }

    fn r(kind: RestrictionKind, desde: i64, hasta: i64) -> Restriction {
        Restriction {
            segment_id: 10,
            kind,
            desde,
            hasta,
        }
    }

    #[test]
    fn validity_window_is_half_open() {
        let x = r(RestrictionKind::Bloqueo, 100, 200);
        assert!(!x.is_active(99));
        assert!(x.is_active(100));
        assert!(x.is_active(199));
        assert!(!x.is_active(200));
    }

    #[test]
    fn block_dominates_and_max_penalty_wins() {
        let g = graph();
        let p = |f| RestrictionKind::Penalizacion { factor_permille: f };
        let a = ActiveRestrictions::new(&g, &[r(p(1500), 0, 10), r(p(2000), 0, 10)], 5).unwrap();
        assert_eq!(a.effective_cost(&g, 0), Some(2000));
        assert_eq!(a.effective_cost(&g, 1), Some(2000));
        let a = ActiveRestrictions::new(
            &g,
            &[r(p(1500), 0, 10), r(RestrictionKind::Bloqueo, 0, 10)],
            5,
        )
        .unwrap();
        assert!(a.is_blocked(0) && a.is_blocked(1));
        assert_eq!(a.effective_cost(&g, 0), None);
        // Fuera de vigencia no afecta.
        let a = ActiveRestrictions::new(&g, &[r(RestrictionKind::Bloqueo, 0, 10)], 10).unwrap();
        assert!(a.is_empty());
        assert_eq!(a.effective_cost(&g, 0), Some(1000));
    }

    #[test]
    fn rejects_factor_below_one_and_reports_unknown_segments() {
        let g = graph();
        let bad = r(
            RestrictionKind::Penalizacion {
                factor_permille: 999,
            },
            0,
            10,
        );
        assert_eq!(
            ActiveRestrictions::new(&g, &[bad], 5).unwrap_err(),
            RestrictionError::FactorBelowOne {
                segment_id: 10,
                factor_permille: 999
            }
        );
        let other = Restriction {
            segment_id: 99,
            kind: RestrictionKind::Bloqueo,
            desde: 0,
            hasta: 10,
        };
        let a = ActiveRestrictions::new(&g, &[other, other], 5).unwrap();
        assert_eq!(a.unknown_segments(), &[99]);
        assert!(a.is_empty());
    }
}
