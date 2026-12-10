//! Reglas del contrato de la red vial (`docs/fair/etapa-0/contrato-red-vial.md`,
//! secciones 2 a 4) sobre `.osm.pbf` sintéticos.

mod common;

use alerta_build::{BBox, Config, DrainKind, Import, OsmType, ServiceKind, import};
use alerta_core::units::{polyline_length_cm, travel_time_ms};
use alerta_core::{
    ActiveRestrictions, Algorithm, Coord, Graph, GraphMeta, RouteError, route_nodes,
};
use common::{Osm, TempDir, deg};

const TS: i64 = 1_765_152_000; // 2025-12-08T00:00:00Z

/// Punto en una grilla fina dentro del área por defecto (cerca de la Plaza).
fn p(i: i32, j: i32) -> (i32, i32) {
    deg(-17.79 + f64::from(i) * 0.001, -63.18 + f64::from(j) * 0.001)
}

fn run(osm: &Osm) -> Import {
    run_with(osm, &Config::default())
}

fn run_with(osm: &Osm, config: &Config) -> Import {
    let dir = TempDir::new("rules");
    let path = osm.write(dir.path(), "in.osm.pbf");
    import(&path, config).expect("importación")
}

fn graph(imp: &Import) -> Graph {
    imp.network.to_graph(GraphMeta::default()).expect("grafo")
}

fn reachable(g: &Graph, from: i64, to: i64) -> bool {
    let (Some(a), Some(b)) = (g.node_index(from), g.node_index(to)) else {
        return false;
    };
    match route_nodes(g, a, b, &ActiveRestrictions::none(), Algorithm::Dijkstra) {
        Ok(_) => true,
        Err(RouteError::SinRuta) => false,
        Err(e) => panic!("{e}"),
    }
}

fn segment_ids(imp: &Import) -> Vec<i64> {
    imp.network.segments.iter().map(|s| s.id).collect()
}

/// Cruz: la vía 100 va de 1 a 3 pasando por 2; la vía 200 va de 4 a 5 pasando por 2.
fn cross() -> Osm {
    let mut o = Osm::new(TS);
    o.node(1, p(0, 0), &[])
        .node(2, p(0, 1), &[])
        .node(3, p(0, 2), &[])
        .node(4, p(-1, 1), &[])
        .node(5, p(1, 1), &[])
        .node(6, p(1, 2), &[]);
    o.way(100, &[1, 2, 3], &[("highway", "residential")]).way(
        200,
        &[4, 2, 5, 6],
        &[("highway", "primary"), ("name", "Av. Prueba")],
    );
    o
}

#[test]
fn intersection_splits_ways_at_shared_node() {
    let imp = run(&cross());
    let n = &imp.network;
    // Nodos: extremos (1, 3, 4, 6) y el compartido (2); el 5 es intermedio.
    assert_eq!(
        n.nodes.iter().map(|x| x.id).collect::<Vec<_>>(),
        [1, 2, 3, 4, 6]
    );
    // IdTramo = OsmWayId × 10 000 + índice de la parte dentro de la vía.
    assert_eq!(
        segment_ids(&imp),
        [1_000_000, 1_000_001, 2_000_000, 2_000_001]
    );
    let s = &n.segments[3];
    assert_eq!((s.way_id, s.from, s.to), (200, 2, 6));
    assert_eq!(s.geometry.len(), 3, "conserva el nodo intermedio 5");
    assert_eq!(s.name.as_deref(), Some("Av. Prueba"));
    assert_eq!(s.class, "primary");
    assert!(!s.oneway);
    let g = graph(&imp);
    assert_eq!(g.node_count(), 5);
    assert_eq!(g.edge_count(), 8);
    assert!(reachable(&g, 1, 6));
    assert!(reachable(&g, 6, 1));
    // La ruta 1 → 6 pasa por el cruce 2.
    let r = route_nodes(
        &g,
        g.node_index(1).unwrap(),
        g.node_index(6).unwrap(),
        &ActiveRestrictions::none(),
        Algorithm::Dijkstra,
    )
    .unwrap();
    assert_eq!(r.node_osm_ids(&g), [1, 2, 6]);
    assert_eq!(imp.network.drivable_ways, 2);
}

