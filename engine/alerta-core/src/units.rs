//! Unidades enteras del contrato (sección 4) y medidas sobre UTM 20S.

use crate::projection::Utm20S;

/// Factor de escala de las coordenadas: grados × 10⁷ en `i32` (precisión nativa de OSM).
pub const COORD_SCALE: f64 = 1e7;

const MAX_LAT_E7: i32 = 900_000_000;
const MAX_LON_E7: i32 = 1_800_000_000;

/// Coordenada WGS84 en grados × 10⁷.
#[derive(Clone, Copy, Debug, PartialEq, Eq, Hash, PartialOrd, Ord)]
pub struct Coord {
    /// Latitud en grados × 10⁷.
    pub lat_e7: i32,
    /// Longitud en grados × 10⁷.
    pub lon_e7: i32,
}

impl Coord {
    /// Crea una coordenada sin validar el rango.
    pub const fn new(lat_e7: i32, lon_e7: i32) -> Self {
        Self { lat_e7, lon_e7 }
    }

    /// Convierte grados decimales redondeando al entero más cercano de 10⁻⁷ grados.
    /// Devuelve `None` si el valor no es finito o queda fuera de rango.
    pub fn from_degrees(lat: f64, lon: f64) -> Option<Self> {
        if !lat.is_finite() || !lon.is_finite() {
            return None;
        }
        let lat_e7 = libm::round(lat * COORD_SCALE);
        let lon_e7 = libm::round(lon * COORD_SCALE);
        if lat_e7.abs() > f64::from(MAX_LAT_E7) || lon_e7.abs() > f64::from(MAX_LON_E7) {
            return None;
        }
        Some(Self::new(lat_e7 as i32, lon_e7 as i32))
    }

    /// Latitud en grados.
    pub fn lat_deg(self) -> f64 {
        f64::from(self.lat_e7) / COORD_SCALE
    }

    /// Longitud en grados.
    pub fn lon_deg(self) -> f64 {
        f64::from(self.lon_e7) / COORD_SCALE
    }

    /// `true` si la latitud está en ±90° y la longitud en ±180°.
    pub fn is_valid(self) -> bool {
        (-MAX_LAT_E7..=MAX_LAT_E7).contains(&self.lat_e7)
            && (-MAX_LON_E7..=MAX_LON_E7).contains(&self.lon_e7)
    }
}

/// Tiempo de recorrido en milisegundos = longitud / velocidad, redondeado hacia arriba.
///
/// `v` km/h = `v / 36` cm/ms, así que `t = ⌈36 · longitud_cm / v⌉`. Devuelve `None`
/// si la velocidad es cero o el resultado no cabe en `u32`.
pub fn travel_time_ms(length_cm: u32, speed_kmh: u32) -> Option<u32> {
    if speed_kmh == 0 {
        return None;
    }
    let ms = (36 * u64::from(length_cm)).div_ceil(u64::from(speed_kmh));
    u32::try_from(ms).ok()
}

/// Costo penalizado: `⌈costo × factor / 1000⌉` (contrato, sección 4).
pub fn penalized_cost(cost_ms: u64, factor_permille: u32) -> u64 {
    (u128::from(cost_ms) * u128::from(factor_permille))
        .div_ceil(1000)
        .min(u128::from(u64::MAX)) as u64
}

/// Longitud de una polilínea en centímetros medida en UTM 20S, redondeada al
/// centímetro más cercano. Devuelve `None` si alguna coordenada es inválida o el
/// resultado no cabe en `u32`.
pub fn polyline_length_cm(points: &[Coord]) -> Option<u32> {
    if points.iter().any(|p| !p.is_valid()) {
        return None;
    }
    let utm = Utm20S::new();
    let mut total_m = 0.0;
    let mut prev: Option<[f64; 2]> = None;
    for p in points {
        let xy = utm.forward(*p);
        if let Some(q) = prev {
            total_m += distance(q, xy);
        }
        prev = Some(xy);
    }
    let cm = libm::round(total_m * 100.0);
    if cm > f64::from(u32::MAX) {
        None
    } else {
        Some(cm as u32)
    }
}

/// Distancia euclidiana entre dos puntos proyectados, en metros.
pub(crate) fn distance(a: [f64; 2], b: [f64; 2]) -> f64 {
    let dx = a[0] - b[0];
    let dy = a[1] - b[1];
    libm::sqrt(dx * dx + dy * dy)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn travel_time_rounds_up() {
        // 10 m a 36 km/h = 1 s exacto.
        assert_eq!(travel_time_ms(1000, 36), Some(1000));
        // 1 cm a 50 km/h = 0,72 ms → 1 ms.
        assert_eq!(travel_time_ms(1, 50), Some(1));
        assert_eq!(travel_time_ms(0, 50), Some(0));
        assert_eq!(travel_time_ms(100, 0), None);
        // 100 m a 25 km/h = 14,4 s.
        assert_eq!(travel_time_ms(10_000, 25), Some(14_400));
    }

    #[test]
    fn penalty_rounds_up() {
        assert_eq!(penalized_cost(1000, 1000), 1000);
        assert_eq!(penalized_cost(1000, 1500), 1500);
        assert_eq!(penalized_cost(7, 1001), 8); // 7,007 → 8
        assert_eq!(penalized_cost(0, 5000), 0);
    }

    #[test]
    fn coord_conversion_rounds_and_validates() {
        assert_eq!(
            Coord::from_degrees(-17.78, -63.18),
            Some(Coord::new(-177_800_000, -631_800_000))
        );
        assert_eq!(Coord::from_degrees(91.0, 0.0), None);
        assert_eq!(Coord::from_degrees(f64::NAN, 0.0), None);
        assert!(!Coord::new(0, 1_800_000_001).is_valid());
    }

    #[test]
    fn polyline_length_is_metric() {
        // 0,001° de latitud ≈ 110,6 m cerca de −17,8°.
        let a = Coord::new(-178_000_000, -631_800_000);
        let b = Coord::new(-177_990_000, -631_800_000);
        let cm = polyline_length_cm(&[a, b]).unwrap();
        assert!((11_050..11_070).contains(&cm), "{cm}");
        assert_eq!(polyline_length_cm(&[a]), Some(0));
        assert_eq!(polyline_length_cm(&[Coord::new(i32::MAX, 0)]), None);
    }
}
