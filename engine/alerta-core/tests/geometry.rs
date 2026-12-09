//! Geometría de la ruta (decisión L11): polilínea completa en el sentido de
//! recorrido, con los tramos de acceso parciales, y lista ordenada de tramos con su
//! sentido.

mod common;

use alerta_core::units::polyline_length_cm;
use alerta_core::{
    ActiveRestrictions, Algorithm, Coord, Direction, Graph, Route, SnapIndex, TraversedSegment,
    route_nodes, route_snapped,
};
use common::{Net, coord, grid};

fn shift(p: Coord, dlat: i32, dlon: i32) -> Coord {
    Coord::new(p.lat_e7 + dlat, p.lon_e7 + dlon)
}

fn lerp(a: Coord, b: Coord, f: f64) -> Coord {
    let at = |x: i32, y: i32| x + (f64::from(y - x) * f).round() as i32;
    Coord::new(at(a.lat_e7, b.lat_e7), at(a.lon_e7, b.lon_e7))
}

fn mid(a: Coord, b: Coord) -> Coord {
    lerp(a, b, 0.5)
}

// Vértices intermedios en zigzag del tramo 7 (1 → 2) y del tramo 8 (3 → 2).
fn v1() -> Coord {
    shift(coord(0, 1), 2_000, 0)
}
fn v2() -> Coord {
    shift(coord(0, 2), -2_000, 0)
}
fn v3() -> Coord {
    shift(coord(0, 3), 2_000, 0)
}
fn w1() -> Coord {
    shift(coord(1, 4), 0, 2_000)
}

/// 1 —(7: v1, v2, v3)— 2 —(8, definido 3 → 2: w1)— 3, ambos de doble sentido.
fn zigzag() -> Graph {
    Net::new()
        .node(1, 0, 0)
        .node(2, 0, 4)
        .node(3, 2, 4)
        .seg_via(7, 1, 2, Direction::Both, 30, &[v1(), v2(), v3()])
        .seg_via(8, 3, 2, Direction::Both, 30, &[w1()])
        .build()
}

fn idx(g: &Graph, osm: i64) -> u32 {
    g.node_index(osm).unwrap()
}

fn t(segment_id: i64, from_osm: i64, to_osm: i64) -> TraversedSegment {
    TraversedSegment {
        segment_id,
        from_osm,
        to_osm,
    }
}

/// Invariantes de toda geometría: sin vértices consecutivos repetidos, pasa por los
/// nodos en orden y su longitud cuadra con la reportada.
fn assert_geometry(g: &Graph, r: &Route) {
    assert!(!r.geometry.is_empty());
    assert!(
        r.geometry.windows(2).all(|w| w[0] != w[1]),
        "vértices repetidos: {:?}",
        r.geometry
    );
    let mut rest = r.geometry.iter();
    for n in &r.nodes {
        let c = g.node_coord(*n);
        assert!(rest.any(|p| *p == c), "falta el nodo {n} en orden");
    }
    let measured = u64::from(polyline_length_cm(&r.geometry).unwrap());
    assert!(
        measured.abs_diff(r.length_cm) <= 5,
        "geometría {measured} cm vs reportado {} cm",
        r.length_cm
    );
}

fn route_points(g: &Graph, from: Coord, to: Coord) -> (Route, Coord, Coord) {
    let index = SnapIndex::new(g);
    let so = index.snap(g, from, 3_000).unwrap();
    let sd = index.snap(g, to, 3_000).unwrap();
    let none = ActiveRestrictions::none();
    let d = route_snapped(g, &so, &sd, &none, Algorithm::Dijkstra).unwrap();
    let a = route_snapped(g, &so, &sd, &none, Algorithm::AStar).unwrap();
    assert_eq!(d.geometry, a.geometry);
    assert_eq!(d.geometry.first(), Some(&so.snapped));
    assert_eq!(d.geometry.last(), Some(&sd.snapped));
    assert_geometry(g, &d);
    (d, so.snapped, sd.snapped)
}

#[test]
fn node_route_follows_travel_direction_and_reverses_backwards_segments() {
    let g = zigzag();
    let none = ActiveRestrictions::none();
    let fwd = route_nodes(&g, idx(&g, 1), idx(&g, 3), &none, Algorithm::Dijkstra).unwrap();
    assert_eq!(
        fwd.geometry,
        [
            coord(0, 0),
            v1(),
            v2(),
            v3(),
            coord(0, 4),
            w1(),
            coord(2, 4)
        ]
    );
    assert_eq!(fwd.traversed_segments(&g), [t(7, 1, 2), t(8, 2, 3)]);
    assert_geometry(&g, &fwd);

    let back = route_nodes(&g, idx(&g, 3), idx(&g, 1), &none, Algorithm::AStar).unwrap();
    assert_eq!(
        back.geometry,
        [
            coord(2, 4),
            w1(),
            coord(0, 4),
            v3(),
            v2(),
            v1(),
            coord(0, 0)
        ]
    );
    assert_eq!(back.traversed_segments(&g), [t(8, 3, 2), t(7, 2, 1)]);
    assert_geometry(&g, &back);
}