#[test]
fn bridge_without_shared_node_is_not_connected() {
    let mut o = Osm::new(TS);
    o.node(1, p(0, 0), &[])
        .node(2, p(0, 2), &[])
        .node(3, p(-1, 1), &[])
        .node(4, p(1, 1), &[]);
    o.way(10, &[1, 2], &[("highway", "secondary")]).way(
        20,
        &[3, 4],
        &[("highway", "primary"), ("bridge", "yes"), ("layer", "1")],
    );
    let imp = run(&o);
    let bridge = imp
        .network
        .segments
        .iter()
        .find(|s| s.way_id == 20)
        .unwrap();
    assert!(bridge.bridge && !bridge.tunnel);
    assert_eq!(bridge.layer, 1);
    let street = imp
        .network
        .segments
        .iter()
        .find(|s| s.way_id == 10)
        .unwrap();
    assert!(!street.bridge);
    assert_eq!(street.layer, 0);
    let g = graph(&imp);
    assert!(!reachable(&g, 1, 3));
    assert!(!reachable(&g, 3, 2));
    assert!(reachable(&g, 3, 4));
}

#[test]
fn tunnel_and_invalid_layer() {
    let mut o = Osm::new(TS);
    o.node(1, p(0, 0), &[]).node(2, p(0, 1), &[]);
    o.way(
        10,
        &[1, 2],
        &[("highway", "trunk"), ("tunnel", "yes"), ("layer", "uno")],
    );
    let imp = run(&o);
    let s = &imp.network.segments[0];
    assert!(s.tunnel && !s.bridge);
    assert_eq!(s.layer, 0);
}

#[test]
fn oneway_variants() {
    let mut o = Osm::new(TS);
    // Cuatro vías paralelas independientes.
    for (k, v) in ["yes", "true", "1", "-1", "no"].iter().enumerate() {
        let k = k as i64;
        let i = k as i32 * 2;
        o.node(10 * k + 1, p(i, 0), &[])
            .node(10 * k + 2, p(i, 1), &[]);
        o.way(
            100 + k,
            &[10 * k + 1, 10 * k + 2],
            &[("highway", "tertiary"), ("oneway", v)],
        );
    }
    let imp = run(&o);
    let g = graph(&imp);
    for k in 0..3 {
        assert!(reachable(&g, 10 * k + 1, 10 * k + 2), "k={k}");
        assert!(!reachable(&g, 10 * k + 2, 10 * k + 1), "k={k}");
    }
    // oneway=-1: solo destino → origen.
    assert!(reachable(&g, 32, 31));
    assert!(!reachable(&g, 31, 32));
    // Se normaliza: el tramo guardado va en su único sentido (32 → 31).
    let back = imp
        .network
        .segments
        .iter()
        .find(|s| s.way_id == 103)
        .unwrap();
    assert!(back.oneway);
    assert_eq!((back.from, back.to), (32, 31));
    assert_eq!(back.geometry.first(), Some(&coord(p(6, 1))));
    // oneway=no: doble sentido.
    assert!(reachable(&g, 41, 42) && reachable(&g, 42, 41));
    assert!(
        !imp.network
            .segments
            .iter()
            .find(|s| s.way_id == 104)
            .unwrap()
            .oneway
    );
}

fn coord((lat, lon): (i32, i32)) -> Coord {
    Coord::new(lat, lon)
}

