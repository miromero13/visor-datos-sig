//! Estadística espacial: Getis-Ord Gi* sobre hexágonos H3 y DBSCAN sobre puntos.
//!
//! # Gi* (Getis y Ord, 1992; Ord y Getis, 1995)
//!
//! Para `n` celdas con valores `x_j` (conteos de reportes) y pesos binarios
//! `w_ij = 1` si `j` está a `k` anillos H3 o menos de `i` (incluida `i`, por eso "*"),
//! restringidos a las celdas del área de estudio:
//!
//! ```text
//! X̄ = Σ x_j / n            S = √(Σ x_j² / n − X̄²)
//!
//!            Σ_j w_ij x_j − X̄ Σ_j w_ij
//! G*_i = ───────────────────────────────────────────
//!         S · √( (n Σ_j w_ij² − (Σ_j w_ij)²) / (n − 1) )
//! ```
//!
//! `G*_i` es un puntaje z; el valor p bilateral es `erfc(|z| / √2)`. Si `S = 0` o el
//! radicando es 0 (todas las celdas son vecinas de `i`), el z no está definido y se
//! devuelve `None`. Las celdas sin reportes deben incluirse con valor 0.
//!
//! # DBSCAN (Ester et al., 1996)
//!
//! Puntos proyectados a UTM 20S; vecinos de `p` = puntos a distancia ≤ `eps_m`
//! (incluido `p`). Un punto es núcleo si tiene al menos `min_points` vecinos. Los
//! puntos se recorren en el orden de entrada y los vecinos en orden de índice, así
//! que las etiquetas son deterministas: los grupos se numeran 0, 1, … en el orden en
//! que se descubren, un punto de borde queda en el primer grupo que lo alcanza y el
//! ruido queda en `None`.

use std::collections::HashMap;
use std::fmt;

use h3o::CellIndex;
use rstar::RTree;
use rstar::primitives::GeomWithData;

use crate::projection::Utm20S;
use crate::units::{Coord, distance};

/// Error de Gi*.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum GiStarError {
    /// Se necesitan al menos dos celdas.
    TooFewCells,
    /// Índice H3 inválido.
    InvalidCell(u64),
    /// Celda repetida.
    DuplicateCell(u64),
    /// Las celdas tienen resoluciones distintas.
    MixedResolution,
    /// Valor no finito.
    NonFiniteValue(u64),
}

impl fmt::Display for GiStarError {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        match self {
            Self::TooFewCells => write!(f, "Gi* necesita al menos dos celdas"),
            Self::InvalidCell(c) => write!(f, "celda H3 inválida: {c:x}"),
            Self::DuplicateCell(c) => write!(f, "celda H3 repetida: {c:x}"),
            Self::MixedResolution => write!(f, "celdas H3 de distinta resolución"),
            Self::NonFiniteValue(c) => write!(f, "valor no finito en la celda {c:x}"),
        }
    }
}

impl std::error::Error for GiStarError {}

/// Resultado de Gi* por celda.
#[derive(Clone, Copy, Debug, PartialEq)]
pub struct GiStar {
    /// Índice H3.
    pub cell: u64,
    /// Valor observado.
    pub value: f64,
    /// Cantidad de vecinos dentro del área de estudio (incluida la celda).
    pub neighbors: u32,
    /// Puntaje z `G*_i`; `None` si no está definido.
    pub z: Option<f64>,
    /// Valor p bilateral.
    pub p: Option<f64>,
}

/// Calcula Gi* con vecindad de `rings` anillos H3. Resultado ordenado por celda.
pub fn gi_star(values: &[(u64, f64)], rings: u32) -> Result<Vec<GiStar>, GiStarError> {
    if values.len() < 2 {
        return Err(GiStarError::TooFewCells);
    }
    let mut cells: Vec<(CellIndex, f64)> = Vec::with_capacity(values.len());
    for &(raw, x) in values {
        let cell = CellIndex::try_from(raw).map_err(|_| GiStarError::InvalidCell(raw))?;
        if !x.is_finite() {
            return Err(GiStarError::NonFiniteValue(raw));
        }
        cells.push((cell, x));
    }
    cells.sort_by_key(|(c, _)| *c);
    if let Some(w) = cells.windows(2).find(|w| w[0].0 == w[1].0) {
        return Err(GiStarError::DuplicateCell(u64::from(w[0].0)));
    }
    let res = cells[0].0.resolution();
    if cells.iter().any(|(c, _)| c.resolution() != res) {
        return Err(GiStarError::MixedResolution);
    }
    let index: HashMap<CellIndex, usize> = cells
        .iter()
        .enumerate()
        .map(|(i, (c, _))| (*c, i))
        .collect();
    let n = cells.len() as f64;
    let sum: f64 = cells.iter().map(|(_, x)| x).sum();
    let sum_sq: f64 = cells.iter().map(|(_, x)| x * x).sum();
    let mean = sum / n;
    let var = sum_sq / n - mean * mean;
    let s = if var > 0.0 { libm::sqrt(var) } else { 0.0 };
    let mut out = Vec::with_capacity(cells.len());
    for (cell, x) in &cells {
        let mut neigh: Vec<usize> = cell
            .grid_disk::<Vec<_>>(rings)
            .into_iter()
            .filter_map(|c| index.get(&c).copied())
            .collect();
        neigh.sort_unstable();
        let w_sum = neigh.len() as f64;
        let wx: f64 = neigh.iter().map(|j| cells[*j].1).sum();
        // Pesos binarios: Σ w² = Σ w.
        let radicand = (n * w_sum - w_sum * w_sum) / (n - 1.0);
        let z =
            (s > 0.0 && radicand > 0.0).then(|| (wx - mean * w_sum) / (s * libm::sqrt(radicand)));
        out.push(GiStar {
            cell: u64::from(*cell),
            value: *x,
            neighbors: neigh.len() as u32,
            z,
            p: z.map(|z| libm::erfc(z.abs() / core::f64::consts::SQRT_2)),
        });
    }
    Ok(out)
}

