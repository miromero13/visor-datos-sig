//! Escritor mínimo de `.osm.pbf` para armar casos sintéticos en las pruebas.
//!
//! Codifica a mano los mensajes protobuf de `fileformat.proto` y `osmformat.proto`
//! (sin compresión, `Blob.raw`): un `OSMHeader` y un `OSMData` con `DenseNodes`,
//! `Node`, `Way` y `Relation`, en el orden de Geofabrik (nodos, vías, relaciones).
#![allow(dead_code)]

use std::collections::HashMap;
use std::path::{Path, PathBuf};

/// Coordenada de prueba en grados × 10⁷ alrededor de Santa Cruz.
pub fn deg(lat: f64, lon: f64) -> (i32, i32) {
    ((lat * 1e7).round() as i32, (lon * 1e7).round() as i32)
}

type TagList = Vec<(String, String)>;
/// (id, latitud, longitud, etiquetas)
type Node = (i64, i32, i32, TagList);
/// (id, nodos, etiquetas)
type Way = (i64, Vec<i64>, TagList);
/// (id, miembros (tipo 0 nodo / 1 vía, id, rol), etiquetas)
type Rel = (i64, Vec<(u8, i64, String)>, TagList);

#[derive(Default, Clone)]
pub struct Osm {
    pub timestamp: Option<i64>,
    pub nodes: Vec<Node>,
    pub ways: Vec<Way>,
    pub relations: Vec<Rel>,
    /// Si es `true`, escribe `Node` en lugar de `DenseNodes`.
    pub plain_nodes: bool,
    /// Si es `true`, escribe las vías antes que los nodos (archivo desordenado).
    pub ways_first: bool,
}

pub fn tags(pairs: &[(&str, &str)]) -> Vec<(String, String)> {
    pairs
        .iter()
        .map(|(k, v)| ((*k).to_owned(), (*v).to_owned()))
        .collect()
}

impl Osm {
    pub fn new(timestamp: i64) -> Self {
        Self {
            timestamp: Some(timestamp),
            ..Self::default()
        }
    }

    pub fn node(&mut self, id: i64, (lat, lon): (i32, i32), t: &[(&str, &str)]) -> &mut Self {
        self.nodes.push((id, lat, lon, tags(t)));
        self
    }

    pub fn way(&mut self, id: i64, refs: &[i64], t: &[(&str, &str)]) -> &mut Self {
        self.ways.push((id, refs.to_vec(), tags(t)));
        self
    }

    pub fn relation(
        &mut self,
        id: i64,
        members: &[(u8, i64, &str)],
        t: &[(&str, &str)],
    ) -> &mut Self {
        self.relations.push((
            id,
            members
                .iter()
                .map(|(ty, id, role)| (*ty, *id, (*role).to_owned()))
                .collect(),
            tags(t),
        ));
        self
    }

    pub fn to_bytes(&self) -> Vec<u8> {
        let mut out = Vec::new();
        write_blob(&mut out, "OSMHeader", &self.header());
        let mut nodes = self.nodes.clone();
        nodes.sort_by_key(|n| n.0);
        let mut ways = self.ways.clone();
        ways.sort_by_key(|w| w.0);
        let mut rels = self.relations.clone();
        rels.sort_by_key(|r| r.0);
        let node_block = primitive_block(&nodes, &[], &[], self.plain_nodes);
        let way_block = primitive_block(&[], &ways, &rels, false);
        if self.ways_first {
            write_blob(&mut out, "OSMData", &way_block);
            write_blob(&mut out, "OSMData", &node_block);
        } else {
            write_blob(&mut out, "OSMData", &node_block);
            write_blob(&mut out, "OSMData", &way_block);
        }
        out
    }

    /// Escribe el archivo en `dir/name` y devuelve la ruta.
    pub fn write(&self, dir: &Path, name: &str) -> PathBuf {
        let p = dir.join(name);
        std::fs::write(&p, self.to_bytes()).expect("escribir pbf");
        p
    }

    fn header(&self) -> Vec<u8> {
        let mut h = Vec::new();
        bytes_field(&mut h, 4, b"OsmSchema-V0.6");
        if !self.plain_nodes {
            bytes_field(&mut h, 4, b"DenseNodes");
        }
        bytes_field(&mut h, 5, b"Sort.Type_then_ID");
        bytes_field(&mut h, 16, b"alerta-build-tests");
        if let Some(ts) = self.timestamp {
            key(&mut h, 32, 0);
            varint(&mut h, ts as u64);
        }
        h
    }
}

/// Directorio temporal propio de cada prueba, borrado al soltarse.
pub struct TempDir(pub PathBuf);

impl TempDir {
    pub fn new(tag: &str) -> Self {
        use std::sync::atomic::{AtomicU32, Ordering};
        static N: AtomicU32 = AtomicU32::new(0);
        let p = std::env::temp_dir().join(format!(
            "alerta-build-{tag}-{}-{}",
            std::process::id(),
            N.fetch_add(1, Ordering::Relaxed)
        ));
        let _ = std::fs::remove_dir_all(&p);
        std::fs::create_dir_all(&p).expect("crear temporal");
        Self(p)
    }

    pub fn path(&self) -> &Path {
        &self.0
    }
}

impl Drop for TempDir {
    fn drop(&mut self) {
        let _ = std::fs::remove_dir_all(&self.0);
    }
}

// --- codificación protobuf -------------------------------------------------

fn varint(out: &mut Vec<u8>, mut v: u64) {
    loop {
        let b = (v & 0x7f) as u8;
        v >>= 7;
        if v == 0 {
            out.push(b);
            return;
        }
        out.push(b | 0x80);
    }
}