#[test]
fn roundabout_is_one_way_in_drawing_order() {
    let mut o = Osm::new(TS);
    // Anillo 1 → 2 → 3 → 4 → 1 con dos accesos de doble sentido en 1 y 3.
    o.node(1, p(0, 0), &[])
        .node(2, p(1, 1), &[])
        .node(3, p(0, 2), &[])
        .node(4, p(-1, 1), &[])
        .node(5, p(0, -2), &[])
        .node(6, p(0, 4), &[]);
    o.way(
        10,
        &[1, 2, 3, 4, 1],
        &[("highway", "primary"), ("junction", "roundabout")],
    )
    .way(20, &[5, 1], &[("highway", "residential")])
    .way(30, &[3, 6], &[("highway", "residential")]);
    let imp = run(&o);
    let ring: Vec<_> = imp
        .network
        .segments
        .iter()
        .filter(|s| s.way_id == 10)
        .map(|s| (s.from, s.to, s.oneway))
        .collect();
    // Partido en 1 y 3 (compartidos); 2 y 4 quedan como geometría intermedia.
    assert_eq!(ring, [(1, 3, true), (3, 1, true)]);
    let g = graph(&imp);
    // 5 → 6 entra por 1 y sale por 3 recorriendo 1 → 2 → 3.
    let r = route_nodes(
        &g,
        g.node_index(5).unwrap(),
        g.node_index(6).unwrap(),
        &ActiveRestrictions::none(),
        Algorithm::Dijkstra,
    )
    .unwrap();
    assert_eq!(r.node_osm_ids(&g), [5, 1, 3, 6]);
    let e13 = r.edges[1];
    assert_eq!(g.edge_intermediate_points(e13), [coord(p(1, 1))]);
    // Sin arista 3 → 1 por el camino corto (2): solo existe 3 → 4 → 1.
    let back = route_nodes(
        &g,
        g.node_index(6).unwrap(),
        g.node_index(5).unwrap(),
        &ActiveRestrictions::none(),
        Algorithm::Dijkstra,
    )
    .unwrap();
    assert_eq!(g.edge_intermediate_points(back.edges[1]), [coord(p(-1, 1))]);
}

#[test]
fn excluded_highway_types_and_tags() {
    let mut o = Osm::new(TS);
    let excluded: &[&[(&str, &str)]] = &[
        &[("highway", "footway")],
        &[("highway", "path")],
        &[("highway", "cycleway")],
        &[("highway", "steps")],
        &[("highway", "pedestrian")],
        &[("highway", "track")],
        &[("highway", "construction")],
        &[("highway", "proposed")],
        &[("highway", "bus_guideway")],
        &[("highway", "residential"), ("access", "private")],
        &[("highway", "residential"), ("access", "no")],
        &[("highway", "service"), ("area", "yes")],
        &[("waterway", "canal")],
        &[("building", "yes")],
    ];
    let kept: &[&[(&str, &str)]] = &[
        &[("highway", "motorway")],
        &[("highway", "trunk_link")],
        &[("highway", "unclassified")],
        &[("highway", "living_street")],
        &[("highway", "service"), ("access", "destination")],
        &[("highway", "residential"), ("area", "no")],
    ];
    for (id, (k, t)) in (1000..).zip(excluded.iter().chain(kept).enumerate()) {
        let i = k as i32;
        o.node(2 * id, p(i, 0), &[]).node(2 * id + 1, p(i, 1), &[]);
        o.way(id, &[2 * id, 2 * id + 1], t);
    }
    let imp = run(&o);
    let ways: Vec<i64> = imp.network.segments.iter().map(|s| s.way_id).collect();
    let first_kept = 1000 + excluded.len() as i64;
    assert_eq!(
        ways,
        (first_kept..first_kept + kept.len() as i64).collect::<Vec<_>>()
    );
    assert_eq!(imp.network.drivable_ways, kept.len());
    let classes: Vec<&str> = imp
        .network
        .segments
        .iter()
        .map(|s| s.class.as_str())
        .collect();
    assert_eq!(
        classes,
        [
            "motorway",
            "trunk_link",
            "unclassified",
            "living_street",
            "service",
            "residential"
        ]
    );
}

