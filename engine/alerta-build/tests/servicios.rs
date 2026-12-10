//! Subcomando `alerta-build servicios` (T25, E9.1): hospitales y cuarteles de
//! bomberos reales de OpenStreetMap dentro del área, con la fecha de la instantánea.

mod common;

use std::path::Path;
use std::process::{Command, Output};

use common::{Osm, TempDir, deg};
use serde_json::Value;

const TS: i64 = 1_765_152_000; // 2025-12-08T00:00:00Z
const DB_VAR: &str = "ALERTA_BUILD_SQLSERVER";

/// Un hospital (nodo), un cuartel de bomberos (polígono cerrado), una clínica y una
/// comisaría (no son de la accesibilidad) y un hospital fuera del área.
fn fixture(dir: &Path, timestamp: Option<i64>) -> std::path::PathBuf {
    let mut o = Osm {
        timestamp,
        ..Osm::default()
    };
    o.node(1, deg(-17.79, -63.18), &[])
        .node(2, deg(-17.79, -63.179), &[])
        .node(
            3,
            deg(-17.7834, -63.1821),
            &[("amenity", "hospital"), ("name", "Hospital de Prueba")],
        )
        .node(4, deg(-17.789, -63.179), &[("amenity", "police")])
        .node(5, deg(-17.788, -63.179), &[("amenity", "clinic")])
        .node(6, deg(-16.9, -63.18), &[("amenity", "hospital")])
        .node(11, deg(-17.80, -63.17), &[])
        .node(12, deg(-17.80, -63.168), &[])
        .node(13, deg(-17.802, -63.168), &[])
        .node(14, deg(-17.802, -63.17), &[]);
    o.way(100, &[1, 2], &[("highway", "residential")]).way(
        200,
        &[11, 12, 13, 14, 11],
        &[("amenity", "fire_station"), ("name", "Bomberos Prueba")],
    );
    o.write(dir, "in.osm.pbf")
}

/// Corre el binario sin cadena de conexión (vacía = no definida).
fn alerta_build(args: &[&str]) -> Output {
    Command::new(env!("CARGO_BIN_EXE_alerta-build"))
        .args(args)
        .env(DB_VAR, "")
        .output()
        .expect("ejecutar alerta-build")
}

fn s(p: &Path) -> &str {
    p.to_str().unwrap()
}

#[test]
fn extracts_hospitals_and_fire_stations_with_snapshot_date() {
    let dir = TempDir::new("servicios-ok");
    let input = fixture(dir.path(), Some(TS));
    let out = dir.path().join("servicios.geojson");
    let o = alerta_build(&["servicios", "--input", s(&input), "--output", s(&out)]);
    assert_eq!(
        o.status.code(),
        Some(0),
        "{}",
        String::from_utf8_lossy(&o.stderr)
    );
    let stdout = String::from_utf8_lossy(&o.stdout);
    assert!(
        stdout.contains("servicios: Hospital=1 Bomberos=1"),
        "{stdout}"
    );
    assert!(
        stdout.contains("instantánea=2025-12-08T00:00:00Z"),
        "{stdout}"
    );

    let g: Value = serde_json::from_slice(&std::fs::read(&out).unwrap()).unwrap();
    assert_eq!(g["type"], "FeatureCollection");
    assert_eq!(g["fechaFuente"], "2025-12-08T00:00:00Z");
    assert_eq!(
        g["fuente"],
        "© colaboradores de OpenStreetMap (ODbL), Geofabrik in.osm.pbf"
    );
    assert_eq!(g["conteo"]["Hospital"], 1);
    assert_eq!(g["conteo"]["Bomberos"], 1);
    assert_eq!(
        g["sha256Pbf"],
        alerta_build::hex(&alerta_build::sha256_file(&input).unwrap())
    );
    let f = g["features"].as_array().unwrap();
    assert_eq!(f.len(), 2, "solo hospitales y bomberos dentro del área");
    assert_eq!(f[0]["properties"]["tipo"], "Hospital");
    assert_eq!(f[0]["properties"]["nombre"], "Hospital de Prueba");
    assert_eq!(f[0]["properties"]["osmTipo"], "N");
    assert_eq!(f[0]["properties"]["osmId"], 3);
    assert_eq!(f[0]["properties"]["fechaFuente"], "2025-12-08T00:00:00Z");
    assert_eq!(
        f[0]["geometry"],
        serde_json::json!({ "type": "Point", "coordinates": [-63.1821, -17.7834] })
    );
    // El polígono se reduce a su centroide.
    assert_eq!(f[1]["properties"]["tipo"], "Bomberos");
    assert_eq!(f[1]["properties"]["nombre"], "Bomberos Prueba");
    assert_eq!(f[1]["properties"]["osmTipo"], "W");
    assert_eq!(f[1]["properties"]["osmId"], 200);
    assert_eq!(
        f[1]["geometry"]["coordinates"],
        serde_json::json!([-63.169, -17.801])
    );
}

#[test]
fn needs_a_snapshot_date() {
    let dir = TempDir::new("servicios-sin-fecha");
    let input = fixture(dir.path(), None);
    let out = dir.path().join("servicios.geojson");
    let o = alerta_build(&["servicios", "--input", s(&input), "--output", s(&out)]);
    assert_eq!(o.status.code(), Some(1));
    assert!(
        String::from_utf8_lossy(&o.stderr).contains("--snapshot-date"),
        "{}",
        String::from_utf8_lossy(&o.stderr)
    );
    assert!(!out.exists(), "no escribe nada sin fecha");

    let o = alerta_build(&[
        "servicios",
        "--input",
        s(&input),
        "--output",
        s(&out),
        "--snapshot-date",
        "2025-12-08",
    ]);
    assert_eq!(o.status.code(), Some(0));
    let g: Value = serde_json::from_slice(&std::fs::read(&out).unwrap()).unwrap();
    assert_eq!(g["fechaFuente"], "2025-12-08T00:00:00Z");
}

#[test]
fn load_db_needs_the_connection_variable() {
    let dir = TempDir::new("servicios-sin-db");
    let input = fixture(dir.path(), Some(TS));
    let out = dir.path().join("servicios.geojson");
    let o = alerta_build(&[
        "servicios",
        "--input",
        s(&input),
        "--output",
        s(&out),
        "--load-db",
    ]);
    assert_eq!(o.status.code(), Some(1));
    assert!(String::from_utf8_lossy(&o.stderr).contains(DB_VAR));
    assert!(!out.exists());
}

#[test]
fn the_graph_command_is_unchanged() {
    let dir = TempDir::new("servicios-grafo");
    let input = fixture(dir.path(), Some(TS));
    let out = dir.path().join("sc.graph");
    let o = alerta_build(&["--input", s(&input), "--output", s(&out)]);
    assert_eq!(o.status.code(), Some(0));
    let o = alerta_build(&["--output", s(&out)]);
    assert_eq!(
        o.status.code(),
        Some(2),
        "falta --input: opciones inválidas"
    );
}
