//! Proyección Transversa de Mercator (UTM) implementada en Rust puro.
//!
//! Se usan las series de Krüger hasta n⁶ en la forma de Karney (2011), "Transverse
//! Mercator with an accuracy of a few nanometers", J. Geodesy 85(8) — la misma
//! formulación que `etmerc` de PROJ. Dentro de la zona el error es del orden del
//! nanómetro. Toda la trigonometría pasa por `libm`, de modo que el resultado es
//! idéntico bit a bit en linux-x64, WebAssembly y Android.
//!
//! [`Utm20S`] es EPSG:32720 (WGS84, UTM zona 20 sur), la proyección del contrato.

use crate::units::{COORD_SCALE, Coord};

const WGS84_A: f64 = 6_378_137.0;
const WGS84_F: f64 = 1.0 / 298.257_223_563;

/// Parámetros de una proyección Transversa de Mercator sobre el elipsoide WGS84.
#[derive(Clone, Debug)]
pub struct TransverseMercator {
    lon0: f64,
    k0: f64,
    false_easting: f64,
    false_northing: f64,
    e: f64,
    e2: f64,
    /// Radio rectificante A.
    a_rect: f64,
    alpha: [f64; 6],
    beta: [f64; 6],
}

impl TransverseMercator {
    /// Proyección UTM de la zona `zone` (1..=60), hemisferio sur si `south`.
    pub fn utm(zone: u8, south: bool) -> Self {
        let lon0_deg = f64::from(zone) * 6.0 - 183.0;
        Self::new(
            lon0_deg,
            0.9996,
            500_000.0,
            if south { 10_000_000.0 } else { 0.0 },
        )
    }

    /// Transversa de Mercator con meridiano central `lon0_deg`, factor de escala
    /// `k0` y falsos este/norte en metros.
    pub fn new(lon0_deg: f64, k0: f64, false_easting: f64, false_northing: f64) -> Self {
        let f = WGS84_F;
        let n = f / (2.0 - f);
        let n2 = n * n;
        let n3 = n2 * n;
        let n4 = n3 * n;
        let n5 = n4 * n;
        let n6 = n5 * n;
        let e2 = f * (2.0 - f);
        let a_rect = WGS84_A / (1.0 + n) * (1.0 + n2 / 4.0 + n4 / 64.0 + n6 / 256.0);
        let alpha = [
            n / 2.0 - 2.0 / 3.0 * n2 + 5.0 / 16.0 * n3 + 41.0 / 180.0 * n4 - 127.0 / 288.0 * n5
                + 7891.0 / 37800.0 * n6,
            13.0 / 48.0 * n2 - 3.0 / 5.0 * n3 + 557.0 / 1440.0 * n4 + 281.0 / 630.0 * n5
                - 1_983_433.0 / 1_935_360.0 * n6,
            61.0 / 240.0 * n3 - 103.0 / 140.0 * n4
                + 15061.0 / 26880.0 * n5
                + 167_603.0 / 181_440.0 * n6,
            49561.0 / 161_280.0 * n4 - 179.0 / 168.0 * n5 + 6_601_661.0 / 7_257_600.0 * n6,
            34729.0 / 80640.0 * n5 - 3_418_889.0 / 1_995_840.0 * n6,
            212_378_941.0 / 319_334_400.0 * n6,
        ];
        let beta = [
            n / 2.0 - 2.0 / 3.0 * n2 + 37.0 / 96.0 * n3 - 1.0 / 360.0 * n4 - 81.0 / 512.0 * n5
                + 96199.0 / 604_800.0 * n6,
            n2 / 48.0 + n3 / 15.0 - 437.0 / 1440.0 * n4 + 46.0 / 105.0 * n5
                - 1_118_711.0 / 3_870_720.0 * n6,
            17.0 / 480.0 * n3 - 37.0 / 840.0 * n4 - 209.0 / 4480.0 * n5 + 5569.0 / 90720.0 * n6,
            4397.0 / 161_280.0 * n4 - 11.0 / 504.0 * n5 - 830_251.0 / 7_257_600.0 * n6,
            4583.0 / 161_280.0 * n5 - 108_847.0 / 3_991_680.0 * n6,
            20_648_693.0 / 638_668_800.0 * n6,
        ];
        Self {
            lon0: lon0_deg.to_radians(),
            k0,
            false_easting,
            false_northing,
            e: libm::sqrt(e2),
            e2,
            a_rect,
            alpha,
            beta,
        }
    }