#[test]
fn same_node_route_is_a_single_point() {
    let g = zigzag();
    let none = ActiveRestrictions::none();
    let r = route_nodes(&g, idx(&g, 2), idx(&g, 2), &none, Algorithm::Dijkstra).unwrap();
    assert_eq!(r.geometry, [coord(0, 4)]);
    assert!(r.traversed_segments(&g).is_empty());
}

#[test]
fn access_legs_are_cut_at_the_snapped_points() {
    let g = zigzag();
    // Origen sobre la pieza v1–v2 del tramo 7; destino sobre la pieza w1–3 del tramo 8.
    let o = shift(mid(v1(), v2()), 0, 300);
    let d = shift(mid(w1(), coord(2, 4)), 0, 300);
    let (r, so, sd) = route_points(&g, o, d);
    assert_eq!(r.geometry, [so, v2(), v3(), coord(0, 4), w1(), sd]);
    assert_eq!(r.traversed_segments(&g), [t(7, 1, 2), t(8, 2, 3)]);
    assert!(r.edges.is_empty() && r.nodes.len() == 1);

    // Al revés: los dos tramos de acceso van contra la geometría de su arista
    // representante y salen invertidos.
    let (r, sd2, so2) = route_points(&g, d, o);
    assert_eq!((sd2, so2), (sd, so));
    assert_eq!(r.geometry, [sd, w1(), coord(0, 4), v3(), v2(), so]);
    assert_eq!(r.traversed_segments(&g), [t(8, 3, 2), t(7, 2, 1)]);
}

#[test]
fn access_legs_include_full_edges_in_between() {
    let g = grid(3, 3);
    // Origen a mitad de (0,0)–(0,1); destino a mitad de (2,1)–(2,2).
    let o = shift(mid(coord(0, 0), coord(0, 1)), 500, 0);
    let d = shift(mid(coord(2, 1), coord(2, 2)), -500, 0);
    let (r, so, sd) = route_points(&g, o, d);
    assert!(!r.edges.is_empty());
    let mut expected = vec![so];
    expected.extend(r.nodes.iter().map(|n| g.node_coord(*n)));
    expected.push(sd);
    assert_eq!(r.geometry, expected);
    let traversed = r.traversed_segments(&g);
    assert_eq!(
        traversed.iter().map(|s| s.segment_id).collect::<Vec<_>>(),
        r.segment_ids(&g)
    );
    // Cada tramo empieza donde terminó el anterior.
    for w in traversed.windows(2) {
        assert_eq!(w[0].to_osm, w[1].from_osm);
    }
}

#[test]
fn same_edge_shortcut_keeps_only_the_vertices_in_between() {
    let g = zigzag();
    let a = shift(mid(coord(0, 0), v1()), 0, 300); // pieza 0 del tramo 7
    let b = shift(mid(v2(), v3()), 0, -300); // pieza 2 del tramo 7
    let (r, sa, sb) = route_points(&g, a, b);
    assert!(r.nodes.is_empty() && r.end.is_none());
    assert_eq!(r.geometry, [sa, v1(), v2(), sb]);
    assert_eq!(r.traversed_segments(&g), [t(7, 1, 2)]);

    let (r, sb2, sa2) = route_points(&g, b, a);
    assert_eq!((sa2, sb2), (sa, sb));
    assert!(r.nodes.is_empty() && r.end.is_none());
    assert_eq!(r.geometry, [sb, v2(), v1(), sa]);
    assert_eq!(r.traversed_segments(&g), [t(7, 2, 1)]);

    // Dos puntos sobre la misma pieza: solo los dos puntos ajustados.
    let c = shift(lerp(v1(), v2(), 0.25), 0, -300);
    let d = shift(lerp(v1(), v2(), 0.75), 0, 300);
    let (r, sc, sd) = route_points(&g, c, d);
    assert_eq!(r.geometry, [sc, sd]);
}

#[test]
fn snapping_on_a_vertex_or_node_does_not_duplicate_it() {
    let g = zigzag();
    // Origen exactamente sobre el vértice v2; destino exactamente sobre el nodo 2.
    let (r, so, sd) = route_points(&g, v2(), coord(0, 4));
    assert_eq!(so, v2());
    assert_eq!(sd, coord(0, 4));
    assert_eq!(r.geometry, [v2(), v3(), coord(0, 4)]);

    // Desde el nodo 2 hacia un punto del tramo 8: el acceso inicial mide 0.
    let d = shift(mid(w1(), coord(2, 4)), 0, 300);
    let (r, s2, sd) = route_points(&g, coord(0, 4), d);
    assert_eq!(s2, coord(0, 4));
    assert_eq!(r.geometry, [coord(0, 4), w1(), sd]);
}