#[test]
fn speeds_lengths_and_costs_follow_contract_units() {
    let mut o = Osm::new(TS);
    let cases: &[(&str, Option<&str>, u32)] = &[
        ("residential", Some("60"), 60),
        ("residential", Some("45 km/h"), 45),
        ("residential", Some("45km/h"), 45),
        ("residential", Some("30 mph"), 25),
        ("residential", Some("walk"), 25),
        ("residential", Some("50;60"), 25),
        ("residential", Some("0"), 25),
        ("residential", None, 25),
        ("motorway", None, 80),
        ("trunk", None, 70),
        ("primary", None, 50),
        ("secondary", None, 40),
        ("tertiary", None, 35),
        ("unclassified", None, 30),
        ("living_street", None, 10),
        ("service", None, 15),
        ("primary_link", None, 50),
        ("motorway_link", None, 80),
    ];
    for (k, (class, maxspeed, _)) in cases.iter().enumerate() {
        let k = k as i64;
        let i = k as i32;
        o.node(10 * k + 1, p(i, 0), &[])
            .node(10 * k + 2, p(i, 1), &[])
            .node(10 * k + 3, p(i + 1, 3), &[]);
        let mut t = vec![("highway", *class)];
        if let Some(m) = maxspeed {
            t.push(("maxspeed", m));
        }
        o.way(100 + k, &[10 * k + 1, 10 * k + 2, 10 * k + 3], &t);
    }
    let imp = run(&o);
    for (k, (_, _, speed)) in cases.iter().enumerate() {
        let s = &imp.network.segments[k];
        let k = k as i32;
        let pts = [coord(p(k, 0)), coord(p(k, 1)), coord(p(k + 1, 3))];
        let len = polyline_length_cm(&pts).unwrap();
        assert_eq!(s.speed_kmh, *speed, "caso {k}");
        assert_eq!(s.length_cm, len, "caso {k}");
        assert_eq!(s.cost_ms, travel_time_ms(len, *speed).unwrap(), "caso {k}");
        assert_eq!(s.geometry, pts);
    }
    let g = graph(&imp);
    let e = g.out_edges(g.node_index(1).unwrap()).start;
    assert_eq!(g.edge_cost_ms(e), imp.network.segments[0].cost_ms);
    assert_eq!(g.edge_length_cm(e), imp.network.segments[0].length_cm);
}

#[test]
fn speed_table_is_configurable() {
    let mut o = Osm::new(TS);
    o.node(1, p(0, 0), &[])
        .node(2, p(0, 1), &[])
        .node(3, p(1, 0), &[])
        .node(4, p(1, 1), &[]);
    o.way(10, &[1, 2], &[("highway", "residential")]).way(
        20,
        &[3, 4],
        &[("highway", "primary_link")],
    );
    let mut config = Config::default();
    config.speeds.set("residential", 30).unwrap();
    config.speeds.set("primary_link", 20).unwrap();
    assert!(config.speeds.set("residential", 0).is_err());
    let imp = run_with(&o, &config);
    assert_eq!(imp.network.segments[0].speed_kmh, 30);
    assert_eq!(imp.network.segments[1].speed_kmh, 20);
}

#[test]
fn clip_keeps_only_runs_inside_the_area() {
    let bbox = BBox::from_degrees(-17.80, -63.19, -17.78, -63.17).unwrap();
    let mut o = Osm::new(TS);
    let inside = |j: i32| deg(-17.79, -63.185 + f64::from(j) * 0.005);
    let outside = deg(-17.79, -63.20);
    // Vía 10: fuera → dentro → dentro → fuera → dentro.
    o.node(1, outside, &[])
        .node(2, inside(0), &[])
        .node(3, inside(1), &[])
        .node(4, deg(-17.70, -63.18), &[])
        .node(5, inside(2), &[])
        .node(6, inside(3), &[]);
    o.node(7, deg(-17.75, -63.18), &[])
        .node(8, deg(-17.76, -63.18), &[]);
    // Esquina exacta del rectángulo: el borde cuenta como dentro.
    o.node(9, deg(-17.80, -63.19), &[]);
    o.way(10, &[1, 2, 3, 4, 5, 6], &[("highway", "residential")])
        .way(20, &[7, 8], &[("highway", "residential")])
        .way(30, &[9, 2], &[("highway", "service")]);
    // Servicio fuera del área.
    o.node(50, deg(-17.75, -63.15), &[("amenity", "hospital")]);
    let config = Config {
        bbox,
        ..Config::default()
    };
    let imp = run_with(&o, &config);
    let segs: Vec<_> = imp
        .network
        .segments
        .iter()
        .map(|s| (s.id, s.from, s.to))
        .collect();
    assert_eq!(
        segs,
        [(100_000, 2, 3), (100_001, 5, 6), (300_000, 9, 2)],
        "la vía 20 queda fuera; la 10 se corta en dos partes"
    );
    assert!(imp.network.services.is_empty());
    let g = graph(&imp);
    assert!(!reachable(&g, 3, 5));
    assert!(reachable(&g, 9, 3));
    assert_eq!(imp.network.drivable_ways, 2);
}

