//! Grafos sintéticos para pruebas y benchmarks (solo datos de prueba, nunca producción).
#![allow(dead_code)]

use alerta_core::units::{polyline_length_cm, travel_time_ms};
use alerta_core::{Coord, Direction, Graph, GraphBuilder, GraphMeta};

/// Coordenada de una grilla sintética de ~110 m de paso cerca de Santa Cruz.
pub fn coord(row: i32, col: i32) -> Coord {
    Coord::new(-177_800_000 - row * 10_000, -631_800_000 + col * 10_000)
}

/// Metadatos fijos para que los archivos generados sean reproducibles.
pub fn meta() -> GraphMeta {
    GraphMeta {
        osm_snapshot_unix: 1_765_152_000,
        source_sha256: [0xAB; 32],
        engine_version: "test".into(),
    }
}

/// Constructor con nodos sobre la grilla y tramos medidos a una velocidad dada.
pub struct Net {
    pub b: GraphBuilder,
    coords: Vec<(i64, Coord)>,
}

impl Default for Net {
    fn default() -> Self {
        Self::new()
    }
}

impl Net {
    pub fn new() -> Self {
        Self {
            b: GraphBuilder::new(meta()),
            coords: Vec::new(),
        }
    }

    pub fn node(&mut self, id: i64, row: i32, col: i32) -> &mut Self {
        let c = coord(row, col);
        self.b.add_node(id, c);
        self.coords.push((id, c));
        self
    }

    fn at(&self, id: i64) -> Coord {
        self.coords
            .iter()
            .find(|(i, _)| *i == id)
            .map(|(_, c)| *c)
            .expect("nodo")
    }

    /// Tramo recto (o por `via`) a `speed_kmh`; longitud y costo según el contrato.
    pub fn seg_via(
        &mut self,
        id: i64,
        from: i64,
        to: i64,
        dir: Direction,
        speed_kmh: u32,
        via: &[Coord],
    ) -> &mut Self {
        let mut pts = vec![self.at(from)];
        pts.extend_from_slice(via);
        pts.push(self.at(to));
        let len = polyline_length_cm(&pts).unwrap();
        let cost = travel_time_ms(len, speed_kmh).unwrap();
        self.b.add_segment(id, from, to, dir, cost, len, via);
        self
    }

    pub fn seg(&mut self, id: i64, from: i64, to: i64, dir: Direction) -> &mut Self {
        self.seg_via(id, from, to, dir, 30, &[])
    }

    pub fn build(&self) -> Graph {
        self.b.build().unwrap()
    }
}

/// Grilla de `rows × cols` nodos con calles de doble sentido a 30 km/h.
/// Nodo (r, c) = ID `r * cols + c + 1`; tramos horizontales y luego verticales.
pub fn grid(rows: i32, cols: i32) -> Graph {
    let mut b = GraphBuilder::new(meta());
    let id = |r: i32, c: i32| i64::from(r * cols + c + 1);
    for r in 0..rows {
        for c in 0..cols {
            b.add_node(id(r, c), coord(r, c));
        }
    }
    let mut seg = 1i64;
    let mut add = |b: &mut GraphBuilder, a: (i32, i32), z: (i32, i32)| {
        let len = polyline_length_cm(&[coord(a.0, a.1), coord(z.0, z.1)]).unwrap();
        let cost = travel_time_ms(len, 30).unwrap();
        b.add_segment(
            seg,
            id(a.0, a.1),
            id(z.0, z.1),
            Direction::Both,
            cost,
            len,
            &[],
        );
        seg += 1;
    };
    for r in 0..rows {
        for c in 0..cols - 1 {
            add(&mut b, (r, c), (r, c + 1));
        }
    }
    for r in 0..rows - 1 {
        for c in 0..cols {
            add(&mut b, (r, c), (r + 1, c));
        }
    }
    b.build().unwrap()
}
