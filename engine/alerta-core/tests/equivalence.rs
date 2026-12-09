//! Casos compartidos de equivalencia (V38) en `engine/fixtures/equivalence/`.
//!
//! - `generated_fixtures_match_committed`: regenera los archivos y exige que sean
//!   idénticos byte a byte a los versionados. Para actualizarlos a propósito:
//!   `ALERTA_UPDATE_FIXTURES=1 cargo test -p alerta-core --test equivalence`.
//! - `committed_fixtures_replay`: lee los archivos versionados como lo hará cada
//!   enlace (.NET, WASM, Android) y comprueba cada resultado esperado.

mod common;

use std::path::PathBuf;

use alerta_core::stats::dbscan;
use alerta_core::{
    ACCESS_H3_RESOLUTION, AccessOrigin, ActiveRestrictions, Algorithm, Coord, Direction, Graph,
    Restriction, RestrictionKind, Route, RouteError, SnapError, SnapIndex, accessibility_by_cell,
    route_nodes, route_snapped,
};
use common::{Net, coord, grid};
use serde_json::{Value, json};

fn dir() -> PathBuf {
    PathBuf::from(env!("CARGO_MANIFEST_DIR")).join("../fixtures/equivalence")
}

fn c(v: Coord) -> Value {
    json!({ "lat_e7": v.lat_e7, "lon_e7": v.lon_e7 })
}

fn parse_coord(v: &Value) -> Coord {
    Coord::new(
        v["lat_e7"].as_i64().unwrap() as i32,
        v["lon_e7"].as_i64().unwrap() as i32,
    )
}

fn block(segment_id: i64, desde: i64, hasta: i64) -> Value {
    json!({ "segment_id": segment_id, "kind": "Bloqueo", "desde": desde, "hasta": hasta })
}

fn penalty(segment_id: i64, factor: u32, desde: i64, hasta: i64) -> Value {
    json!({ "segment_id": segment_id, "kind": "Penalizacion", "factor_permille": factor, "desde": desde, "hasta": hasta })
}

fn parse_restrictions(v: &Value) -> Vec<Restriction> {
    v.as_array()
        .map(|a| {
            a.iter()
                .map(|r| Restriction {
                    segment_id: r["segment_id"].as_i64().unwrap(),
                    kind: match r["kind"].as_str().unwrap() {
                        "Bloqueo" => RestrictionKind::Bloqueo,
                        "Penalizacion" => RestrictionKind::Penalizacion {
                            factor_permille: r["factor_permille"].as_u64().unwrap() as u32,
                        },
                        k => panic!("tipo desconocido {k}"),
                    },
                    desde: r["desde"].as_i64().unwrap(),
                    hasta: r["hasta"].as_i64().unwrap(),
                })
                .collect()
        })
        .unwrap_or_default()
}

fn algorithm(q: &Value) -> Algorithm {
    match q["algorithm"].as_str().unwrap() {
        "dijkstra" => Algorithm::Dijkstra,
        "astar" => Algorithm::AStar,
        a => panic!("algoritmo desconocido {a}"),
    }
}

fn leg(l: Option<alerta_core::AccessLeg>) -> Value {
    l.map_or(
        Value::Null,
        |l| json!({ "segment_id": l.segment_id, "length_cm": l.length_cm, "cost_ms": l.cost_ms }),
    )
}

fn route_value(g: &Graph, r: Result<Route, RouteError>) -> Value {
    match r {
        Ok(r) => json!({
            "status": "ok",
            "nodes_osm": r.node_osm_ids(g),
            "segments": r.segment_ids(g),
            "start": leg(r.start),
            "end": leg(r.end),
            "cost_ms": r.cost_ms,
            "length_cm": r.length_cm,
            "geometry": r.geometry.iter().map(|p| c(*p)).collect::<Vec<_>>(),
            "traversed": r.traversed_segments(g).iter().map(|s| json!({
                "segment_id": s.segment_id, "from_osm": s.from_osm, "to_osm": s.to_osm,
            })).collect::<Vec<_>>(),
        }),
        Err(RouteError::SinRuta) => json!({ "status": "SinRuta" }),
        Err(e) => panic!("{e}"),
    }
}