fn zigzag(v: i64) -> u64 {
    ((v << 1) ^ (v >> 63)) as u64
}

fn key(out: &mut Vec<u8>, field: u32, wire: u8) {
    varint(out, (u64::from(field) << 3) | u64::from(wire));
}

fn bytes_field(out: &mut Vec<u8>, field: u32, data: &[u8]) {
    key(out, field, 2);
    varint(out, data.len() as u64);
    out.extend_from_slice(data);
}

fn packed_sint(out: &mut Vec<u8>, field: u32, values: &[i64]) {
    let mut buf = Vec::new();
    for v in values {
        varint(&mut buf, zigzag(*v));
    }
    bytes_field(out, field, &buf);
}

fn packed_uint(out: &mut Vec<u8>, field: u32, values: &[u64]) {
    let mut buf = Vec::new();
    for v in values {
        varint(&mut buf, *v);
    }
    bytes_field(out, field, &buf);
}

fn deltas(values: &[i64]) -> Vec<i64> {
    let mut prev = 0;
    values
        .iter()
        .map(|v| {
            let d = v - prev;
            prev = *v;
            d
        })
        .collect()
}

#[derive(Default)]
struct Strings {
    table: Vec<String>,
    index: HashMap<String, u64>,
}

impl Strings {
    fn new() -> Self {
        let mut s = Self::default();
        s.table.push(String::new());
        s
    }

    fn id(&mut self, s: &str) -> u64 {
        if let Some(i) = self.index.get(s) {
            return *i;
        }
        let i = self.table.len() as u64;
        self.table.push(s.to_owned());
        self.index.insert(s.to_owned(), i);
        i
    }
}

fn primitive_block(nodes: &[Node], ways: &[Way], rels: &[Rel], plain_nodes: bool) -> Vec<u8> {
    let mut st = Strings::new();
    let mut group = Vec::new();
    if plain_nodes {
        for (id, lat, lon, tags) in nodes {
            let mut node = Vec::new();
            for (field, value) in [(1, *id), (8, i64::from(*lat)), (9, i64::from(*lon))] {
                key(&mut node, field, 0);
                varint(&mut node, zigzag(value));
            }
            let keys: Vec<_> = tags.iter().map(|(k, _)| st.id(k)).collect();
            let vals: Vec<_> = tags.iter().map(|(_, v)| st.id(v)).collect();
            packed_uint(&mut node, 2, &keys);
            packed_uint(&mut node, 3, &vals);
            bytes_field(&mut group, 1, &node);
        }
    } else if !nodes.is_empty() {
        let mut dense = Vec::new();
        let ids: Vec<i64> = nodes.iter().map(|n| n.0).collect();
        let lats: Vec<i64> = nodes.iter().map(|n| i64::from(n.1)).collect();
        let lons: Vec<i64> = nodes.iter().map(|n| i64::from(n.2)).collect();
        packed_sint(&mut dense, 1, &deltas(&ids));
        packed_sint(&mut dense, 8, &deltas(&lats));
        packed_sint(&mut dense, 9, &deltas(&lons));
        let mut kv = Vec::new();
        for n in nodes {
            for (k, v) in &n.3 {
                kv.push(st.id(k));
                kv.push(st.id(v));
            }
            kv.push(0);
        }
        packed_uint(&mut dense, 10, &kv);
        bytes_field(&mut group, 2, &dense);
    }
    for (id, refs, t) in ways {
        let mut w = Vec::new();
        key(&mut w, 1, 0);
        varint(&mut w, *id as u64);
        let keys: Vec<u64> = t.iter().map(|(k, _)| st.id(k)).collect();
        let vals: Vec<u64> = t.iter().map(|(_, v)| st.id(v)).collect();
        packed_uint(&mut w, 2, &keys);
        packed_uint(&mut w, 3, &vals);
        packed_sint(&mut w, 8, &deltas(refs));
        bytes_field(&mut group, 3, &w);
    }
    for (id, members, t) in rels {
        let mut r = Vec::new();
        key(&mut r, 1, 0);
        varint(&mut r, *id as u64);
        let keys: Vec<u64> = t.iter().map(|(k, _)| st.id(k)).collect();
        let vals: Vec<u64> = t.iter().map(|(_, v)| st.id(v)).collect();
        packed_uint(&mut r, 2, &keys);
        packed_uint(&mut r, 3, &vals);
        let roles: Vec<u64> = members.iter().map(|m| st.id(&m.2)).collect();
        packed_uint(&mut r, 8, &roles);
        let ids: Vec<i64> = members.iter().map(|m| m.1).collect();
        packed_sint(&mut r, 9, &deltas(&ids));
        let types: Vec<u64> = members.iter().map(|m| u64::from(m.0)).collect();
        packed_uint(&mut r, 10, &types);
        bytes_field(&mut group, 4, &r);
    }
    let mut table = Vec::new();
    for s in &st.table {
        bytes_field(&mut table, 1, s.as_bytes());
    }
    let mut block = Vec::new();
    bytes_field(&mut block, 1, &table);
    bytes_field(&mut block, 2, &group);
    block
}

fn write_blob(out: &mut Vec<u8>, kind: &str, data: &[u8]) {
    let mut blob = Vec::new();
    bytes_field(&mut blob, 1, data);
    key(&mut blob, 2, 0);
    varint(&mut blob, data.len() as u64);
    let mut header = Vec::new();
    bytes_field(&mut header, 1, kind.as_bytes());
    key(&mut header, 3, 0);
    varint(&mut header, blob.len() as u64);
    out.extend_from_slice(&(header.len() as u32).to_be_bytes());
    out.extend_from_slice(&header);
    out.extend_from_slice(&blob);
}
