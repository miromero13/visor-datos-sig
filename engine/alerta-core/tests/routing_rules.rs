//! Reglas de aceptación de E4.2 (plan, sección 6) sobre grafos sintéticos.

mod common;

use alerta_core::units::penalized_cost;
use alerta_core::{
    ActiveRestrictions, Algorithm, Coord, Direction, EdgeInput, Graph, GraphBuilder, Restriction,
    RestrictionKind, Route, RouteError, SnapIndex, route_nodes, route_snapped,
};
use common::{Net, coord, grid, meta};

fn idx(g: &Graph, osm: i64) -> u32 {
    g.node_index(osm).expect("nodo")
}

/// Ruta por Dijkstra comprobando que A* da el mismo costo (o el mismo error).
fn route(g: &Graph, from: i64, to: i64, r: &ActiveRestrictions) -> Result<Route, RouteError> {
    let d = route_nodes(g, idx(g, from), idx(g, to), r, Algorithm::Dijkstra);
    let a = route_nodes(g, idx(g, from), idx(g, to), r, Algorithm::AStar);
    assert_eq!(d.as_ref().map(|x| x.cost_ms), a.as_ref().map(|x| x.cost_ms));
    if let Ok(x) = &d {
        assert_consistent(g, x, r);
    }
    d
}

/// La ruta es un camino conexo, sin aristas bloqueadas, y sus totales cuadran.
fn assert_consistent(g: &Graph, x: &Route, r: &ActiveRestrictions) {
    assert_eq!(
        x.nodes.len(),
        x.edges.len() + usize::from(!x.nodes.is_empty())
    );
    for (i, e) in x.edges.iter().enumerate() {
        assert_eq!(g.edge_source(*e), x.nodes[i]);
        assert_eq!(g.edge_target(*e), x.nodes[i + 1]);
        assert!(!r.is_blocked(*e));
    }
    let cost: u64 = x
        .edges
        .iter()
        .map(|e| r.effective_cost(g, *e).unwrap())
        .sum::<u64>()
        + x.start.map_or(0, |l| l.cost_ms)
        + x.end.map_or(0, |l| l.cost_ms);
    assert_eq!(cost, x.cost_ms);
    let len: u64 = x
        .edges
        .iter()
        .map(|e| u64::from(g.edge_length_cm(*e)))
        .sum::<u64>()
        + x.start.map_or(0, |l| u64::from(l.length_cm))
        + x.end.map_or(0, |l| u64::from(l.length_cm));
    assert_eq!(len, x.length_cm);
}

fn none() -> ActiveRestrictions {
    ActiveRestrictions::none()
}

#[test]
fn intermediate_crossing_connects() {
    // W–X–E y N–X–S comparten el nodo X.
    let g = Net::new()
        .node(1, 1, 0)
        .node(2, 1, 1)
        .node(3, 1, 2)
        .node(4, 0, 1)
        .node(5, 2, 1)
        .seg(1, 1, 2, Direction::Both)
        .seg(2, 2, 3, Direction::Both)
        .seg(3, 4, 2, Direction::Both)
        .seg(4, 2, 5, Direction::Both)
        .build();
    let r = route(&g, 1, 5, &none()).unwrap();
    assert_eq!(r.node_osm_ids(&g), [1, 2, 5]);
    assert_eq!(r.segment_ids(&g), [1, 4]);
    let r = route(&g, 4, 3, &none()).unwrap();
    assert_eq!(r.node_osm_ids(&g), [4, 2, 3]);
}

#[test]
fn bridge_does_not_connect_to_street_below() {
    // La calle A–B (este–oeste) y el puente C–D (norte–sur) se cruzan en (1, 1)
    // sin compartir nodo.
    let mut net = Net::new();
    net.node(10, 1, 0)
        .node(11, 1, 2)
        .node(12, 0, 1)
        .node(13, 2, 1)
        .seg(20, 10, 11, Direction::Both)
        .seg(21, 12, 13, Direction::Both);
    let g = net.build();
    assert_eq!(route(&g, 10, 12, &none()), Err(RouteError::SinRuta));
    assert_eq!(route(&g, 11, 13, &none()), Err(RouteError::SinRuta));
    // Con una rampa lejos del cruce, la ruta va por la rampa, nunca por el cruce.
    net.seg(22, 11, 13, Direction::Both);
    let g = net.build();
    let r = route(&g, 10, 12, &none()).unwrap();
    assert_eq!(r.node_osm_ids(&g), [10, 11, 13, 12]);
    assert_eq!(r.segment_ids(&g), [20, 22, 21]);
}

