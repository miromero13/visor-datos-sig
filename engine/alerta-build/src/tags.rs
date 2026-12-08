//! Interpretación de etiquetas OSM según el contrato de la red vial (secciones 2 a 4).

use std::collections::BTreeMap;

use alerta_core::Direction;

/// Clases base de `highway` transitables en auto (contrato, sección 2). También se
/// aceptan sus variantes `_link`.
pub const DRIVABLE_CLASSES: [&str; 9] = [
    "motorway",
    "trunk",
    "primary",
    "secondary",
    "tertiary",
    "unclassified",
    "residential",
    "living_street",
    "service",
];

/// Velocidades iniciales por clase en km/h (contrato, sección 4).
pub const DEFAULT_SPEEDS: [(&str, u32); 9] = [
    ("motorway", 80),
    ("trunk", 70),
    ("primary", 50),
    ("secondary", 40),
    ("tertiary", 35),
    ("unclassified", 30),
    ("residential", 25),
    ("living_street", 10),
    ("service", 15),
];

/// Clase base de una clase `highway` (`primary_link` → `primary`).
pub fn base_class(class: &str) -> &str {
    class.strip_suffix("_link").unwrap_or(class)
}

/// Tabla de velocidades por clase. Una clase `_link` sin valor propio usa el de su
/// clase base.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct SpeedTable(BTreeMap<String, u32>);

impl Default for SpeedTable {
    fn default() -> Self {
        Self(
            DEFAULT_SPEEDS
                .iter()
                .map(|(c, v)| ((*c).to_owned(), *v))
                .collect(),
        )
    }
}

impl SpeedTable {
    /// Fija la velocidad de una clase transitable (o su `_link`).
    pub fn set(&mut self, class: &str, kmh: u32) -> Result<(), String> {
        if !is_drivable_class(class) {
            return Err(format!("clase de vía no transitable: `{class}`"));
        }
        if kmh == 0 || kmh > 300 {
            return Err(format!(
                "velocidad fuera de rango para `{class}`: {kmh} km/h (1..=300)"
            ));
        }
        self.0.insert(class.to_owned(), kmh);
        Ok(())
    }

    /// Velocidad por defecto de una clase transitable.
    pub fn get(&self, class: &str) -> Option<u32> {
        self.0
            .get(class)
            .or_else(|| self.0.get(base_class(class)))
            .copied()
    }

    /// Pares (clase, km/h) en orden alfabético.
    pub fn entries(&self) -> impl Iterator<Item = (&str, u32)> {
        self.0.iter().map(|(k, v)| (k.as_str(), *v))
    }
}

/// `true` si la clase `highway` es transitable en auto.
pub fn is_drivable_class(class: &str) -> bool {
    DRIVABLE_CLASSES.contains(&base_class(class))
}

/// Etiquetas de una vía ya leídas.
pub trait Tags {
    /// Valor de una clave.
    fn tag(&self, key: &str) -> Option<&str>;
}

impl Tags for [(String, String)] {
    fn tag(&self, key: &str) -> Option<&str> {
        self.iter().find(|(k, _)| k == key).map(|(_, v)| v.as_str())
    }
}

impl Tags for Vec<(String, String)> {
    fn tag(&self, key: &str) -> Option<&str> {
        self.as_slice().tag(key)
    }
}

/// Clase transitable de la vía, o `None` si no entra en la red (contrato,
/// sección 2: `highway` fuera de la lista, `access=no|private`, `area=yes`).
pub fn drivable_class<T: Tags + ?Sized>(t: &T) -> Option<&str> {
    let class = t.tag("highway")?;
    if !is_drivable_class(class) {
        return None;
    }
    if matches!(t.tag("access"), Some("no" | "private")) || t.tag("area") == Some("yes") {
        return None;
    }
    Some(class)
}

/// Sentido de circulación (contrato, sección 3).
pub fn direction<T: Tags + ?Sized>(t: &T) -> Direction {
    match t.tag("oneway") {
        Some("yes" | "true" | "1") => Direction::Forward,
        Some("-1") => Direction::Backward,
        _ if t.tag("junction") == Some("roundabout") => Direction::Forward,
        _ => Direction::Both,
    }
}

/// `maxspeed` en km/h si es numérico: `"60"`, `"60 km/h"`, `"60km/h"`, `"60 kmh"`
/// o `"60 kph"`. Cualquier otro valor (`mph`, `walk`, listas, `0`) se descarta.
pub fn parse_maxspeed(v: &str) -> Option<u32> {
    let v = v.trim();
    let digits_end = v.find(|c: char| !c.is_ascii_digit()).unwrap_or(v.len());
    let (num, rest) = v.split_at(digits_end);
    if num.is_empty() || !matches!(rest.trim(), "" | "km/h" | "kmh" | "kph") {
        return None;
    }
    let kmh: u32 = num.parse().ok()?;
    (1..=300).contains(&kmh).then_some(kmh)
}

/// `bridge`/`tunnel` presente y distinto de `no`.
pub fn flag<T: Tags + ?Sized>(t: &T, key: &str) -> bool {
    t.tag(key).is_some_and(|v| v != "no")
}

/// `layer` entero; 0 por defecto o si no es entero.
pub fn layer<T: Tags + ?Sized>(t: &T) -> i32 {
    t.tag("layer")
        .and_then(|v| v.trim().parse::<i32>().ok())
        .unwrap_or(0)
}

#[cfg(test)]
mod tests {
    use super::*;

    fn t(pairs: &[(&str, &str)]) -> Vec<(String, String)> {
        pairs
            .iter()
            .map(|(k, v)| ((*k).to_owned(), (*v).to_owned()))
            .collect()
    }

    #[test]
    fn maxspeed_forms() {
        assert_eq!(parse_maxspeed("60"), Some(60));
        assert_eq!(parse_maxspeed(" 45 km/h "), Some(45));
        assert_eq!(parse_maxspeed("45kmh"), Some(45));
        assert_eq!(parse_maxspeed("45 kph"), Some(45));
        for bad in [
            "30 mph", "walk", "50;60", "0", "", "BO:urban", "-5", "999", "4.5",
        ] {
            assert_eq!(parse_maxspeed(bad), None, "{bad}");
        }
    }

    #[test]
    fn link_classes() {
        assert!(is_drivable_class("primary_link"));
        assert!(is_drivable_class("service"));
        assert!(!is_drivable_class("footway"));
        assert!(!is_drivable_class("footway_link"));
        assert!(!is_drivable_class("_link"));
        let s = SpeedTable::default();
        assert_eq!(s.get("trunk_link"), Some(70));
        assert_eq!(s.get("footway"), None);
    }

    #[test]
    fn direction_rules() {
        assert_eq!(direction(&t(&[("oneway", "yes")])), Direction::Forward);
        assert_eq!(direction(&t(&[("oneway", "-1")])), Direction::Backward);
        assert_eq!(
            direction(&t(&[("junction", "roundabout")])),
            Direction::Forward
        );
        assert_eq!(
            direction(&t(&[("junction", "roundabout"), ("oneway", "-1")])),
            Direction::Backward
        );
        assert_eq!(direction(&t(&[("oneway", "reversible")])), Direction::Both);
        assert_eq!(direction(&t(&[])), Direction::Both);
    }
}