fn snap_value(g: &Graph, r: Result<alerta_core::Snap, SnapError>) -> Value {
    match r {
        Ok(s) => json!({
            "status": "ok",
            "segment_id": s.segment_id,
            "edge_from_osm": g.node_osm_id(g.edge_source(s.edge)),
            "edge_to_osm": g.node_osm_id(g.edge_target(s.edge)),
            "offset_cm": s.offset_cm,
            "distance_cm": s.distance_cm,
            "snapped": c(s.snapped),
        }),
        Err(SnapError::FueraDeRed { nearest_cm }) => {
            json!({ "status": "FueraDeRed", "nearest_cm": nearest_cm })
        }
        Err(e) => panic!("{e}"),
    }
}

/// Ejecuta una consulta y devuelve su resultado en el formato de `expected`.
fn run(g: &Graph, q: &Value) -> Value {
    let t = q["t"].as_i64().unwrap_or(0);
    let rs = parse_restrictions(&q["restrictions"]);
    let r = ActiveRestrictions::new(g, &rs, t).unwrap();
    let idx = SnapIndex::new(g);
    match q["kind"].as_str().unwrap() {
        "route_nodes" => {
            let from = g.node_index(q["from_osm"].as_i64().unwrap()).unwrap();
            let to = g.node_index(q["to_osm"].as_i64().unwrap()).unwrap();
            route_value(g, route_nodes(g, from, to, &r, algorithm(q)))
        }
        "route_points" => {
            let max = q["max_snap_cm"].as_u64().unwrap() as u32;
            let off = |status: &str, e: SnapError| match e {
                SnapError::FueraDeRed { nearest_cm } => {
                    json!({ "status": status, "nearest_cm": nearest_cm })
                }
                e => panic!("{e}"),
            };
            let so = match idx.snap(g, parse_coord(&q["from"]), max) {
                Ok(s) => s,
                Err(e) => return off("OrigenFueraDeRed", e),
            };
            let sd = match idx.snap(g, parse_coord(&q["to"]), max) {
                Ok(s) => s,
                Err(e) => return off("DestinoFueraDeRed", e),
            };
            route_value(g, route_snapped(g, &so, &sd, &r, algorithm(q)))
        }
        "snap" => snap_value(
            g,
            idx.snap(
                g,
                parse_coord(&q["point"]),
                q["max_distance_cm"].as_u64().unwrap() as u32,
            ),
        ),
        "accessibility" => {
            assert_eq!(q["resolution"].as_u64(), Some(9));
            let mut origins: Vec<AccessOrigin> = q["origins_osm"]
                .as_array()
                .unwrap()
                .iter()
                .map(|o| AccessOrigin::Node(g.node_index(o.as_i64().unwrap()).unwrap()))
                .collect();
            let max = q["max_snap_cm"].as_u64().unwrap_or(0) as u32;
            for p in q["origin_points"].as_array().into_iter().flatten() {
                origins.push(AccessOrigin::Snapped(
                    idx.snap(g, parse_coord(p), max).unwrap(),
                ));
            }
            let cells = accessibility_by_cell(g, &origins, &r, ACCESS_H3_RESOLUTION).unwrap();
            Value::Array(
                cells
                    .iter()
                    .map(|x| json!({ "cell": format!("{:x}", x.cell), "min_cost_ms": x.min_cost_ms }))
                    .collect(),
            )
        }
        "dbscan" => {
            let pts: Vec<Coord> = q["points"]
                .as_array()
                .unwrap()
                .iter()
                .map(parse_coord)
                .collect();
            let labels = dbscan(
                &pts,
                q["eps_m"].as_f64().unwrap(),
                q["min_points"].as_u64().unwrap() as usize,
            )
            .unwrap();
            json!(labels)
        }
        k => panic!("consulta desconocida {k}"),
    }
}

