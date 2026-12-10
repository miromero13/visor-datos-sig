//! Lectura del `.osm.pbf`, recorte y topología (contrato, secciones 1 a 3).
//!
//! # Recorte
//!
//! Se guardan solo los nodos dentro del rectángulo (bordes incluidos). Cada vía se
//! reduce a sus **tramos continuos dentro del área**: un nodo fuera del rectángulo
//! corta la vía y no se dibujan segmentos que salgan del área. Los servicios de
//! polígono necesitan todos sus nodos dentro.
//!
//! # Topología
//!
//! Es nodo del grafo todo extremo de una parte continua y todo nodo que aparece dos
//! o más veces en las vías transitables (compartido entre vías o repetido en la
//! misma). Cada parte se corta en esos nodos; los demás quedan como geometría
//! intermedia. Un puente sin nodo compartido no se conecta con la calle de abajo.
//!
//! # Orden
//!
//! El lector exige el orden de Geofabrik (`Sort.Type_then_ID`: nodos, vías,
//! relaciones) para descartar vías fuera del área sin guardar todo el país.

use std::collections::{HashMap, HashSet};
use std::fs::File;
use std::io::{self, BufReader, Read};
use std::path::Path;

use alerta_core::units::{polyline_length_cm, travel_time_ms};
use alerta_core::{Coord, Direction};
use osmpbf::{BlobDecode, BlobReader, Element, RelMemberType};
use sha2::{Digest, Sha256};

use crate::places::Place;
use crate::tags::{self, Tags};
use crate::{
    Config, Drain, DrainKind, Error, Import, Network, Node, OsmType, PART_ID_FACTOR, Segment,
    Service, ServiceKind, SourceInfo,
};

/// Claves que se conservan de una vía transitable.
const WAY_KEYS: [&str; 8] = [
    "highway", "oneway", "junction", "maxspeed", "bridge", "tunnel", "layer", "name",
];

type TagList = Vec<(String, String)>;

struct WayRec {
    id: i64,
    refs: Vec<i64>,
    tags: TagList,
}

struct RelRec {
    id: i64,
    kind: ServiceKind,
    name: Option<String>,
    outer_ways: Vec<i64>,
}

#[derive(Default)]
struct Pass1 {
    snapshot: Option<i64>,
    nodes: HashMap<i64, Coord>,
    services: Vec<Service>,
    places: Option<Vec<Place>>,
    roads: Vec<WayRec>,
    drains: Vec<WayRec>,
    amenity_ways: Vec<WayRec>,
    relations: Vec<RelRec>,
    seen_non_node: bool,
    unsorted: bool,
}

fn collect_tags<'a>(it: impl Iterator<Item = (&'a str, &'a str)>, keep: &[&str]) -> TagList {
    it.filter(|(k, _)| keep.contains(k))
        .map(|(k, v)| (k.to_owned(), v.to_owned()))
        .collect()
}

fn name_of(t: &TagList) -> Option<String> {
    t.tag("name").map(str::to_owned)
}

