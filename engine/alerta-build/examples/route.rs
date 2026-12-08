//! Ruta de prueba sobre un archivo de grafo escrito por `alerta-build`.
//!
//! ```sh
//! cargo run --release -p alerta-build --example route -- santa-cruz.graph \
//!     -17.7834,-63.1821 -17.8320,-63.1260
//! ```
//!
//! Imprime el tiempo de carga, el ajuste de cada punto y el costo/longitud de la ruta
//! con Dijkstra y A* (sin restricciones).

use std::time::Instant;

use alerta_core::{ActiveRestrictions, Algorithm, Coord, Graph, SnapIndex, route_snapped};

fn point(s: &str) -> Coord {
    let (lat, lon) = s.split_once(',').expect("lat,lon");
    Coord::from_degrees(lat.trim().parse().unwrap(), lon.trim().parse().unwrap())
        .expect("coordenada válida")
}

fn main() {
    let args: Vec<String> = std::env::args().collect();
    assert!(args.len() == 4, "uso: route <grafo> <lat,lon> <lat,lon>");
    let t = Instant::now();
    let bytes = std::fs::read(&args[1]).expect("leer grafo");
    let graph = Graph::from_bytes(&bytes).expect("grafo válido");
    let index = SnapIndex::new(&graph);
    println!(
        "grafo: {} nodos, {} aristas, {} bytes; carga + índice {:.0} ms",
        graph.node_count(),
        graph.edge_count(),
        bytes.len(),
        t.elapsed().as_secs_f64() * 1000.0
    );
    let (a, b) = (point(&args[2]), point(&args[3]));
    let sa = index.snap(&graph, a, 50_000).expect("ajuste origen");
    let sb = index.snap(&graph, b, 50_000).expect("ajuste destino");
    println!(
        "origen ajustado a {} m (tramo {}), destino a {} m (tramo {})",
        f64::from(sa.distance_cm) / 100.0,
        sa.segment_id,
        f64::from(sb.distance_cm) / 100.0,
        sb.segment_id
    );
    for alg in [Algorithm::Dijkstra, Algorithm::AStar] {
        let t = Instant::now();
        let r = route_snapped(&graph, &sa, &sb, &ActiveRestrictions::none(), alg);
        let ms = t.elapsed().as_secs_f64() * 1000.0;
        match r {
            Ok(r) => println!(
                "{alg:?}: costo {} ms ({:.1} min), longitud {} cm ({:.3} km), {} aristas; {ms:.1} ms",
                r.cost_ms,
                r.cost_ms as f64 / 60_000.0,
                r.length_cm,
                r.length_cm as f64 / 100_000.0,
                r.edges.len()
            ),
            Err(e) => println!("{alg:?}: {e}; {ms:.1} ms"),
        }
    }
}