fn route_q(id: &str, alg: &str, from: i64, to: i64, t: i64, restrictions: Vec<Value>) -> Value {
    json!({ "id": id, "kind": "route_nodes", "algorithm": alg, "from_osm": from, "to_osm": to, "t": t, "restrictions": restrictions })
}

fn offset(p: Coord, dlat: i32, dlon: i32) -> Coord {
    Coord::new(p.lat_e7 + dlat, p.lon_e7 + dlon)
}

/// (nombre, grafo, consultas sin `expected`).
fn cases() -> Vec<(&'static str, Graph, Vec<Value>)> {
    let mut out = Vec::new();

    // Cruce, puente sin nodo compartido y sentido único.
    let topo = Net::new()
        .node(1, 1, 0)
        .node(2, 1, 1)
        .node(3, 1, 2)
        .node(4, 0, 1)
        .node(5, 2, 1)
        .node(10, 4, 0)
        .node(11, 4, 2)
        .node(12, 3, 1)
        .node(13, 5, 1)
        .node(30, 6, 0)
        .node(31, 6, 1)
        .seg(1, 1, 2, Direction::Both)
        .seg(2, 2, 3, Direction::Both)
        .seg(3, 4, 2, Direction::Both)
        .seg(4, 2, 5, Direction::Both)
        .seg(20, 10, 11, Direction::Both)
        .seg(21, 12, 13, Direction::Both)
        .seg(40, 30, 31, Direction::Forward)
        .build();
    let mut q = Vec::new();
    for alg in ["dijkstra", "astar"] {
        q.push(route_q(&format!("cruce-{alg}"), alg, 1, 5, 0, vec![]));
        q.push(route_q(&format!("puente-{alg}"), alg, 10, 12, 0, vec![]));
        q.push(route_q(
            &format!("sentido-ok-{alg}"),
            alg,
            30,
            31,
            0,
            vec![],
        ));
        q.push(route_q(
            &format!("sentido-contramano-{alg}"),
            alg,
            31,
            30,
            0,
            vec![],
        ));
    }
    q.push(json!({ "id": "snap-cruce", "kind": "snap", "point": c(offset(coord(1, 1), 300, 2_000)), "max_distance_cm": 2_000 }));
    q.push(json!({ "id": "snap-fuera", "kind": "snap", "point": c(offset(coord(1, 1), 0, 45_000)), "max_distance_cm": 2_000 }));
    out.push(("topologia", topo, q));

    // Dos caminos: bloqueo vigente, vencido, futuro; penalizaciones; SinRuta.
    let two = Net::new()
        .node(50, 0, 0)
        .node(51, 0, 2)
        .node(52, 1, 1)
        .seg(60, 50, 51, Direction::Both)
        .seg(61, 50, 52, Direction::Both)
        .seg(62, 52, 51, Direction::Both)
        .build();
    let mut q = Vec::new();
    for alg in ["dijkstra", "astar"] {
        q.push(route_q(&format!("libre-{alg}"), alg, 50, 51, 1_500, vec![]));
        q.push(route_q(
            &format!("bloqueo-vigente-{alg}"),
            alg,
            50,
            51,
            1_000,
            vec![block(60, 1_000, 2_000)],
        ));
        q.push(route_q(
            &format!("bloqueo-vencido-{alg}"),
            alg,
            50,
            51,
            2_000,
            vec![block(60, 1_000, 2_000)],
        ));
        q.push(route_q(
            &format!("bloqueo-futuro-{alg}"),
            alg,
            50,
            51,
            999,
            vec![block(60, 1_000, 2_000)],
        ));
        q.push(route_q(
            &format!("penalizacion-leve-{alg}"),
            alg,
            50,
            51,
            1_500,
            vec![penalty(60, 1_200, 1_000, 2_000)],
        ));
        q.push(route_q(
            &format!("penalizacion-fuerte-{alg}"),
            alg,
            50,
            51,
            1_500,
            vec![penalty(60, 3_000, 1_000, 2_000)],
        ));
        q.push(route_q(
            &format!("penalizacion-total-{alg}"),
            alg,
            50,
            51,
            1_500,
            vec![
                penalty(60, 1_000_000, 0, 9_999),
                penalty(61, 1_000_000, 0, 9_999),
                penalty(62, 1_000_000, 0, 9_999),
            ],
        ));
        q.push(route_q(
            &format!("sin-ruta-{alg}"),
            alg,
            50,
            51,
            1_500,
            vec![block(60, 1_000, 2_000), block(62, 1_000, 2_000)],
        ));
    }
    out.push(("dos_caminos", two, q));

    // Grilla 6×6: rutas entre puntos, ajuste y accesibilidad H3.
    let g = grid(6, 6);
    let a = offset(coord(0, 0), -200, 4_000);
    let b = offset(coord(5, 4), 300, 6_000);
    let same1 = offset(coord(3, 2), 150, 2_000);
    let same2 = offset(coord(3, 2), 150, 8_000);
    let mut q = Vec::new();
    for alg in ["dijkstra", "astar"] {
        q.push(json!({ "id": format!("puntos-libre-{alg}"), "kind": "route_points", "algorithm": alg, "from": c(a), "to": c(b), "max_snap_cm": 5_000, "t": 0, "restrictions": [] }));
        q.push(json!({ "id": format!("puntos-bloqueo-{alg}"), "kind": "route_points", "algorithm": alg, "from": c(a), "to": c(b), "max_snap_cm": 5_000, "t": 5,
            "restrictions": [block(2, 0, 10), block(32, 0, 10), penalty(8, 5_000, 0, 10)] }));
        q.push(json!({ "id": format!("puntos-mismo-tramo-{alg}"), "kind": "route_points", "algorithm": alg, "from": c(same1), "to": c(same2), "max_snap_cm": 5_000, "t": 0, "restrictions": [] }));
        q.push(json!({ "id": format!("puntos-mismo-tramo-reves-{alg}"), "kind": "route_points", "algorithm": alg, "from": c(same2), "to": c(same1), "max_snap_cm": 5_000, "t": 0, "restrictions": [] }));
        q.push(route_q(&format!("esquinas-{alg}"), alg, 1, 36, 0, vec![]));
    }
    // Sobre un vértice y un nodo de la grilla (sin vértices repetidos), y fuera de la red.
    let far = Coord::new(-170_000_000, -630_000_000);
    q.push(json!({ "id": "puntos-sobre-nodos", "kind": "route_points", "algorithm": "dijkstra", "from": c(coord(1, 1)), "to": c(coord(3, 4)), "max_snap_cm": 5_000, "t": 0, "restrictions": [] }));
    q.push(json!({ "id": "puntos-origen-fuera", "kind": "route_points", "algorithm": "dijkstra", "from": c(far), "to": c(b), "max_snap_cm": 5_000, "t": 0, "restrictions": [] }));
    q.push(json!({ "id": "puntos-destino-fuera", "kind": "route_points", "algorithm": "astar", "from": c(a), "to": c(far), "max_snap_cm": 5_000, "t": 0, "restrictions": [] }));
    q.push(json!({ "id": "snap-grilla", "kind": "snap", "point": c(a), "max_distance_cm": 5_000 }));
    q.push(json!({ "id": "accesibilidad-base", "kind": "accessibility", "resolution": 9, "origins_osm": [1, 36], "t": 0, "restrictions": [] }));
    q.push(json!({ "id": "accesibilidad-actual", "kind": "accessibility", "resolution": 9, "origins_osm": [1], "origin_points": [c(b)], "max_snap_cm": 5_000, "t": 5,
        "restrictions": [block(1, 0, 10), block(31, 0, 10), penalty(40, 4_000, 0, 10)] }));
    // Escenario simulado de la Mesa (V40): solo servicios como puntos, ajuste de 250 m
    // (`Ruteo__MaxAjusteMetros`) y tramos manuales siempre vigentes (desde 0 hasta
    // `Number.MAX_SAFE_INTEGER`, como `motorEscenarios.ts`). La API lo reproduce en
    // `backend/VisorDatosSig.Api.Tests/AccesibilidadEquivalenciaTests.cs`.
    let siempre = 9_007_199_254_740_991_i64;
    q.push(json!({ "id": "accesibilidad-simulado", "kind": "accessibility", "resolution": 9, "origins_osm": [], "origin_points": [c(a), c(b)], "max_snap_cm": 25_000, "t": 1_796_678_495_i64,
        "restrictions": [block(2, 0, siempre), block(32, 0, siempre), penalty(8, 5_000, 0, siempre)] }));
    let base = coord(2, 2);
    let pts: Vec<Value> = [
        (0, 0),
        (0, 800),
        (700, 0),
        (30_000, 30_000),
        (30_000, 30_800),
        (30_600, 30_400),
        (-40_000, 0),
    ]
    .iter()
    .map(|(dl, dn)| c(offset(base, *dl, *dn)))
    .collect();
    q.push(
        json!({ "id": "dbscan", "kind": "dbscan", "points": pts, "eps_m": 15.0, "min_points": 3 }),
    );
    out.push(("grilla", g, q));

    // Geometría de la ruta (L11): tramos con vértices intermedios en zigzag, recorridos
    // a favor y en contra, tramos de acceso cortados y atajo por el mismo tramo.
    let v1 = offset(coord(0, 1), 2_000, 0);
    let v2 = offset(coord(0, 2), -2_000, 0);
    let v3 = offset(coord(0, 3), 2_000, 0);
    let w1 = offset(coord(1, 4), 0, 2_000);
    let mid = |a: Coord, b: Coord| Coord::new((a.lat_e7 + b.lat_e7) / 2, (a.lon_e7 + b.lon_e7) / 2);
    let zig = Net::new()
        .node(1, 0, 0)
        .node(2, 0, 4)
        .node(3, 2, 4)
        .node(4, 2, 0)
        .seg_via(7, 1, 2, Direction::Both, 30, &[v1, v2, v3])
        .seg_via(8, 3, 2, Direction::Both, 30, &[w1])
        .seg_via(
            9,
            4,
            1,
            Direction::Forward,
            30,
            &[offset(coord(1, 0), 0, -3_000)],
        )
        .build();
    let o = offset(mid(v1, v2), 0, 300);
    let d = offset(mid(w1, coord(2, 4)), 0, 300);
    let sa = offset(mid(coord(0, 0), v1), 0, 300);
    let sb = offset(mid(v2, v3), 0, -300);
    let mut q = Vec::new();
    for alg in ["dijkstra", "astar"] {
        q.push(route_q(
            &format!("nodos-a-favor-{alg}"),
            alg,
            1,
            3,
            0,
            vec![],
        ));
        q.push(route_q(
            &format!("nodos-en-contra-{alg}"),
            alg,
            3,
            1,
            0,
            vec![],
        ));
        q.push(route_q(
            &format!("nodos-sentido-unico-{alg}"),
            alg,
            4,
            3,
            0,
            vec![],
        ));
        q.push(json!({ "id": format!("acceso-cortado-{alg}"), "kind": "route_points", "algorithm": alg, "from": c(o), "to": c(d), "max_snap_cm": 3_000, "t": 0, "restrictions": [] }));
        q.push(json!({ "id": format!("acceso-cortado-reves-{alg}"), "kind": "route_points", "algorithm": alg, "from": c(d), "to": c(o), "max_snap_cm": 3_000, "t": 0, "restrictions": [] }));
        q.push(json!({ "id": format!("atajo-mismo-tramo-{alg}"), "kind": "route_points", "algorithm": alg, "from": c(sa), "to": c(sb), "max_snap_cm": 3_000, "t": 0, "restrictions": [] }));
        q.push(json!({ "id": format!("atajo-mismo-tramo-reves-{alg}"), "kind": "route_points", "algorithm": alg, "from": c(sb), "to": c(sa), "max_snap_cm": 3_000, "t": 0, "restrictions": [] }));
    }
    q.push(json!({ "id": "sobre-vertice-y-nodo", "kind": "route_points", "algorithm": "dijkstra", "from": c(v2), "to": c(coord(0, 4)), "max_snap_cm": 3_000, "t": 0, "restrictions": [] }));
    q.push(json!({ "id": "penalizado-por-geometria", "kind": "route_points", "algorithm": "astar", "from": c(offset(coord(1, 0), 0, -2_500)), "to": c(d), "max_snap_cm": 3_000, "t": 5,
        "restrictions": [penalty(7, 2_000, 0, 10)] }));
    q.push(json!({ "id": "acceso-bloqueado", "kind": "route_points", "algorithm": "dijkstra", "from": c(o), "to": c(d), "max_snap_cm": 3_000, "t": 5,
        "restrictions": [block(8, 0, 10)] }));
    q.push(json!({ "id": "geometria-fuera", "kind": "route_points", "algorithm": "dijkstra", "from": c(o), "to": c(offset(d, 0, 50_000)), "max_snap_cm": 3_000, "t": 0, "restrictions": [] }));
    out.push(("geometria", zig, q));
    out
}

