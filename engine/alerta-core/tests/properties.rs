//! Propiedades de `alerta-core` con `proptest` (V41).

mod common;

use alerta_core::units::polyline_length_cm;
use alerta_core::{
    ActiveRestrictions, Algorithm, Coord, Direction, Graph, GraphBuilder, Restriction,
    RestrictionKind, RouteError, SnapIndex, route_nodes, route_snapped,
};
use common::{coord, meta};
use proptest::prelude::*;

#[derive(Clone, Debug)]
struct Case {
    nodes: Vec<(i64, (i32, i32))>,
    /// (desde, hasta, sentido, costo, IdTramo) con índices en `nodes`.
    segs: Vec<(usize, usize, u8, u32, i64)>,
}

impl Case {
    fn graph(&self) -> Graph {
        let mut b = GraphBuilder::new(meta());
        for (id, (r, c)) in &self.nodes {
            b.add_node(*id, coord(*r, *c));
        }
        for (a, z, dir, cost, sid) in &self.segs {
            let (ia, pa) = self.nodes[*a];
            let (iz, pz) = self.nodes[*z];
            let len = polyline_length_cm(&[coord(pa.0, pa.1), coord(pz.0, pz.1)]).unwrap();
            let dir = match dir % 3 {
                0 => Direction::Both,
                1 => Direction::Forward,
                _ => Direction::Backward,
            };
            b.add_segment(*sid, ia, iz, dir, *cost, len, &[]);
        }
        b.build().unwrap()
    }
}

fn case() -> impl Strategy<Value = Case> {
    (2usize..18)
        .prop_flat_map(|n| {
            (
                proptest::collection::btree_set(1i64..10_000, n),
                proptest::collection::vec((0i32..8, 0i32..8), n),
                proptest::collection::vec((0..n, 0..n, 0u8..3, 0u32..5_000), 0..(3 * n)),
            )
        })
        .prop_map(|(ids, pos, raw)| Case {
            nodes: ids.into_iter().zip(pos).collect(),
            segs: raw
                .into_iter()
                .enumerate()
                .map(|(i, (a, z, d, c))| (a, z, d, c, 100 + i as i64))
                .collect(),
        })
}

/// Restricciones sobre tramos existentes; `allow_block = false` solo penaliza.
fn restrictions(case: &Case, allow_block: bool) -> impl Strategy<Value = Vec<Restriction>> + use<> {
    let n = case.segs.len().max(1);
    proptest::collection::vec(
        (0..n, any::<bool>(), 1_000u32..20_000, -5i64..5, 0i64..10),
        0..6,
    )
    .prop_map(move |v| {
        v.into_iter()
            .map(|(s, block, f, desde, dur)| Restriction {
                segment_id: 100 + s as i64,
                kind: if block && allow_block {
                    RestrictionKind::Bloqueo
                } else {
                    RestrictionKind::Penalizacion { factor_permille: f }
                },
                desde,
                hasta: desde + dur,
            })
            .collect()
    })
}

/// Distancias exactas por Bellman-Ford con costos efectivos.
fn bellman_ford(g: &Graph, r: &ActiveRestrictions, from: u32) -> Vec<Option<u64>> {
    let mut d = vec![None; g.node_count() as usize];
    d[from as usize] = Some(0u64);
    for _ in 0..g.node_count() {
        let mut changed = false;
        for e in 0..g.edge_count() {
            let (u, v) = (g.edge_source(e), g.edge_target(e));
            if let (Some(du), Some(c)) = (d[u as usize], r.effective_cost(g, e)) {
                let nd = du + c;
                if d[v as usize].is_none_or(|dv| nd < dv) {
                    d[v as usize] = Some(nd);
                    changed = true;
                }
            }
        }
        if !changed {
            break;
        }
    }
    d
}

fn point(seed: (i32, i32)) -> Coord {
    Coord::new(-177_800_000 - seed.0, -631_800_000 + seed.1)
}