#[test]
fn oneway_is_not_traversed_backwards() {
    let mut net = Net::new();
    net.node(30, 0, 0)
        .node(31, 0, 1)
        .seg(40, 30, 31, Direction::Forward);
    let g = net.build();
    assert_eq!(route(&g, 30, 31, &none()).unwrap().segment_ids(&g), [40]);
    assert_eq!(route(&g, 31, 30, &none()), Err(RouteError::SinRuta));
    // oneway=-1: solo destino→origen.
    let mut back = Net::new();
    back.node(30, 0, 0)
        .node(31, 0, 1)
        .seg(40, 30, 31, Direction::Backward);
    let gb = back.build();
    assert_eq!(route(&gb, 30, 31, &none()), Err(RouteError::SinRuta));
    assert!(route(&gb, 31, 30, &none()).is_ok());
    // Con un desvío de doble sentido, se rodea en lugar de ir a contramano.
    net.node(32, 1, 1)
        .seg(41, 31, 32, Direction::Both)
        .seg(42, 32, 30, Direction::Both);
    let g = net.build();
    let r = route(&g, 31, 30, &none()).unwrap();
    assert_eq!(r.node_osm_ids(&g), [31, 32, 30]);
    assert_eq!(r.segment_ids(&g), [41, 42]);
}

/// S–T directo (tramo 60) o por U (61, 62), más largo.
fn two_paths() -> Graph {
    Net::new()
        .node(50, 0, 0)
        .node(51, 0, 2)
        .node(52, 1, 1)
        .seg(60, 50, 51, Direction::Both)
        .seg(61, 50, 52, Direction::Both)
        .seg(62, 52, 51, Direction::Both)
        .build()
}

fn restriction(segment_id: i64, kind: RestrictionKind) -> Restriction {
    Restriction {
        segment_id,
        kind,
        desde: 1_000,
        hasta: 2_000,
    }
}

#[test]
fn active_block_detours_and_expired_block_is_ignored() {
    let g = two_paths();
    let block = [restriction(60, RestrictionKind::Bloqueo)];
    let direct = route(&g, 50, 51, &none()).unwrap();
    assert_eq!(direct.segment_ids(&g), [60]);
    for t in [1_000, 1_500, 1_999] {
        let r = ActiveRestrictions::new(&g, &block, t).unwrap();
        let x = route(&g, 50, 51, &r).unwrap();
        assert_eq!(x.segment_ids(&g), [61, 62], "t = {t}");
        assert!(x.cost_ms > direct.cost_ms);
    }
    // Vencida (t = hasta) o aún no vigente (t < desde): no afecta.
    for t in [2_000, 5_000, 999] {
        let r = ActiveRestrictions::new(&g, &block, t).unwrap();
        assert_eq!(route(&g, 50, 51, &r).unwrap(), direct, "t = {t}");
    }
}

#[test]
fn no_alternative_is_sin_ruta() {
    let g = two_paths();
    let r = ActiveRestrictions::new(
        &g,
        &[
            restriction(60, RestrictionKind::Bloqueo),
            restriction(62, RestrictionKind::Bloqueo),
        ],
        1_500,
    )
    .unwrap();
    assert_eq!(route(&g, 50, 51, &r), Err(RouteError::SinRuta));
    // Un bloqueo en ambos sentidos: tampoco se vuelve.
    assert_eq!(route(&g, 51, 50, &r), Err(RouteError::SinRuta));
}