    /// Proyecta latitud/longitud en grados a (este, norte) en metros.
    pub fn forward_deg(&self, lat_deg: f64, lon_deg: f64) -> [f64; 2] {
        let phi = lat_deg.to_radians();
        let lam = lon_deg.to_radians() - self.lon0;
        let sin_phi = libm::sin(phi);
        // tan de la latitud conforme.
        let tau = libm::sinh(libm::atanh(sin_phi) - self.e * libm::atanh(self.e * sin_phi));
        let cos_lam = libm::cos(lam);
        let xi_p = libm::atan2(tau, cos_lam);
        let eta_p = libm::atanh(libm::sin(lam) / libm::sqrt(1.0 + tau * tau));
        let mut xi = xi_p;
        let mut eta = eta_p;
        for (j, a) in self.alpha.iter().enumerate() {
            let k = 2.0 * (j as f64 + 1.0);
            xi += a * libm::sin(k * xi_p) * libm::cosh(k * eta_p);
            eta += a * libm::cos(k * xi_p) * libm::sinh(k * eta_p);
        }
        [
            self.false_easting + self.k0 * self.a_rect * eta,
            self.false_northing + self.k0 * self.a_rect * xi,
        ]
    }

    /// Inversa: (este, norte) en metros a (latitud, longitud) en grados.
    pub fn inverse_deg(&self, xy: [f64; 2]) -> (f64, f64) {
        let xi = (xy[1] - self.false_northing) / (self.k0 * self.a_rect);
        let eta = (xy[0] - self.false_easting) / (self.k0 * self.a_rect);
        let mut xi_p = xi;
        let mut eta_p = eta;
        for (j, b) in self.beta.iter().enumerate() {
            let k = 2.0 * (j as f64 + 1.0);
            xi_p -= b * libm::sin(k * xi) * libm::cosh(k * eta);
            eta_p -= b * libm::cos(k * xi) * libm::sinh(k * eta);
        }
        let sinh_eta = libm::sinh(eta_p);
        let cos_xi = libm::cos(xi_p);
        let lam = libm::atan2(sinh_eta, cos_xi);
        // tan de la latitud conforme y su inversa por Newton (Karney 2011, ec. 19–21).
        let tau_p = libm::sin(xi_p) / libm::sqrt(sinh_eta * sinh_eta + cos_xi * cos_xi);
        let mut tau = tau_p;
        // Número fijo de iteraciones: la convergencia es cuadrática y así el resultado
        // no depende de una comparación de tolerancia.
        for _ in 0..5 {
            let sq = libm::sqrt(1.0 + tau * tau);
            let sigma = libm::sinh(self.e * libm::atanh(self.e * tau / sq));
            let tau_i = tau * libm::sqrt(1.0 + sigma * sigma) - sigma * sq;
            let dtau = (tau_p - tau_i) / libm::sqrt(1.0 + tau_i * tau_i)
                * (1.0 + (1.0 - self.e2) * tau * tau)
                / ((1.0 - self.e2) * sq);
            tau += dtau;
        }
        let phi = libm::atan(tau);
        (phi.to_degrees(), (lam + self.lon0).to_degrees())
    }
}

/// UTM zona 20 sur (EPSG:32720), la proyección métrica del contrato.
#[derive(Clone, Debug)]
pub struct Utm20S(TransverseMercator);

