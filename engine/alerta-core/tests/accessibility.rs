//! Accesibilidad multiorigen y agregación H3 (PT-54).

mod common;

use alerta_core::access::NodeCells;
use alerta_core::{
    ACCESS_H3_RESOLUTION, AccessOrigin, ActiveRestrictions, Direction, GraphBuilder, Restriction,
    RestrictionKind, RouteError, SnapIndex, accessibility_by_cell, multi_source_costs,
};
use common::{coord, grid, meta};
use h3o::LatLng;

/// Línea 1–2–3–4–5 con costos fijos de 100 ms por tramo (doble sentido).
fn line() -> alerta_core::Graph {
    let mut b = GraphBuilder::new(meta());
    for i in 0..5 {
        b.add_node(i64::from(i) + 1, coord(0, i * 3));
    }
    for i in 1..5 {
        b.add_segment(i, i, i + 1, Direction::Both, 100, 3_000, &[]);
    }
    b.build().unwrap()
}

#[test]
fn super_source_gives_cost_to_nearest_origin() {
    let g = line();
    let none = ActiveRestrictions::none();
    let costs =
        multi_source_costs(&g, &[AccessOrigin::Node(0), AccessOrigin::Node(4)], &none).unwrap();
    assert_eq!(costs, [Some(0), Some(100), Some(200), Some(100), Some(0)]);
    // Con el tramo 3–4 bloqueado, el nodo 3 solo llega desde el 1.
    let r = ActiveRestrictions::new(
        &g,
        &[Restriction {
            segment_id: 3,
            kind: RestrictionKind::Bloqueo,
            desde: 0,
            hasta: 10,
        }],
        0,
    )
    .unwrap();
    let costs =
        multi_source_costs(&g, &[AccessOrigin::Node(0), AccessOrigin::Node(4)], &r).unwrap();
    assert_eq!(costs, [Some(0), Some(100), Some(200), Some(100), Some(0)]);
    let costs = multi_source_costs(&g, &[AccessOrigin::Node(4)], &r).unwrap();
    assert_eq!(costs, [None, None, None, Some(100), Some(0)]);
    // Penalización ×2 en el tramo 4–5.
    let r = ActiveRestrictions::new(
        &g,
        &[Restriction {
            segment_id: 4,
            kind: RestrictionKind::Penalizacion {
                factor_permille: 2_000,
            },
            desde: 0,
            hasta: 10,
        }],
        0,
    )
    .unwrap();
    let costs = multi_source_costs(&g, &[AccessOrigin::Node(4)], &r).unwrap();
    assert_eq!(costs, [Some(500), Some(400), Some(300), Some(200), Some(0)]);
    assert_eq!(
        multi_source_costs(&g, &[AccessOrigin::Node(9)], &none),
        Err(RouteError::NodeOutOfRange(9))
    );
}

#[test]
fn snapped_origin_adds_access_cost() {
    let g = line();
    let idx = SnapIndex::new(&g);
    // A mitad del tramo 2–3: 50 ms a cada lado.
    let mid = alerta_core::Coord::new(coord(0, 0).lat_e7 + 100, coord(0, 3).lon_e7 + 15_000);
    let s = idx.snap(&g, mid, 1_000).unwrap();
    assert_eq!(s.segment_id, 2);
    let costs =
        multi_source_costs(&g, &[AccessOrigin::Snapped(s)], &ActiveRestrictions::none()).unwrap();
    assert_eq!(costs, [Some(150), Some(50), Some(50), Some(150), Some(250)]);
}

#[test]
fn cells_hold_the_minimum_over_their_nodes() {
    let g = grid(12, 12);
    let none = ActiveRestrictions::none();
    let origins = [AccessOrigin::Node(0), AccessOrigin::Node(143)];
    let costs = multi_source_costs(&g, &origins, &none).unwrap();
    let cells = accessibility_by_cell(&g, &origins, &none, ACCESS_H3_RESOLUTION).unwrap();
    assert!(cells.windows(2).all(|w| w[0].cell < w[1].cell));
    // Verificación independiente con h3o.
    for c in &cells {
        let expected = (0..g.node_count())
            .filter(|n| {
                let p = g.node_coord(*n);
                u64::from(
                    LatLng::new(p.lat_deg(), p.lon_deg())
                        .unwrap()
                        .to_cell(ACCESS_H3_RESOLUTION),
                ) == c.cell
            })
            .filter_map(|n| costs[n as usize])
            .min();
        assert_eq!(c.min_cost_ms, expected);
    }
    let total: usize = cells.len();
    assert!(total > 1 && total < 144);
    let nc = NodeCells::new(&g, ACCESS_H3_RESOLUTION);
    assert_eq!(nc.aggregate(&costs), cells);
    let unreached = nc.aggregate(&vec![None; 144]);
    assert!(
        unreached
            .iter()
            .all(|c| c.min_cost_ms.is_none() && c.minutes_ceil().is_none())
    );
    assert_eq!(
        alerta_core::CellAccess {
            cell: 0,
            min_cost_ms: Some(60_001)
        }
        .minutes_ceil(),
        Some(2)
    );
}