impl Pass1 {
    fn node<'a>(
        &mut self,
        bbox: &crate::BBox,
        id: i64,
        coord: Coord,
        tags: impl Iterator<Item = (&'a str, &'a str)>,
    ) {
        if self.seen_non_node {
            self.unsorted = true;
        }
        if !bbox.contains(coord) {
            return;
        }
        self.nodes.insert(id, coord);
        let keys: &[_] = if self.places.is_some() {
            &["amenity", "name", "place"]
        } else {
            &["amenity", "name"]
        };
        let t = collect_tags(tags, keys);
        if let Some(places) = &mut self.places
            && let Some(place) = Place::from_node(id, coord, &t)
        {
            places.push(place);
        }
        if let Some(kind) = t.tag("amenity").and_then(ServiceKind::from_amenity) {
            self.services.push(Service {
                osm_type: OsmType::Node,
                osm_id: id,
                kind,
                name: name_of(&t),
                coord,
            });
        }
    }

    fn way<'a>(&mut self, id: i64, refs: Vec<i64>, tags: impl Iterator<Item = (&'a str, &'a str)>) {
        self.seen_non_node = true;
        if !refs.iter().any(|r| self.nodes.contains_key(r)) {
            return;
        }
        let all: TagList = tags.map(|(k, v)| (k.to_owned(), v.to_owned())).collect();
        if tags::drivable_class(&all).is_some() {
            let t = all
                .iter()
                .filter(|(k, _)| WAY_KEYS.contains(&k.as_str()))
                .cloned()
                .collect();
            self.roads.push(WayRec { id, refs, tags: t });
            return;
        }
        if all
            .tag("waterway")
            .and_then(DrainKind::from_waterway)
            .is_some()
        {
            let t = all
                .iter()
                .filter(|(k, _)| k == "waterway" || k == "name")
                .cloned()
                .collect();
            self.drains.push(WayRec { id, refs, tags: t });
            return;
        }
        if all
            .tag("amenity")
            .and_then(ServiceKind::from_amenity)
            .is_some()
        {
            let t = all
                .iter()
                .filter(|(k, _)| k == "amenity" || k == "name")
                .cloned()
                .collect();
            self.amenity_ways.push(WayRec { id, refs, tags: t });
        }
    }

    fn relation(&mut self, id: i64, tags: TagList, members: Vec<(i64, bool)>) {
        self.seen_non_node = true;
        if tags.tag("type") != Some("multipolygon") {
            return;
        }
        let Some(kind) = tags.tag("amenity").and_then(ServiceKind::from_amenity) else {
            return;
        };
        let outer_ways = members
            .into_iter()
            .filter(|(_, outer)| *outer)
            .map(|(id, _)| id)
            .collect();
        self.relations.push(RelRec {
            id,
            kind,
            name: name_of(&tags),
            outer_ways,
        });
    }
}

/// Lee solo el encabezado: `osmosis_replication_timestamp` si existe.
pub fn read_snapshot(path: &Path) -> Result<Option<i64>, Error> {
    for blob in BlobReader::from_path(path)? {
        if let BlobDecode::OsmHeader(h) = blob?.decode()? {
            return Ok(h.osmosis_replication_timestamp());
        }
    }
    Err(Error::Invalid(
        "el .osm.pbf no tiene bloque OSMHeader".to_owned(),
    ))
}

/// Importa el `.osm.pbf` aplicando el contrato de la red vial.
pub fn import(path: &Path, config: &Config) -> Result<Import, Error> {
    let size_bytes = std::fs::metadata(path)?.len();
    let sha256 = crate::sha256_file(path)?;
    let p1 = pass1(BlobReader::from_path(path)?, config, false)?;
    finish_import(path, config, &p1, sha256, size_bytes)
}

/// El grafo y los lugares salen de la misma lectura, que también calcula su hash.
pub(crate) fn import_with_places(
    path: &Path,
    config: &Config,
) -> Result<(Import, Vec<Place>), Error> {
    let mut input = SourceReader {
        reader: BufReader::new(File::open(path)?),
        hash: Sha256::new(),
        size_bytes: 0,
    };
    let mut p1 = pass1(BlobReader::new(&mut input), config, true)?;
    let mut places = p1.places.take().unwrap_or_default();
    places.sort_by_key(|place| place.osm_id);
    if let Some(pair) = places.windows(2).find(|pair| pair[0].osm_id == pair[1].osm_id) {
        return Err(Error::Invalid(format!("nodo OSM repetido: {}", pair[0].osm_id)));
    }
    let imported = finish_import(path, config, &p1, input.hash.finalize().into(), input.size_bytes)?;
    Ok((imported, places))
}

struct SourceReader<R> {
    reader: R,
    hash: Sha256,
    size_bytes: u64,
}

impl<R: Read> Read for SourceReader<R> {
    fn read(&mut self, buf: &mut [u8]) -> io::Result<usize> {
        let n = self.reader.read(buf)?;
        self.hash.update(&buf[..n]);
        self.size_bytes += n as u64;
        Ok(n)
    }
}

fn finish_import(
    path: &Path,
    config: &Config,
    p1: &Pass1,
    sha256: [u8; 32],
    size_bytes: u64,
) -> Result<Import, Error> {
    let member_ways = if p1.relations.is_empty() {
        HashMap::new()
    } else {
        let wanted: HashSet<i64> = p1
            .relations
            .iter()
            .flat_map(|r| r.outer_ways.iter().copied())
            .collect();
        pass2(path, &wanted)?
    };
    let (segments, nodes, drivable_ways) = roads(p1, config)?;
    let services = services(p1, &member_ways);
    let drains = drains(p1)?;
    Ok(Import {
        source: SourceInfo {
            sha256,
            size_bytes,
            snapshot_unix: p1.snapshot,
        },
        network: Network {
            nodes,
            segments,
            services,
            drains,
            drivable_ways,
        },
    })
}