impl Default for Utm20S {
    fn default() -> Self {
        Self::new()
    }
}

impl Utm20S {
    /// Crea la proyección EPSG:32720.
    pub fn new() -> Self {
        Self(TransverseMercator::utm(20, true))
    }

    /// Proyecta una coordenada a (este, norte) en metros.
    pub fn forward(&self, c: Coord) -> [f64; 2] {
        self.0.forward_deg(
            f64::from(c.lat_e7) / COORD_SCALE,
            f64::from(c.lon_e7) / COORD_SCALE,
        )
    }

    /// Inversa redondeada a 10⁻⁷ grados. Devuelve `None` si queda fuera de rango.
    pub fn inverse(&self, xy: [f64; 2]) -> Option<Coord> {
        let (lat, lon) = self.0.inverse_deg(xy);
        Coord::from_degrees(lat, lon)
    }

    /// La proyección subyacente.
    pub fn projection(&self) -> &TransverseMercator {
        &self.0
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn close(a: f64, b: f64, tol: f64) -> bool {
        (a - b).abs() <= tol
    }

    #[test]
    fn central_meridian_at_equator_is_false_origin() {
        let p = TransverseMercator::utm(20, true).forward_deg(0.0, -63.0);
        assert!(
            close(p[0], 500_000.0, 1e-9) && close(p[1], 10_000_000.0, 1e-9),
            "{p:?}"
        );
    }

    #[test]
    fn equator_three_degrees_east_matches_reference() {
        // Valor de referencia publicado para la TM de UTM (k0 = 0,9996, WGS84):
        // en el ecuador, a 3° del meridiano central, x = 333 978,556 919 m.
        let p = TransverseMercator::utm(20, true).forward_deg(0.0, -60.0);
        assert!(close(p[0], 833_978.556_919, 1e-4), "{p:?}");
        assert!(close(p[1], 10_000_000.0, 1e-6), "{p:?}");
        let w = TransverseMercator::utm(20, true).forward_deg(0.0, -66.0);
        assert!(close(w[0], 500_000.0 - 333_978.556_919, 1e-4), "{w:?}");
    }

    #[test]
    fn agrees_with_proj4rs_around_santa_cruz() {
        use proj4rs::proj::Proj;
        let src = Proj::from_proj_string("+proj=longlat +datum=WGS84 +no_defs").unwrap();
        let dst =
            Proj::from_proj_string("+proj=utm +zone=20 +south +datum=WGS84 +units=m +no_defs")
                .unwrap();
        let utm = Utm20S::new();
        let mut max_err: f64 = 0.0;
        for i in 0..=20 {
            for j in 0..=20 {
                let lat = -18.5 + f64::from(i) * 0.1;
                let lon = -64.0 + f64::from(j) * 0.1;
                let mut pt = (lon.to_radians(), lat.to_radians(), 0.0);
                proj4rs::transform::transform(&src, &dst, &mut pt).unwrap();
                let ours = utm.projection().forward_deg(lat, lon);
                max_err = max_err
                    .max((ours[0] - pt.0).abs())
                    .max((ours[1] - pt.1).abs());
            }
        }
        assert!(max_err < 1e-6, "max error {max_err} m");
    }

    #[test]
    fn inverse_round_trips() {
        let utm = Utm20S::new();
        for c in [
            Coord::new(-177_800_000, -631_800_000),
            Coord::new(-178_520_000, -631_480_000),
            Coord::new(-172_000_000, -660_000_000),
            Coord::new(0, -630_000_000),
        ] {
            let xy = utm.forward(c);
            assert_eq!(utm.inverse(xy), Some(c));
            let (lat, lon) = utm.projection().inverse_deg(xy);
            assert!(close(lat, c.lat_deg(), 1e-10) && close(lon, c.lon_deg(), 1e-10));
        }
    }
}