#[test]
fn penalty_raises_cost_but_never_yields_sin_ruta() {
    let g = two_paths();
    let base = route(&g, 50, 51, &none()).unwrap();
    let detour = {
        let r = ActiveRestrictions::new(&g, &[restriction(60, RestrictionKind::Bloqueo)], 1_500)
            .unwrap();
        route(&g, 50, 51, &r).unwrap()
    };
    let pen = |f| RestrictionKind::Penalizacion { factor_permille: f };
    // Penalización leve: sigue directo con costo ⌈c × 1,2⌉.
    let r = ActiveRestrictions::new(&g, &[restriction(60, pen(1_200))], 1_500).unwrap();
    let x = route(&g, 50, 51, &r).unwrap();
    assert_eq!(x.segment_ids(&g), [60]);
    assert_eq!(x.cost_ms, penalized_cost(base.cost_ms, 1_200));
    assert!(x.cost_ms > base.cost_ms);
    assert_eq!(x.length_cm, base.length_cm);
    // Penalización fuerte: conviene el desvío.
    let r = ActiveRestrictions::new(&g, &[restriction(60, pen(3_000))], 1_500).unwrap();
    assert_eq!(route(&g, 50, 51, &r).unwrap(), detour);
    // Todo penalizado ×1000: sigue habiendo ruta.
    let all: Vec<_> = [60, 61, 62]
        .map(|s| restriction(s, pen(1_000_000)))
        .to_vec();
    let r = ActiveRestrictions::new(&g, &all, 1_500).unwrap();
    let x = route(&g, 50, 51, &r).unwrap();
    assert_eq!(x.segment_ids(&g), [60]);
    assert_eq!(x.cost_ms, base.cost_ms * 1_000);
}

#[test]
fn equal_costs_break_ties_by_lowest_internal_index() {
    // Rombo S → {A, B} → T con costos iguales.
    let diamond = |a: i64, b: i64| {
        let mut gb = GraphBuilder::new(meta());
        gb.add_node(1, coord(0, 1))
            .add_node(a, coord(1, 0))
            .add_node(b, coord(1, 2))
            .add_node(9, coord(2, 1));
        for (s, from, to) in [(1, 1, a), (2, 1, b), (3, a, 9), (4, b, 9)] {
            gb.add_segment(s, from, to, Direction::Both, 100, 1_000, &[]);
        }
        gb.build().unwrap()
    };
    let g = diamond(2, 3);
    let r = route(&g, 1, 9, &none()).unwrap();
    assert_eq!(r.node_osm_ids(&g), [1, 2, 9]);
    let g = diamond(3, 2);
    let r = route(&g, 1, 9, &none()).unwrap();
    // Ahora el nodo del este tiene el ID menor.
    assert_eq!(r.node_osm_ids(&g), [1, 2, 9]);
    assert_eq!(g.node_coord(idx(&g, 2)), coord(1, 2));
    // Aristas paralelas del mismo costo: gana la de menor índice.
    let mut gb = GraphBuilder::new(meta());
    gb.add_node(1, coord(0, 0)).add_node(2, coord(0, 1));
    for s in [8, 7] {
        gb.add_edge(EdgeInput {
            from_osm: 1,
            to_osm: 2,
            cost_ms: 50,
            length_cm: 900,
            segment_id: s,
            geometry: vec![],
        });
    }
    let g = gb.build().unwrap();
    assert_eq!(route(&g, 1, 2, &none()).unwrap().segment_ids(&g), [7]);
}

#[test]
fn same_node_is_zero_route_and_bad_index_is_error() {
    let g = grid(2, 2);
    let r = route(&g, 1, 1, &none()).unwrap();
    assert_eq!((r.nodes.len(), r.cost_ms, r.length_cm), (1, 0, 0));
    assert_eq!(
        route_nodes(&g, 0, 99, &none(), Algorithm::Dijkstra),
        Err(RouteError::NodeOutOfRange(99))
    );
}

fn between(a: Coord, b: Coord, t: f64, north_m: f64) -> Coord {
    let lat = a.lat_deg() + (b.lat_deg() - a.lat_deg()) * t + north_m / 110_600.0;
    let lon = a.lon_deg() + (b.lon_deg() - a.lon_deg()) * t;
    Coord::from_degrees(lat, lon).unwrap()
}