fn pass1(blobs: BlobReader<impl Read + Send>, config: &Config, places: bool) -> Result<Pass1, Error> {
    let bbox = config.bbox;
    let mut st = Pass1 {
        places: places.then(Vec::new),
        ..Pass1::default()
    };
    let mut header_seen = false;
    for blob in blobs {
        match blob?.decode()? {
            BlobDecode::OsmHeader(h) => {
                header_seen = true;
                st.snapshot = h.osmosis_replication_timestamp();
            }
            BlobDecode::OsmData(block) => {
                let mut err = None;
                block.for_each_element(|el| match el {
                    Element::Node(n) => st.node(
                        &bbox,
                        n.id(),
                        Coord::new(n.decimicro_lat(), n.decimicro_lon()),
                        n.tags(),
                    ),
                    Element::DenseNode(n) => st.node(
                        &bbox,
                        n.id(),
                        Coord::new(n.decimicro_lat(), n.decimicro_lon()),
                        n.tags(),
                    ),
                    Element::Way(w) => st.way(w.id(), w.refs().collect(), w.tags()),
                    Element::Relation(r) => {
                        let mut members = Vec::new();
                        for m in r.members() {
                            if m.member_type != RelMemberType::Way {
                                continue;
                            }
                            match m.role() {
                                Ok(role) => {
                                    members.push((m.member_id, matches!(role, "outer" | "")))
                                }
                                Err(e) => err = Some(Error::from(e)),
                            }
                        }
                        let t = r
                            .tags()
                            .map(|(k, v)| (k.to_owned(), v.to_owned()))
                            .collect();
                        st.relation(r.id(), t, members);
                    }
                });
                if let Some(e) = err {
                    return Err(e);
                }
                if st.unsorted {
                    return Err(Error::Invalid(
                        "el .osm.pbf no está ordenado (Sort.Type_then_ID): hay nodos después \
                         de vías o relaciones; ordenarlo con `osmium sort`"
                            .to_owned(),
                    ));
                }
            }
            BlobDecode::Unknown(_) => {}
        }
    }
    if !header_seen {
        return Err(Error::Invalid(
            "el .osm.pbf no tiene bloque OSMHeader".to_owned(),
        ));
    }
    Ok(st)
}

fn pass2(path: &Path, wanted: &HashSet<i64>) -> Result<HashMap<i64, Vec<i64>>, Error> {
    let mut out = HashMap::new();
    for blob in BlobReader::from_path(path)? {
        if let BlobDecode::OsmData(block) = blob?.decode()? {
            block.for_each_element(|el| {
                if let Element::Way(w) = el
                    && wanted.contains(&w.id())
                {
                    out.insert(w.id(), w.refs().collect());
                }
            });
        }
    }
    Ok(out)
}

/// Partes continuas de `refs` dentro del área, sin nodos consecutivos repetidos.
fn runs(refs: &[i64], nodes: &HashMap<i64, Coord>) -> Vec<Vec<i64>> {
    let mut out = Vec::new();
    let mut cur: Vec<i64> = Vec::new();
    for r in refs {
        if nodes.contains_key(r) {
            if cur.last() != Some(r) {
                cur.push(*r);
            }
        } else {
            if cur.len() >= 2 {
                out.push(std::mem::take(&mut cur));
            }
            cur.clear();
        }
    }
    if cur.len() >= 2 {
        out.push(cur);
    }
    out
}

fn part_id(way_id: i64, part: usize) -> Result<i64, Error> {
    let part = i64::try_from(part).unwrap_or(i64::MAX);
    if part >= PART_ID_FACTOR {
        return Err(Error::Invalid(format!(
            "la vía {way_id} tiene más de {PART_ID_FACTOR} partes"
        )));
    }
    way_id
        .checked_mul(PART_ID_FACTOR)
        .and_then(|v| v.checked_add(part))
        .ok_or_else(|| Error::Invalid(format!("ID de vía fuera de rango: {way_id}")))
}

type Roads = (Vec<Segment>, Vec<Node>, usize);