#[test]
fn services_from_nodes_ways_and_multipolygons() {
    let mut o = Osm::new(TS);
    o.node(
        1,
        p(0, 0),
        &[("amenity", "hospital"), ("name", "Hospital Prueba")],
    )
    .node(2, p(0, 5), &[("amenity", "fire_station")])
    .node(3, p(0, 9), &[("amenity", "school")]);
    // Polígono cerrado de una clínica: cuadrado de 2 × 2 milésimas.
    o.node(11, p(2, 0), &[])
        .node(12, p(2, 2), &[])
        .node(13, p(4, 2), &[])
        .node(14, p(4, 0), &[]);
    o.way(
        40,
        &[11, 12, 13, 14, 11],
        &[("amenity", "clinic"), ("name", "Clínica")],
    );
    // Multipolígono de policía con el anillo exterior partido en dos vías.
    o.node(21, p(6, 0), &[])
        .node(22, p(6, 4), &[])
        .node(23, p(8, 4), &[])
        .node(24, p(8, 0), &[]);
    o.way(41, &[21, 22, 23], &[]).way(42, &[23, 24, 21], &[]);
    o.relation(
        90,
        &[(1, 41, "outer"), (1, 42, "outer")],
        &[("type", "multipolygon"), ("amenity", "police")],
    );
    let imp = run(&o);
    let s: Vec<_> = imp
        .network
        .services
        .iter()
        .map(|s| (s.osm_type, s.osm_id, s.kind, s.name.clone(), s.coord))
        .collect();
    assert_eq!(
        s,
        [
            (
                OsmType::Node,
                1,
                ServiceKind::Hospital,
                Some("Hospital Prueba".to_owned()),
                coord(p(0, 0))
            ),
            (
                OsmType::Node,
                2,
                ServiceKind::Bomberos,
                None,
                coord(p(0, 5))
            ),
            (
                OsmType::Way,
                40,
                ServiceKind::Clinica,
                Some("Clínica".to_owned()),
                coord(p(3, 1))
            ),
            (
                OsmType::Relation,
                90,
                ServiceKind::Policia,
                None,
                coord(p(7, 2))
            ),
        ]
    );
    assert_eq!(ServiceKind::Hospital.as_str(), "Hospital");
    assert_eq!(ServiceKind::Clinica.as_str(), "Clinica");
    assert_eq!(ServiceKind::Bomberos.as_str(), "Bomberos");
    assert_eq!(ServiceKind::Policia.as_str(), "Policia");
}

#[test]
fn drainage_network() {
    let mut o = Osm::new(TS);
    o.node(1, p(0, 0), &[])
        .node(2, p(0, 1), &[])
        .node(3, p(0, 2), &[]);
    o.way(
        10,
        &[1, 2, 3],
        &[("waterway", "canal"), ("name", "Canal Isuto")],
    )
    .way(11, &[1, 2], &[("waterway", "drain")])
    .way(12, &[2, 3], &[("waterway", "ditch")])
    .way(13, &[1, 3], &[("waterway", "river")]);
    let imp = run(&o);
    let d: Vec<_> = imp
        .network
        .drains
        .iter()
        .map(|d| (d.id, d.way_id, d.kind, d.name.clone(), d.geometry.len()))
        .collect();
    assert_eq!(
        d,
        [
            (
                100_000,
                10,
                DrainKind::Canal,
                Some("Canal Isuto".to_owned()),
                3
            ),
            (110_000, 11, DrainKind::Drenaje, None, 2),
            (120_000, 12, DrainKind::Zanja, None, 2),
        ]
    );
    assert_eq!(
        [DrainKind::Canal, DrainKind::Drenaje, DrainKind::Zanja].map(|k| k.as_str()),
        ["Canal", "Drenaje", "Zanja"]
    );
    // El drenaje no aporta tramos viales.
    assert!(imp.network.segments.is_empty());
}