fn snapped(g: &Graph, o: Coord, d: Coord, r: &ActiveRestrictions) -> Result<Route, RouteError> {
    let idx = SnapIndex::new(g);
    let so = idx.snap(g, o, 3_000).unwrap();
    let sd = idx.snap(g, d, 3_000).unwrap();
    let x = route_snapped(g, &so, &sd, r, Algorithm::Dijkstra);
    let y = route_snapped(g, &so, &sd, r, Algorithm::AStar);
    assert_eq!(x.as_ref().map(|q| q.cost_ms), y.as_ref().map(|q| q.cost_ms));
    if let Ok(q) = &x {
        assert_consistent(g, q, r);
    }
    x
}

#[test]
fn reported_length_includes_access_segments() {
    let g = grid(3, 3);
    // Origen a mitad de (0,0)–(0,1), 8 m al norte; destino a mitad de (2,1)–(2,2).
    let o = between(coord(0, 0), coord(0, 1), 0.5, 8.0);
    let d = between(coord(2, 1), coord(2, 2), 0.5, -8.0);
    let r = snapped(&g, o, d, &none()).unwrap();
    let start = r.start.unwrap();
    let end = r.end.unwrap();
    let half = |e: u32| g.edge_length_cm(e) / 2;
    assert!(start.length_cm.abs_diff(half(start.edge)) <= 2, "{start:?}");
    assert!(end.length_cm.abs_diff(half(end.edge)) <= 2, "{end:?}");
    let inner: u64 = r
        .edges
        .iter()
        .map(|e| u64::from(g.edge_length_cm(*e)))
        .sum();
    assert_eq!(
        r.length_cm,
        inner + u64::from(start.length_cm) + u64::from(end.length_cm)
    );
    assert!(r.length_cm > inner);
}

#[test]
fn same_edge_goes_direct_unless_oneway_forbids_it() {
    let mut net = Net::new();
    net.node(1, 0, 0)
        .node(2, 0, 2)
        .seg(5, 1, 2, Direction::Forward);
    let g = net.build();
    let a = between(coord(0, 0), coord(0, 2), 0.25, 3.0);
    let b = between(coord(0, 0), coord(0, 2), 0.75, 3.0);
    let r = snapped(&g, a, b, &none()).unwrap();
    assert!(r.nodes.is_empty() && r.edges.is_empty() && r.end.is_none());
    let leg = r.start.unwrap();
    assert_eq!(leg.segment_id, 5);
    assert!(leg.length_cm.abs_diff(g.edge_length_cm(0) / 2) <= 2);
    // A contramano sobre el mismo tramo de sentido único: no hay ruta.
    assert_eq!(snapped(&g, b, a, &none()), Err(RouteError::SinRuta));
    // Con un tramo bloqueado no se puede ni recorrer en parte.
    let r = ActiveRestrictions::new(
        &g,
        &[Restriction {
            segment_id: 5,
            kind: RestrictionKind::Bloqueo,
            desde: 0,
            hasta: 10,
        }],
        5,
    )
    .unwrap();
    assert_eq!(snapped(&g, a, b, &r), Err(RouteError::SinRuta));
}

#[test]
fn snapped_route_detours_around_active_block() {
    let g = grid(3, 3);
    let o = between(coord(0, 0), coord(0, 1), 0.5, 5.0);
    let d = between(coord(2, 1), coord(2, 2), 0.5, -5.0);
    let free = snapped(&g, o, d, &none()).unwrap();
    assert!(!free.edges.is_empty());
    let block = |s| Restriction {
        segment_id: s,
        kind: RestrictionKind::Bloqueo,
        desde: 0,
        hasta: 10,
    };
    let middle = g.edge_segment_id(free.edges[0]);
    let r = ActiveRestrictions::new(&g, &[block(middle)], 5).unwrap();
    let detour = snapped(&g, o, d, &r).unwrap();
    assert!(!detour.segment_ids(&g).contains(&middle));
    assert!(detour.cost_ms >= free.cost_ms);
    // Vencido: la ruta vuelve a ser la libre.
    let r = ActiveRestrictions::new(&g, &[block(middle)], 10).unwrap();
    assert_eq!(snapped(&g, o, d, &r).unwrap(), free);
    // Bloqueado el tramo donde está el origen: no se puede salir.
    let r = ActiveRestrictions::new(&g, &[block(free.start.unwrap().segment_id)], 5).unwrap();
    assert_eq!(snapped(&g, o, d, &r), Err(RouteError::SinRuta));
}