fn roads(p: &Pass1, config: &Config) -> Result<Roads, Error> {
    let mut ways: Vec<&WayRec> = p.roads.iter().collect();
    ways.sort_by_key(|w| w.id);
    let way_runs: Vec<Vec<Vec<i64>>> = ways.iter().map(|w| runs(&w.refs, &p.nodes)).collect();
    let mut count: HashMap<i64, u32> = HashMap::new();
    for r in way_runs.iter().flatten() {
        for n in r {
            *count.entry(*n).or_default() += 1;
        }
    }
    let mut graph_nodes: HashSet<i64> = HashSet::new();
    let mut segments = Vec::new();
    let mut drivable = 0;
    for (w, wr) in ways.iter().zip(&way_runs) {
        if wr.is_empty() {
            continue;
        }
        drivable += 1;
        let class = tags::drivable_class(&w.tags).unwrap_or_default().to_owned();
        let speed = w
            .tags
            .tag("maxspeed")
            .and_then(tags::parse_maxspeed)
            .or_else(|| config.speeds.get(&class))
            .ok_or_else(|| Error::Invalid(format!("sin velocidad para la clase `{class}`")))?;
        let dir = tags::direction(&w.tags);
        let name = w.tags.tag("name").map(str::to_owned);
        let bridge = tags::flag(&w.tags, "bridge");
        let tunnel = tags::flag(&w.tags, "tunnel");
        let layer = tags::layer(&w.tags);
        let mut part = 0usize;
        for run in wr {
            let last = run.len() - 1;
            let mut start = 0;
            for i in 1..=last {
                if i != last && count[&run[i]] < 2 {
                    continue;
                }
                let mut ids = run[start..=i].to_vec();
                let (mut from, mut to) = (run[start], run[i]);
                if dir == Direction::Backward {
                    ids.reverse();
                    std::mem::swap(&mut from, &mut to);
                }
                let geometry: Vec<Coord> = ids.iter().map(|n| p.nodes[n]).collect();
                let length_cm = polyline_length_cm(&geometry).ok_or_else(|| {
                    Error::Invalid(format!("longitud fuera de rango en la vía {}", w.id))
                })?;
                let cost_ms = travel_time_ms(length_cm, speed).ok_or_else(|| {
                    Error::Invalid(format!("tiempo fuera de rango en la vía {}", w.id))
                })?;
                graph_nodes.insert(from);
                graph_nodes.insert(to);
                segments.push(Segment {
                    id: part_id(w.id, part)?,
                    way_id: w.id,
                    from,
                    to,
                    class: class.clone(),
                    oneway: dir != Direction::Both,
                    name: name.clone(),
                    length_cm,
                    speed_kmh: speed,
                    cost_ms,
                    bridge,
                    tunnel,
                    layer,
                    geometry,
                });
                part += 1;
                start = i;
            }
        }
    }
    segments.sort_by_key(|s| s.id);
    let mut nodes: Vec<Node> = graph_nodes
        .into_iter()
        .map(|id| Node {
            id,
            coord: p.nodes[&id],
        })
        .collect();
    nodes.sort_by_key(|n| n.id);
    Ok((segments, nodes, drivable))
}

fn drains(p: &Pass1) -> Result<Vec<Drain>, Error> {
    let mut out = Vec::new();
    for w in &p.drains {
        let Some(kind) = w.tags.tag("waterway").and_then(DrainKind::from_waterway) else {
            continue;
        };
        for (k, run) in runs(&w.refs, &p.nodes).into_iter().enumerate() {
            out.push(Drain {
                id: part_id(w.id, k)?,
                way_id: w.id,
                kind,
                name: w.tags.tag("name").map(str::to_owned),
                geometry: run.iter().map(|n| p.nodes[n]).collect(),
            });
        }
    }
    out.sort_by_key(|d| d.id);
    Ok(out)
}

