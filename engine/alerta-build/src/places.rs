//! GeoJSON de lugares OSM del extracto del grafo (T64, D5).

use alerta_core::Coord;
use serde_json::{Value, json};

use crate::BBox;
use crate::manifest::SourceInfo;
use crate::tags::Tags;

const CLASSES: [&str; 3] = ["suburb", "neighbourhood", "quarter"];

pub(crate) struct Place {
    pub osm_id: i64,
    class: &'static str,
    name: String,
    coord: Coord,
}

impl Place {
    pub fn from_node(osm_id: i64, coord: Coord, tags: &impl Tags) -> Option<Self> {
        let place = tags.tag("place")?;
        let class = CLASSES.into_iter().find(|&class| class == place)?;
        let name = tags.tag("name").filter(|name| !name.trim().is_empty())?;
        Some(Self {
            osm_id,
            class,
            name: name.to_owned(),
            coord,
        })
    }

    fn feature(&self) -> Value {
        json!({
            "type": "Feature",
            "geometry": { "type": "Point", "coordinates": [self.coord.lon_deg(), self.coord.lat_deg()] },
            "properties": { "osmTipo": "N", "osmId": self.osm_id, "place": self.class, "nombre": self.name },
        })
    }
}

pub(crate) fn geojson(places: &[Place], source: &SourceInfo, bbox: BBox) -> Value {
    let mut counts = std::collections::BTreeMap::from(CLASSES.map(|class| (class, 0usize)));
    for place in places {
        *counts.entry(place.class).or_default() += 1;
    }
    let [south, west, north, east] = bbox.degrees();
    json!({
        "type": "FeatureCollection",
        "formatVersion": 1,
        "sha256Pbf": source.sha256,
        "fuente": "© colaboradores de OpenStreetMap (ODbL)",
        "fechaFuente": source.snapshot_utc,
        "origenFechaFuente": source.snapshot_origin,
        "bbox": [west, south, east, north],
        "conteo": counts,
        "features": places.iter().map(Place::feature).collect::<Vec<_>>(),
    })
}
