//! Fechas de instantánea OSM en UTC y comparación con la de OSRM (P7, V19, V42).

use std::fmt;
use std::str::FromStr;

const DAY: i64 = 86_400;

/// Días desde 1970-01-01 para una fecha del calendario gregoriano proléptico
/// (algoritmo `days_from_civil` de Howard Hinnant).
pub fn days_from_civil(y: i64, m: u32, d: u32) -> i64 {
    let y = if m <= 2 { y - 1 } else { y };
    let era = y.div_euclid(400);
    let yoe = y - era * 400;
    let m = i64::from(m);
    let mp = if m > 2 { m - 3 } else { m + 9 };
    let doy = (153 * mp + 2) / 5 + i64::from(d) - 1;
    let doe = yoe * 365 + yoe / 4 - yoe / 100 + doy;
    era * 146_097 + doe - 719_468
}

/// Inversa de [`days_from_civil`].
pub fn civil_from_days(z: i64) -> (i64, u32, u32) {
    let z = z + 719_468;
    let era = z.div_euclid(146_097);
    let doe = z - era * 146_097;
    let yoe = (doe - doe / 1460 + doe / 36_524 - doe / 146_096) / 365;
    let doy = doe - (365 * yoe + yoe / 4 - yoe / 100);
    let mp = (5 * doy + 2) / 153;
    let d = (doy - (153 * mp + 2) / 5 + 1) as u32;
    let m = if mp < 10 { mp + 3 } else { mp - 9 } as u32;
    let y = yoe + era * 400 + i64::from(m <= 2);
    (y, m, d)
}

/// Segundos Unix → `AAAA-MM-DDTHH:MM:SSZ`.
pub fn format_unix(t: i64) -> String {
    let (y, m, d) = civil_from_days(t.div_euclid(DAY));
    let s = t.rem_euclid(DAY);
    format!(
        "{y:04}-{m:02}-{d:02}T{:02}:{:02}:{:02}Z",
        s / 3600,
        s / 60 % 60,
        s % 60
    )
}

/// Segundos Unix → `AAAA-MM-DD HH:MM:SS` (para `CONVERT(datetime2, …, 120)`).
pub fn sql_datetime(t: i64) -> String {
    format_unix(t)
        .replace('T', " ")
        .trim_end_matches('Z')
        .to_owned()
}

/// Fecha de instantánea dada por el operador.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum SnapshotDate {
    /// `AAAA-MM-DD`: medianoche UTC del día; se compara por día.
    Day(i64),
    /// `AAAA-MM-DDTHH:MM:SSZ`: instante exacto; se compara al segundo.
    Instant(i64),
}

impl SnapshotDate {
    /// Segundos Unix representados.
    pub fn unix(self) -> i64 {
        match self {
            Self::Day(t) | Self::Instant(t) => t,
        }
    }

    /// Desfase `grafo − esta fecha` en segundos: con día, la diferencia entre fechas
    /// UTC (múltiplo de 86 400); con instante, la diferencia exacta.
    pub fn gap_seconds(self, graph_unix: i64) -> i64 {
        match self {
            Self::Day(t) => (graph_unix.div_euclid(DAY) - t.div_euclid(DAY)) * DAY,
            Self::Instant(t) => graph_unix - t,
        }
    }
}

impl fmt::Display for SnapshotDate {
    /// Igual que la entrada: `AAAA-MM-DD` o `AAAA-MM-DDTHH:MM:SSZ`.
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        match self {
            Self::Day(t) => write!(f, "{}", &format_unix(*t)[..10]),
            Self::Instant(t) => write!(f, "{}", format_unix(*t)),
        }
    }
}

fn parse_num(s: &str, len: usize) -> Option<u32> {
    (s.len() == len && s.bytes().all(|b| b.is_ascii_digit()))
        .then(|| s.parse().ok())
        .flatten()
}

fn parse_day(s: &str) -> Option<i64> {
    let mut it = s.split('-');
    let (y, m, d) = (
        parse_num(it.next()?, 4)?,
        parse_num(it.next()?, 2)?,
        parse_num(it.next()?, 2)?,
    );
    if it.next().is_some() || !(1..=12).contains(&m) || d == 0 {
        return None;
    }
    let days = days_from_civil(i64::from(y), m, d);
    // Rechaza el 30 de febrero y similares: la fecha debe volver igual.
    (civil_from_days(days) == (i64::from(y), m, d)).then_some(days * DAY)
}

impl FromStr for SnapshotDate {
    type Err = String;

    fn from_str(s: &str) -> Result<Self, Self::Err> {
        let err = || format!("fecha inválida `{s}`: se espera AAAA-MM-DD o AAAA-MM-DDTHH:MM:SSZ");
        let s2 = s.trim();
        if let Some((day, time)) = s2.split_once('T') {
            let time = time.strip_suffix('Z').ok_or_else(err)?;
            let mut it = time.split(':');
            let (h, mi, se) = (
                it.next().and_then(|v| parse_num(v, 2)).ok_or_else(err)?,
                it.next().and_then(|v| parse_num(v, 2)).ok_or_else(err)?,
                it.next().and_then(|v| parse_num(v, 2)).ok_or_else(err)?,
            );
            if it.next().is_some() || h > 23 || mi > 59 || se > 59 {
                return Err(err());
            }
            let d = parse_day(day).ok_or_else(err)?;
            Ok(Self::Instant(
                d + i64::from(h) * 3600 + i64::from(mi) * 60 + i64::from(se),
            ))
        } else {
            parse_day(s2).map(Self::Day).ok_or_else(err)
        }
    }
}

/// Desfase legible: `3 días`, `1 día 2 h`, `21 h 30 min`, `45 s`.
pub struct Gap(pub i64);

impl fmt::Display for Gap {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        let a = self.0.unsigned_abs();
        let (d, h, m, s) = (a / 86_400, a / 3600 % 24, a / 60 % 60, a % 60);
        let mut parts = Vec::new();
        if d > 0 {
            parts.push(format!("{d} {}", if d == 1 { "día" } else { "días" }));
        }
        if h > 0 {
            parts.push(format!("{h} h"));
        }
        if m > 0 {
            parts.push(format!("{m} min"));
        }
        if s > 0 || parts.is_empty() {
            parts.push(format!("{s} s"));
        }
        write!(f, "{}", parts.join(" "))
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn civil_roundtrip() {
        for z in [-800_000, -1, 0, 1, 11_016, 20_430, 100_000] {
            let (y, m, d) = civil_from_days(z);
            assert_eq!(days_from_civil(y, m, d), z);
        }
        assert_eq!(sql_datetime(1_765_152_000), "2025-12-08 00:00:00");
    }

    #[test]
    fn gap_text() {
        assert_eq!(Gap(3 * 86_400).to_string(), "3 días");
        assert_eq!(Gap(-86_400 - 7200).to_string(), "1 día 2 h");
        assert_eq!(Gap(77_400).to_string(), "21 h 30 min");
        assert_eq!(Gap(0).to_string(), "0 s");
    }
}