proptest! {
    #![proptest_config(ProptestConfig::with_cases(256))]

    /// Una ruta nunca cruza un tramo bloqueado; Dijkstra es óptimo y A* da el mismo costo.
    #[test]
    fn routes_avoid_blocks_and_astar_matches_dijkstra(
        (c, rs) in case().prop_flat_map(|c| { let s = restrictions(&c, true); (Just(c), s) }),
        t in -5i64..10,
    ) {
        let g = c.graph();
        let r = ActiveRestrictions::new(&g, &rs, t).unwrap();
        let blocked: Vec<i64> = rs.iter()
            .filter(|x| x.is_active(t) && x.kind == RestrictionKind::Bloqueo)
            .map(|x| x.segment_id)
            .collect();
        for from in 0..g.node_count() {
            let exact = bellman_ford(&g, &r, from);
            for to in 0..g.node_count() {
                let d = route_nodes(&g, from, to, &r, Algorithm::Dijkstra);
                let a = route_nodes(&g, from, to, &r, Algorithm::AStar);
                prop_assert_eq!(d.as_ref().map(|x| x.cost_ms).ok(), exact[to as usize]);
                prop_assert_eq!(a.as_ref().map(|x| x.cost_ms).ok(), exact[to as usize]);
                for x in [&d, &a].into_iter().flatten() {
                    for s in x.segment_ids(&g) {
                        prop_assert!(!blocked.contains(&s), "cruza el tramo bloqueado {}", s);
                    }
                    let cost: u64 = x.edges.iter().map(|e| r.effective_cost(&g, *e).unwrap()).sum();
                    prop_assert_eq!(cost, x.cost_ms);
                }
            }
        }
    }

    /// Las penalizaciones nunca producen SinRuta cuando existe un camino sin restricciones.
    #[test]
    fn penalties_never_yield_sin_ruta(
        (c, rs) in case().prop_flat_map(|c| { let s = restrictions(&c, false); (Just(c), s) }),
        t in -5i64..10,
        pts in proptest::collection::vec(((0i32..80_000), (0i32..80_000)), 2),
    ) {
        let g = c.graph();
        let r = ActiveRestrictions::new(&g, &rs, t).unwrap();
        let free = ActiveRestrictions::none();
        for from in 0..g.node_count() {
            for to in 0..g.node_count() {
                let base = route_nodes(&g, from, to, &free, Algorithm::Dijkstra);
                let pen = route_nodes(&g, from, to, &r, Algorithm::AStar);
                prop_assert_eq!(base.is_ok(), pen.is_ok());
                if let (Ok(b), Ok(p)) = (&base, &pen) {
                    prop_assert!(p.cost_ms >= b.cost_ms);
                }
            }
        }
        // Lo mismo entre puntos ajustados a la red, con A* = Dijkstra.
        let idx = SnapIndex::new(&g);
        if let (Ok(so), Ok(sd)) = (
            idx.snap(&g, point(pts[0]), u32::MAX),
            idx.snap(&g, point(pts[1]), u32::MAX),
        ) {
            let base = route_snapped(&g, &so, &sd, &free, Algorithm::Dijkstra);
            let pen_d = route_snapped(&g, &so, &sd, &r, Algorithm::Dijkstra);
            let pen_a = route_snapped(&g, &so, &sd, &r, Algorithm::AStar);
            prop_assert_eq!(base.is_ok(), pen_d.is_ok());
            prop_assert_eq!(pen_d.map(|x| x.cost_ms), pen_a.map(|x| x.cost_ms));
        }
    }

    /// A* = Dijkstra también entre puntos ajustados con bloqueos.
    #[test]
    fn snapped_astar_matches_dijkstra(
        (c, rs) in case().prop_flat_map(|c| { let s = restrictions(&c, true); (Just(c), s) }),
        t in -5i64..10,
        pts in proptest::collection::vec(((0i32..80_000), (0i32..80_000)), 2),
    ) {
        let g = c.graph();
        let r = ActiveRestrictions::new(&g, &rs, t).unwrap();
        let idx = SnapIndex::new(&g);
        if let (Ok(so), Ok(sd)) = (
            idx.snap(&g, point(pts[0]), u32::MAX),
            idx.snap(&g, point(pts[1]), u32::MAX),
        ) {
            let d = route_snapped(&g, &so, &sd, &r, Algorithm::Dijkstra);
            let a = route_snapped(&g, &so, &sd, &r, Algorithm::AStar);
            prop_assert_eq!(d.as_ref().map(|x| x.cost_ms), a.as_ref().map(|x| x.cost_ms));
            if let Ok(x) = d {
                for e in x.edges.iter().chain(x.start.iter().map(|l| &l.edge)).chain(x.end.iter().map(|l| &l.edge)) {
                    prop_assert!(!r.is_blocked(*e));
                }
                // Geometría: de punto ajustado a punto ajustado, sin vértices repetidos
                // seguidos, y cada tramo recorrido empieza donde terminó el anterior.
                prop_assert_eq!(x.geometry.first(), Some(&so.snapped));
                prop_assert_eq!(x.geometry.last(), Some(&sd.snapped));
                prop_assert!(x.geometry.windows(2).all(|w| w[0] != w[1]));
                let tr = x.traversed_segments(&g);
                prop_assert_eq!(tr.iter().map(|s| s.segment_id).collect::<Vec<_>>(), x.segment_ids(&g));
                for w in tr.windows(2) {
                    prop_assert_eq!(w[0].to_osm, w[1].from_osm);
                }
            } else {
                prop_assert_eq!(d, Err(RouteError::SinRuta));
            }
        }
    }

    /// Escribir y leer el archivo de grafo es la identidad.
    #[test]
    fn format_round_trip(c in case()) {
        let g = c.graph();
        let bytes = g.to_bytes();
        let back = Graph::from_bytes(&bytes).unwrap();
        prop_assert_eq!(&back, &g);
        prop_assert_eq!(back.to_bytes(), bytes);
    }

    /// El lector nunca entra en pánico: bytes arbitrarios o un archivo válido alterado.
    #[test]
    fn reader_never_panics(
        c in case(),
        junk in proptest::collection::vec(any::<u8>(), 0..512),
        flips in proptest::collection::vec((any::<prop::sample::Index>(), any::<u8>()), 1..4),
        cut in any::<prop::sample::Index>(),
    ) {
        let _ = Graph::from_bytes(&junk);
        let mut bytes = c.graph().to_bytes();
        for (i, v) in &flips {
            let k = i.index(bytes.len());
            bytes[k] ^= v;
        }
        if let Ok(g) = Graph::from_bytes(&bytes) {
            // Si pasa la validación, reescribirlo da los mismos bytes y el grafo es
            // usable sin pánico.
            prop_assert_eq!(&g.to_bytes(), &bytes);
            let r = ActiveRestrictions::none();
            if g.node_count() > 0 {
                let _ = route_nodes(&g, 0, g.node_count() - 1, &r, Algorithm::AStar);
            }
            let _ = SnapIndex::new(&g).snap(&g, point((0, 0)), 1_000);
        }
        let _ = Graph::from_bytes(&bytes[..cut.index(bytes.len())]);
    }
}
