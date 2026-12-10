//! Rectángulo de recorte en grados × 10⁷ (contrato, sección 1).

use std::fmt;
use std::str::FromStr;

use alerta_core::Coord;

/// Rectángulo sur/oeste/norte/este, bordes incluidos.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct BBox {
    /// Esquina suroeste.
    pub sw: Coord,
    /// Esquina noreste.
    pub ne: Coord,
}

impl BBox {
    /// Área metropolitana de Santa Cruz (S33), rectángulo por defecto: la unión de
    /// los límites administrativos OSM de los municipios Santa Cruz de la Sierra,
    /// Warnes, Cotoca, La Guardia y Porongo (Ayacucho), redondeada hacia afuera:
    /// sur −18,2715, oeste −63,5272, norte −17,0356, este −62,7486.
    pub const AREA_METROPOLITANA: Self = Self {
        sw: Coord::new(-182_715_000, -635_272_000),
        ne: Coord::new(-170_356_000, -627_486_000),
    };

    /// Centro de Santa Cruz de la Sierra (cobertura anterior a S33): sur −17,86,
    /// oeste −63,24, norte −17,72, este −63,10 (`docs/fair/mapas-osm/ciudad.json`).
    pub const SANTA_CRUZ: Self = Self {
        sw: Coord::new(-178_600_000, -632_400_000),
        ne: Coord::new(-177_200_000, -631_000_000),
    };

    /// Gran Santa Cruz 2026–2027 (anillos exteriores, Plan 3000, Villa 1.º de Mayo,
    /// Pampa de la Isla, Virgen de Luján, Cotoca, Warnes, La Guardia norte, Paurito y
    /// Urubó/Porongo): sur −17,98, oeste −63,36, norte −17,50, este −63,00.
    pub const GRAN_SANTA_CRUZ: Self = Self {
        sw: Coord::new(-179_800_000, -633_600_000),
        ne: Coord::new(-175_000_000, -630_000_000),
    };

    /// Crea el rectángulo desde grados. `None` si algún valor no es válido o
    /// sur > norte u oeste > este.
    pub fn from_degrees(south: f64, west: f64, north: f64, east: f64) -> Option<Self> {
        let sw = Coord::from_degrees(south, west)?;
        let ne = Coord::from_degrees(north, east)?;
        if !sw.is_valid() || !ne.is_valid() || sw.lat_e7 > ne.lat_e7 || sw.lon_e7 > ne.lon_e7 {
            return None;
        }
        Some(Self { sw, ne })
    }

    /// `true` si `c` está dentro o sobre el borde.
    pub fn contains(&self, c: Coord) -> bool {
        (self.sw.lat_e7..=self.ne.lat_e7).contains(&c.lat_e7)
            && (self.sw.lon_e7..=self.ne.lon_e7).contains(&c.lon_e7)
    }

    /// Sur, oeste, norte y este en grados.
    pub fn degrees(&self) -> [f64; 4] {
        [
            self.sw.lat_deg(),
            self.sw.lon_deg(),
            self.ne.lat_deg(),
            self.ne.lon_deg(),
        ]
    }

    /// Polígono en WKT (x = longitud, y = latitud), sentido antihorario.
    pub fn wkt(&self) -> String {
        let [s, w, n, e] = [
            self.sw.lat_e7,
            self.sw.lon_e7,
            self.ne.lat_e7,
            self.ne.lon_e7,
        ]
        .map(crate::db::e7);
        format!("POLYGON (({w} {s}, {e} {s}, {e} {n}, {w} {n}, {w} {s}))")
    }
}

impl Default for BBox {
    fn default() -> Self {
        Self::AREA_METROPOLITANA
    }
}

impl fmt::Display for BBox {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        let [s, w, n, e] = self.degrees();
        write!(f, "{s},{w},{n},{e}")
    }
}

impl FromStr for BBox {
    type Err = String;

    /// `sur,oeste,norte,este` en grados decimales, o los alias `metropolitana`
    /// (por defecto), `santa-cruz` (centro) y `gran-santa-cruz`.
    fn from_str(s: &str) -> Result<Self, Self::Err> {
        match s.trim().to_ascii_lowercase().as_str() {
            "metropolitana" | "area-metropolitana" | "area_metropolitana" => {
                return Ok(Self::AREA_METROPOLITANA);
            }
            "santa-cruz" | "santa_cruz" => return Ok(Self::SANTA_CRUZ),
            "gran-santa-cruz" | "gran_santa_cruz" => return Ok(Self::GRAN_SANTA_CRUZ),
            _ => {}
        }
        let parts: Vec<f64> = s
            .split(',')
            .map(|p| p.trim().parse::<f64>())
            .collect::<Result<_, _>>()
            .map_err(|_| format!("rectángulo inválido `{s}`: se espera sur,oeste,norte,este"))?;
        let [south, west, north, east] = parts[..] else {
            return Err(format!(
                "rectángulo inválido `{s}`: se esperan 4 valores sur,oeste,norte,este"
            ));
        };
        Self::from_degrees(south, west, north, east).ok_or_else(|| {
            format!("rectángulo inválido `{s}`: fuera de rango o sur > norte / oeste > este")
        })
    }
}