#[test]
fn source_metadata_and_graph_file_roundtrip() {
    let o = cross();
    let dir = TempDir::new("meta");
    let path = o.write(dir.path(), "in.osm.pbf");
    let imp = import(&path, &Config::default()).unwrap();
    let bytes = std::fs::read(&path).unwrap();
    assert_eq!(imp.source.size_bytes, bytes.len() as u64);
    assert_eq!(imp.source.snapshot_unix, Some(TS));
    assert_eq!(
        alerta_build::hex(&imp.source.sha256),
        alerta_build::hex(&alerta_build::sha256_file(&path).unwrap())
    );
    assert_eq!(alerta_build::read_snapshot(&path).unwrap(), Some(TS));
    let meta = imp.graph_meta(TS);
    assert_eq!(meta.osm_snapshot_unix, TS);
    assert_eq!(meta.source_sha256, imp.source.sha256);
    assert_eq!(meta.engine_version, alerta_core::ENGINE_VERSION);
    let g = imp.network.to_graph(meta).unwrap();
    let back = Graph::from_bytes(&g.to_bytes()).unwrap();
    assert_eq!(back, g);
    // Determinista: dos importaciones del mismo archivo dan los mismos bytes.
    let again = import(&path, &Config::default()).unwrap();
    assert_eq!(
        again
            .network
            .to_graph(again.graph_meta(TS))
            .unwrap()
            .to_bytes(),
        g.to_bytes()
    );
}

#[test]
fn self_intersecting_way_splits_at_repeated_node() {
    let mut o = Osm::new(TS);
    // 1 → 2 → 3 → 4 → 2 → 5: el 2 se repite dentro de la misma vía.
    o.node(1, p(0, 0), &[])
        .node(2, p(0, 1), &[])
        .node(3, p(1, 2), &[])
        .node(4, p(-1, 2), &[])
        .node(5, p(0, 3), &[]);
    o.way(10, &[1, 2, 3, 4, 2, 5], &[("highway", "residential")]);
    let imp = run(&o);
    let segs: Vec<_> = imp
        .network
        .segments
        .iter()
        .map(|s| (s.from, s.to))
        .collect();
    assert_eq!(segs, [(1, 2), (2, 2), (2, 5)]);
}

#[test]
fn unsorted_pbf_is_rejected() {
    let mut o = cross();
    o.ways_first = true;
    let dir = TempDir::new("unsorted");
    let path = o.write(dir.path(), "in.osm.pbf");
    let err = import(&path, &Config::default()).unwrap_err().to_string();
    assert!(err.contains("Sort.Type_then_ID"), "{err}");
}

#[test]
fn missing_snapshot_timestamp_is_reported_as_none() {
    let mut o = cross();
    o.timestamp = None;
    let dir = TempDir::new("nots");
    let path = o.write(dir.path(), "in.osm.pbf");
    assert_eq!(alerta_build::read_snapshot(&path).unwrap(), None);
    assert_eq!(
        import(&path, &Config::default())
            .unwrap()
            .source
            .snapshot_unix,
        None
    );
}

#[test]
fn bbox_parsing_and_default() {
    // S33: por defecto, el área metropolitana.
    assert_eq!(
        BBox::default(),
        BBox::from_degrees(-18.2715, -63.5272, -17.0356, -62.7486).unwrap()
    );
    assert_eq!(BBox::default(), BBox::AREA_METROPOLITANA);
    assert_eq!(
        "-18.2715,-63.5272,-17.0356,-62.7486"
            .parse::<BBox>()
            .unwrap(),
        BBox::default()
    );
    assert_eq!("metropolitana".parse::<BBox>().unwrap(), BBox::default());
    assert_eq!(
        "area-metropolitana".parse::<BBox>().unwrap(),
        BBox::default()
    );
    assert_eq!(
        BBox::default().to_string(),
        "-18.2715,-63.5272,-17.0356,-62.7486"
    );
    // El centro anterior sigue disponible como alias.
    assert_eq!(
        "santa-cruz".parse::<BBox>().unwrap(),
        BBox::from_degrees(-17.86, -63.24, -17.72, -63.10).unwrap()
    );
    assert_eq!(
        "-17.86,-63.24,-17.72,-63.10".parse::<BBox>().unwrap(),
        BBox::SANTA_CRUZ
    );
    assert!(
        "-17.72,-63.24,-17.86,-63.10".parse::<BBox>().is_err(),
        "sur > norte"
    );
    assert!(
        "-17.86,-63.10,-17.72,-63.24".parse::<BBox>().is_err(),
        "oeste > este"
    );
    assert!("-17.86,-63.24,-17.72".parse::<BBox>().is_err());
    assert!("a,b,c,d".parse::<BBox>().is_err());
    assert!(BBox::from_degrees(-95.0, 0.0, 0.0, 1.0).is_none());
}