/// Error de DBSCAN.
#[derive(Clone, Copy, Debug, PartialEq)]
pub enum DbscanError {
    /// `eps_m` debe ser finito y positivo.
    InvalidEps(f64),
    /// `min_points` debe ser al menos 1.
    InvalidMinPoints,
    /// Coordenada fuera de rango.
    InvalidCoord(usize),
}

impl fmt::Display for DbscanError {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        match self {
            Self::InvalidEps(e) => write!(f, "eps inválido: {e}"),
            Self::InvalidMinPoints => write!(f, "min_points debe ser al menos 1"),
            Self::InvalidCoord(i) => write!(f, "coordenada inválida en el punto {i}"),
        }
    }
}

impl std::error::Error for DbscanError {}

/// DBSCAN sobre puntos WGS84 medidos en UTM 20S. Devuelve la etiqueta de grupo de
/// cada punto (`None` = ruido).
pub fn dbscan(
    points: &[Coord],
    eps_m: f64,
    min_points: usize,
) -> Result<Vec<Option<u32>>, DbscanError> {
    if !eps_m.is_finite() || eps_m <= 0.0 {
        return Err(DbscanError::InvalidEps(eps_m));
    }
    if min_points == 0 {
        return Err(DbscanError::InvalidMinPoints);
    }
    if let Some(i) = points.iter().position(|p| !p.is_valid()) {
        return Err(DbscanError::InvalidCoord(i));
    }
    let utm = Utm20S::new();
    let xy: Vec<[f64; 2]> = points.iter().map(|p| utm.forward(*p)).collect();
    if let Some(i) = xy.iter().position(|p| !p.iter().all(|v| v.is_finite())) {
        return Err(DbscanError::InvalidCoord(i));
    }
    let tree = RTree::bulk_load(
        xy.iter()
            .enumerate()
            .map(|(i, p)| GeomWithData::new(*p, i))
            .collect(),
    );
    // Margen para que el R-tree no descarte vecinos por redondeo; el filtro exacto
    // es `distance ≤ eps_m`.
    let query_d2 = eps_m * eps_m * (1.0 + 1e-9);
    let neighbors = |i: usize| -> Vec<usize> {
        let mut v: Vec<usize> = tree
            .locate_within_distance(xy[i], query_d2)
            .map(|g| g.data)
            .filter(|j| distance(xy[i], xy[*j]) <= eps_m)
            .collect();
        v.sort_unstable();
        v
    };
    let n = points.len();
    let mut labels: Vec<Option<u32>> = vec![None; n];
    let mut visited = vec![false; n];
    let mut cluster = 0u32;
    for i in 0..n {
        if visited[i] {
            continue;
        }
        visited[i] = true;
        let nb = neighbors(i);
        if nb.len() < min_points {
            continue;
        }
        labels[i] = Some(cluster);
        let mut queue = nb;
        let mut k = 0;
        while k < queue.len() {
            let j = queue[k];
            k += 1;
            if labels[j].is_none() {
                labels[j] = Some(cluster);
            }
            if !visited[j] {
                visited[j] = true;
                let nb2 = neighbors(j);
                if nb2.len() >= min_points {
                    queue.extend(nb2);
                }
            }
        }
        cluster += 1;
    }
    Ok(labels)
}

#[cfg(test)]
mod tests {
    use super::*;
    use h3o::{LatLng, Resolution};

    fn center() -> CellIndex {
        LatLng::new(-17.78, -63.18)
            .unwrap()
            .to_cell(Resolution::Nine)
    }

