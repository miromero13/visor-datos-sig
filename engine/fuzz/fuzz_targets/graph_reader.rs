//! Fuzzing del lector del archivo de grafo (PT-60).
//!
//! Propiedades: el lector nunca entra en pánico; si acepta los bytes, volver a
//! escribir el grafo da exactamente los mismos bytes, y el grafo se puede usar
//! (ruta, ajuste y accesibilidad) sin pánico.
#![no_main]

use alerta_core::{
    AccessOrigin, ActiveRestrictions, Algorithm, Coord, Graph, SnapIndex, multi_source_costs,
    route_nodes,
};
use libfuzzer_sys::fuzz_target;

fuzz_target!(|data: &[u8]| {
    let Ok(graph) = Graph::from_bytes(data) else {
        return;
    };
    assert_eq!(graph.to_bytes(), data, "la escritura no reproduce los bytes leídos");
    let none = ActiveRestrictions::none();
    let n = graph.node_count();
    if n > 0 {
        for alg in [Algorithm::Dijkstra, Algorithm::AStar] {
            let _ = route_nodes(&graph, 0, n - 1, &none, alg);
        }
        let _ = multi_source_costs(&graph, &[AccessOrigin::Node(0)], &none);
    }
    let index = SnapIndex::new(&graph);
    let probe = graph.node_count().checked_sub(1).map_or(Coord::new(0, 0), |i| graph.node_coord(i));
    let _ = index.snap(&graph, probe, u32::MAX);
});