fn render(name: &str, g: &Graph, queries: Vec<Value>) -> (Vec<u8>, Vec<u8>) {
    let bytes = g.to_bytes();
    let queries: Vec<Value> = queries
        .into_iter()
        .map(|mut q| {
            let expected = run(g, &q);
            q["expected"] = expected;
            q
        })
        .collect();
    let doc = json!({
        "schema": 1,
        "format_version": alerta_core::FORMAT_VERSION,
        "graph": format!("{name}.graph"),
        "graph_bytes": bytes.len(),
        "queries": queries,
    });
    let mut text = serde_json::to_vec_pretty(&doc).unwrap();
    text.push(b'\n');
    (bytes, text)
}

#[test]
fn generated_fixtures_match_committed() {
    let update = std::env::var_os("ALERTA_UPDATE_FIXTURES").is_some();
    if update {
        std::fs::create_dir_all(dir()).unwrap();
    }
    for (name, g, q) in cases() {
        let (bytes, text) = render(name, &g, q);
        for (file, content) in [
            (format!("{name}.graph"), bytes),
            (format!("{name}.json"), text),
        ] {
            let path = dir().join(&file);
            if update {
                std::fs::write(&path, &content).unwrap();
            } else {
                let committed = std::fs::read(&path).unwrap_or_else(|_| {
                    panic!("falta {file}; generá con ALERTA_UPDATE_FIXTURES=1")
                });
                assert!(
                    committed == content,
                    "{file} difiere de lo generado; revisá el cambio y regenerá"
                );
            }
        }
    }
}

#[test]
fn committed_fixtures_replay() {
    let mut seen = 0;
    let mut entries: Vec<_> = std::fs::read_dir(dir())
        .unwrap()
        .map(|e| e.unwrap().path())
        .collect();
    entries.sort();
    for path in entries
        .iter()
        .filter(|p| p.extension().is_some_and(|e| e == "json"))
    {
        let doc: Value = serde_json::from_slice(&std::fs::read(path).unwrap()).unwrap();
        let bytes = std::fs::read(dir().join(doc["graph"].as_str().unwrap())).unwrap();
        assert_eq!(doc["graph_bytes"].as_u64(), Some(bytes.len() as u64));
        let g = Graph::from_bytes(&bytes).unwrap();
        for q in doc["queries"].as_array().unwrap() {
            assert_eq!(
                run(&g, q),
                q["expected"],
                "{} / {}",
                path.display(),
                q["id"]
            );
            seen += 1;
        }
    }
    assert!(seen >= 40, "solo {seen} consultas");
}