    #[test]
    fn gi_star_hand_computed_seven_cells() {
        // Celda central con 10 reportes y su primer anillo con 0; k = 1.
        // n = 7, X̄ = 10/7, S = √(100/7 − 100/49) = √600 / 7.
        // Central: vecinas las 7 → numerador 10 − (10/7)·7 = 0 → z = 0, pero el
        //   radicando (7·7 − 49)/6 = 0 → z indefinido.
        // Anillo: vecinas la propia, la central y 2 del anillo → Σw = 4, Σwx = 10;
        //   numerador = 10 − 40/7 = 30/7; radicando = (28 − 16)/6 = 2;
        //   z = (30/7) / (√600/7 · √2) = 30/√1200 = √3/2.
        let c = center();
        let mut values = vec![(u64::from(c), 10.0)];
        for r in c.grid_disk::<Vec<_>>(1) {
            if r != c {
                values.push((u64::from(r), 0.0));
            }
        }
        let out = gi_star(&values, 1).unwrap();
        assert_eq!(out.len(), 7);
        for g in &out {
            if g.cell == u64::from(c) {
                assert_eq!(g.neighbors, 7);
                assert_eq!(g.z, None);
            } else {
                assert_eq!(g.neighbors, 4);
                let z = g.z.unwrap();
                assert!((z - 3f64.sqrt() / 2.0).abs() < 1e-12, "{z}");
                // p = erfc(0,866/√2) ≈ 0,3865.
                assert!((g.p.unwrap() - 0.386_476_0).abs() < 1e-6, "{:?}", g.p);
            }
        }
    }

    #[test]
    fn gi_star_two_ring_hot_spot() {
        // Disco de radio 2 (19 celdas); valores 5 en el centro y su anillo, 0 afuera.
        // Con k = 1 el centro ve 7 celdas de valor 5: n = 19, Σx = 35, Σx² = 175,
        // X̄ = 35/19, S² = 175/19 − (35/19)² = (3325 − 1225)/361 = 2100/361,
        // radicando = (19·7 − 49)/18 = 84/18 = 14/3,
        // z = (35 − 7·35/19) / (√2100/19 · √(14/3)) = (420/19)/(√9800/19) = 420/√9800.
        let c = center();
        let inner: Vec<CellIndex> = c.grid_disk(1);
        let values: Vec<(u64, f64)> = c
            .grid_disk::<Vec<_>>(2)
            .into_iter()
            .map(|x| (u64::from(x), if inner.contains(&x) { 5.0 } else { 0.0 }))
            .collect();
        let out = gi_star(&values, 1).unwrap();
        let g = out.iter().find(|g| g.cell == u64::from(c)).unwrap();
        assert!((g.z.unwrap() - 420.0 / 9800f64.sqrt()).abs() < 1e-12);
    }

    #[test]
    fn gi_star_errors() {
        let c = u64::from(center());
        assert_eq!(gi_star(&[(c, 1.0)], 1), Err(GiStarError::TooFewCells));
        assert_eq!(
            gi_star(&[(c, 1.0), (c, 2.0)], 1),
            Err(GiStarError::DuplicateCell(c))
        );
        assert_eq!(
            gi_star(&[(c, 1.0), (0, 2.0)], 1),
            Err(GiStarError::InvalidCell(0))
        );
        let other = u64::from(
            LatLng::new(-17.78, -63.18)
                .unwrap()
                .to_cell(Resolution::Seven),
        );
        assert_eq!(
            gi_star(&[(c, 1.0), (other, 2.0)], 1),
            Err(GiStarError::MixedResolution)
        );
        assert_eq!(
            gi_star(&[(c, f64::NAN), (other, 2.0)], 1),
            Err(GiStarError::NonFiniteValue(c))
        );
        // Todos iguales: S = 0 → z indefinido.
        let n: Vec<(u64, f64)> = center()
            .grid_disk::<Vec<_>>(1)
            .into_iter()
            .map(|x| (u64::from(x), 3.0))
            .collect();
        assert!(gi_star(&n, 1).unwrap().iter().all(|g| g.z.is_none()));
    }

    fn offset(base: Coord, dx_m: f64, dy_m: f64) -> Coord {
        let utm = Utm20S::new();
        let p = utm.forward(base);
        utm.inverse([p[0] + dx_m, p[1] + dy_m]).unwrap()
    }

    #[test]
    fn dbscan_hand_case() {
        let o = Coord::new(-178_000_000, -631_800_000);
        // Grupo A: 0, 1, 2 cada 9 m; grupo B: 3, 4, 5 a ~10 m; 6 aislado;
        // 7 a 18 m de 2 y 27 m de 1: solo 2 vecinos (borde de A, no núcleo).
        let pts = [
            offset(o, 0.0, 0.0),
            offset(o, 9.0, 0.0),
            offset(o, 18.0, 0.0),
            offset(o, 500.0, 0.0),
            offset(o, 510.0, 0.0),
            offset(o, 505.0, 8.0),
            offset(o, 0.0, 300.0),
            offset(o, 36.0, 0.0),
        ];
        let labels = dbscan(&pts, 20.0, 3).unwrap();
        assert_eq!(
            labels,
            vec![
                Some(0),
                Some(0),
                Some(0),
                Some(1),
                Some(1),
                Some(1),
                None,
                Some(0)
            ]
        );
        assert_eq!(dbscan(&pts, 5.0, 2).unwrap(), vec![None; 8]);
        assert_eq!(dbscan(&pts, 0.0, 2), Err(DbscanError::InvalidEps(0.0)));
        assert_eq!(dbscan(&pts, 1.0, 0), Err(DbscanError::InvalidMinPoints));
        assert_eq!(
            dbscan(&[Coord::new(i32::MAX, 0)], 1.0, 1),
            Err(DbscanError::InvalidCoord(0))
        );
    }
}
