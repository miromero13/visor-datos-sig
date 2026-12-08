//! Benchmarks de `alerta-core` sobre una grilla sintética de 300 × 300 nodos
//! (90 000 nodos, ~358 800 aristas dirigidas), del orden de la red de Santa Cruz.
//! Solo datos sintéticos; la meta de tiempo se fija con la primera medición (E4.2).

#[path = "../tests/common/mod.rs"]
mod common;

use std::hint::black_box;

use alerta_core::access::NodeCells;
use alerta_core::{
    ACCESS_H3_RESOLUTION, AccessOrigin, ActiveRestrictions, Algorithm, Graph, Restriction,
    RestrictionKind, SnapIndex, multi_source_costs, route_nodes, route_snapped,
};
use criterion::{Criterion, criterion_group, criterion_main};

const SIDE: i32 = 300;

fn restrictions(g: &Graph) -> ActiveRestrictions {
    // 200 bloqueos y 200 penalizaciones repartidos de forma fija.
    let segs = i64::from(g.edge_count() / 2);
    let list: Vec<Restriction> = (0..400)
        .map(|i| Restriction {
            segment_id: 1 + (i * 7_919) % segs,
            kind: if i % 2 == 0 {
                RestrictionKind::Bloqueo
            } else {
                RestrictionKind::Penalizacion {
                    factor_permille: 3_000,
                }
            },
            desde: 0,
            hasta: 100,
        })
        .collect();
    ActiveRestrictions::new(g, &list, 50).unwrap()
}

fn benches(c: &mut Criterion) {
    let g = common::grid(SIDE, SIDE);
    let bytes = g.to_bytes();
    let n = g.node_count();
    let none = ActiveRestrictions::none();
    let restr = restrictions(&g);
    let (from, to) = (0, n - 1);
    let mid = n / 2 + SIDE as u32 / 2;

    let mut grp = c.benchmark_group("grilla_300x300");
    grp.sample_size(20);
    grp.bench_function("leer_archivo", |b| {
        b.iter(|| Graph::from_bytes(black_box(&bytes)).unwrap())
    });
    grp.bench_function("dijkstra_esquina_a_esquina", |b| {
        b.iter(|| {
            route_nodes(
                &g,
                black_box(from),
                black_box(to),
                &none,
                Algorithm::Dijkstra,
            )
            .unwrap()
        })
    });
    grp.bench_function("astar_esquina_a_esquina", |b| {
        b.iter(|| route_nodes(&g, black_box(from), black_box(to), &none, Algorithm::AStar).unwrap())
    });
    grp.bench_function("astar_centro_a_esquina_con_400_restricciones", |b| {
        b.iter(|| route_nodes(&g, black_box(mid), black_box(to), &restr, Algorithm::AStar).unwrap())
    });
    grp.bench_function("resolver_400_restricciones", |b| {
        b.iter(|| restrictions(black_box(&g)))
    });
    grp.bench_function("indice_de_ajuste", |b| {
        b.iter(|| SnapIndex::new(black_box(&g)))
    });
    let idx = SnapIndex::new(&g);
    let p = alerta_core::Coord::new(
        common::coord(150, 150).lat_e7 - 1_234,
        common::coord(150, 150).lon_e7 + 4_321,
    );
    grp.bench_function("ajuste_de_un_punto", |b| {
        b.iter(|| idx.snap(&g, black_box(p), 5_000).unwrap())
    });
    let so = idx.snap(&g, p, 5_000).unwrap();
    let sd = idx.snap(&g, common::coord(299, 1), 5_000).unwrap();
    grp.bench_function("astar_entre_puntos_con_restricciones", |b| {
        b.iter(|| {
            route_snapped(&g, black_box(&so), black_box(&sd), &restr, Algorithm::AStar).unwrap()
        })
    });
    let origins: Vec<AccessOrigin> = (0..20u32)
        .map(|i| AccessOrigin::Node((i * 4_513) % n))
        .collect();
    let cells = NodeCells::new(&g, ACCESS_H3_RESOLUTION);
    grp.bench_function("accesibilidad_20_origenes_h3", |b| {
        b.iter(|| {
            let costs = multi_source_costs(&g, black_box(&origins), &restr).unwrap();
            cells.aggregate(&costs)
        })
    });
    grp.bench_function("celdas_h3_por_nodo", |b| {
        b.iter(|| NodeCells::new(black_box(&g), ACCESS_H3_RESOLUTION))
    });
    grp.finish();
}

criterion_group!(routing, benches);
criterion_main!(routing);