fn services(p: &Pass1, member_ways: &HashMap<i64, Vec<i64>>) -> Vec<Service> {
    let mut out = p.services.clone();
    let coords = |ring: &[i64]| -> Option<Vec<Coord>> {
        ring.iter().map(|n| p.nodes.get(n).copied()).collect()
    };
    for w in &p.amenity_ways {
        let Some(kind) = w.tags.tag("amenity").and_then(ServiceKind::from_amenity) else {
            continue;
        };
        if w.refs.len() < 4 || w.refs.first() != w.refs.last() {
            continue;
        }
        if let Some(c) = coords(&w.refs).and_then(|ring| centroid(&[ring])) {
            out.push(Service {
                osm_type: OsmType::Way,
                osm_id: w.id,
                kind,
                name: name_of(&w.tags),
                coord: c,
            });
        }
    }
    for r in &p.relations {
        let parts: Option<Vec<Vec<i64>>> = r
            .outer_ways
            .iter()
            .map(|id| member_ways.get(id).cloned())
            .collect();
        let rings = parts
            .and_then(assemble_rings)
            .and_then(|rings| rings.iter().map(|r| coords(r)).collect::<Option<Vec<_>>>());
        if let Some(c) = rings.and_then(|r| centroid(&r)) {
            out.push(Service {
                osm_type: OsmType::Relation,
                osm_id: r.id,
                kind: r.kind,
                name: r.name.clone(),
                coord: c,
            });
        }
    }
    out.sort_by_key(|s| (s.osm_type, s.osm_id));
    out
}

/// Une vías por sus extremos hasta cerrar anillos. `None` si alguno queda abierto.
fn assemble_rings(mut parts: Vec<Vec<i64>>) -> Option<Vec<Vec<i64>>> {
    parts.retain(|p| p.len() >= 2);
    parts.reverse();
    let mut rings = Vec::new();
    while let Some(mut cur) = parts.pop() {
        while cur.first() != cur.last() {
            let end = *cur.last()?;
            let j = parts
                .iter()
                .rposition(|p| p.first() == Some(&end) || p.last() == Some(&end))?;
            let mut next = parts.remove(j);
            if next.first() != Some(&end) {
                next.reverse();
            }
            cur.extend_from_slice(&next[1..]);
        }
        if cur.len() >= 4 {
            rings.push(cur);
        }
    }
    (!rings.is_empty()).then_some(rings)
}

/// Centroide de área de uno o más anillos (en grados, plano local, suficiente para
/// polígonos de edificios). Si el área total es nula, promedio de vértices.
fn centroid(rings: &[Vec<Coord>]) -> Option<Coord> {
    let origin = rings.first()?.first()?;
    let (ox, oy) = (f64::from(origin.lon_e7), f64::from(origin.lat_e7));
    let (mut a_sum, mut cx, mut cy) = (0.0, 0.0, 0.0);
    let (mut vx, mut vy, mut vn) = (0.0, 0.0, 0.0);
    for ring in rings {
        let mut a = 0.0;
        let (mut rx, mut ry) = (0.0, 0.0);
        for w in ring.windows(2) {
            let (x0, y0) = (f64::from(w[0].lon_e7) - ox, f64::from(w[0].lat_e7) - oy);
            let (x1, y1) = (f64::from(w[1].lon_e7) - ox, f64::from(w[1].lat_e7) - oy);
            let cross = x0 * y1 - x1 * y0;
            a += cross;
            rx += (x0 + x1) * cross;
            ry += (y0 + y1) * cross;
        }
        for c in &ring[..ring.len() - 1] {
            vx += f64::from(c.lon_e7) - ox;
            vy += f64::from(c.lat_e7) - oy;
            vn += 1.0;
        }
        // Peso por área absoluta: el sentido de cada anillo no importa.
        let sign = if a < 0.0 { -1.0 } else { 1.0 };
        a_sum += a * sign;
        cx += rx * sign;
        cy += ry * sign;
    }
    let (x, y) = if a_sum > 0.0 {
        (cx / (3.0 * a_sum), cy / (3.0 * a_sum))
    } else if vn > 0.0 {
        (vx / vn, vy / vn)
    } else {
        return None;
    };
    Some(Coord::new((y + oy).round() as i32, (x + ox).round() as i32))
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn rings_join_reversed_parts() {
        let rings = assemble_rings(vec![vec![1, 2, 3], vec![1, 4, 3]]).unwrap();
        assert_eq!(rings, [vec![1, 2, 3, 4, 1]]);
        assert!(assemble_rings(vec![vec![1, 2, 3]]).is_none());
    }

    #[test]
    fn centroid_of_square_and_degenerate() {
        let sq = [(0, 0), (0, 10), (10, 10), (10, 0), (0, 0)].map(|(a, b)| Coord::new(a, b));
        assert_eq!(centroid(&[sq.to_vec()]), Some(Coord::new(5, 5)));
        let line = [(0, 0), (0, 10), (0, 0)].map(|(a, b)| Coord::new(a, b));
        assert_eq!(centroid(&[line.to_vec()]), Some(Coord::new(0, 5)));
    }
}
