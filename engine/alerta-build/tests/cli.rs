//! Interfaz de línea de comandos: salidas, manifiesto y comparación con la fecha de
//! OSRM (P7, V42).

mod common;

use std::path::Path;
use std::process::{Command, Output};

use alerta_core::Graph;
use common::{Osm, TempDir, deg};
use serde_json::Value;

const TS: i64 = 1_765_152_000; // 2025-12-08T00:00:00Z
const DB_ENV: &str = "ALERTA_BUILD_SQLSERVER";

fn fixture(dir: &Path, timestamp: Option<i64>) -> std::path::PathBuf {
    let mut o = Osm {
        timestamp,
        ..Osm::default()
    };
    o.node(1, deg(-17.79, -63.18), &[])
        .node(2, deg(-17.79, -63.179), &[])
        .node(3, deg(-17.79, -63.178), &[])
        .node(4, deg(-17.791, -63.179), &[])
        .node(5, deg(-17.789, -63.179), &[("amenity", "police")]);
    o.way(100, &[1, 2, 3], &[("highway", "residential")])
        .way(200, &[4, 2], &[("highway", "primary"), ("oneway", "yes")])
        .way(300, &[1, 3], &[("waterway", "ditch")]);
    o.write(dir, "in.osm.pbf")
}

fn alerta_build(args: &[&str]) -> Output {
    Command::new(env!("CARGO_BIN_EXE_alerta-build"))
        .args(args)
        .env_remove(DB_ENV)
        .output()
        .expect("ejecutar alerta-build")
}

fn s(p: &Path) -> &str {
    p.to_str().unwrap()
}

fn stderr(o: &Output) -> String {
    String::from_utf8_lossy(&o.stderr).into_owned()
}

#[test]
fn writes_graph_and_manifest() {
    let dir = TempDir::new("cli-ok");
    let input = fixture(dir.path(), Some(TS));
    let out = dir.path().join("sc.graph");
    let o = alerta_build(&["--input", s(&input), "--output", s(&out)]);
    assert_eq!(o.status.code(), Some(0), "{}", stderr(&o));
    let bytes = std::fs::read(&out).unwrap();
    let g = Graph::from_bytes(&bytes).unwrap();
    assert_eq!(g.meta().osm_snapshot_unix, TS);
    assert_eq!(
        g.meta().source_sha256,
        alerta_build::sha256_file(&input).unwrap()
    );
    let manifest_path = dir.path().join("sc.graph.manifest.json");
    let m: Value = serde_json::from_slice(&std::fs::read(&manifest_path).unwrap()).unwrap();
    assert_eq!(m["formatVersion"], 1);
    assert_eq!(m["engineVersion"], alerta_core::ENGINE_VERSION);
    assert_eq!(m["graph"]["bytes"], bytes.len() as u64);
    assert_eq!(
        m["graph"]["sha256"],
        alerta_build::hex(&alerta_build::sha256_bytes(&bytes))
    );
    assert_eq!(m["graph"]["nodes"], 4);
    assert_eq!(m["graph"]["edges"], 5);
    assert_eq!(m["counts"]["segments"], 3);
    assert_eq!(m["counts"]["drivableWays"], 2);
    assert_eq!(m["counts"]["services"], 1);
    assert_eq!(m["counts"]["drains"], 1);
    assert_eq!(m["source"]["snapshotUnix"], TS);
    assert_eq!(m["source"]["snapshotUtc"], "2025-12-08T00:00:00Z");
    assert_eq!(m["source"]["snapshotOrigin"], "pbf-header");
    assert_eq!(
        m["source"]["sha256"],
        alerta_build::hex(&alerta_build::sha256_file(&input).unwrap())
    );
    assert_eq!(m["bbox"]["south"], -17.86);
    assert_eq!(m["bbox"]["east"], -63.1);
    assert_eq!(m["osrm"], Value::Null);
    assert!(String::from_utf8_lossy(&o.stdout).contains("nodos=4"));
}

#[test]
fn custom_manifest_path_bbox_and_speeds() {
    let dir = TempDir::new("cli-opts");
    let input = fixture(dir.path(), Some(TS));
    let out = dir.path().join("g.bin");
    let man = dir.path().join("m.json");
    let o = alerta_build(&[
        "--input",
        s(&input),
        "--output",
        s(&out),
        "--manifest",
        s(&man),
        "--bbox",
        "-17.80,-63.1795,-17.78,-63.17",
        "--speed",
        "residential=50",
    ]);
    assert_eq!(o.status.code(), Some(0), "{}", stderr(&o));
    let m: Value = serde_json::from_slice(&std::fs::read(&man).unwrap()).unwrap();
    // Solo quedan los nodos 2, 3 y 4: tramos 2–3 y 4→2.
    assert_eq!(m["counts"]["segments"], 2);
    assert_eq!(m["bbox"]["west"], -63.1795);
    let g = Graph::from_bytes(&std::fs::read(&out).unwrap()).unwrap();
    let e = g.out_edges(g.node_index(2).unwrap()).start;
    assert_eq!(
        g.edge_cost_ms(e),
        alerta_core::units::travel_time_ms(g.edge_length_cm(e), 50).unwrap()
    );
}

#[test]
fn rejects_invalid_options() {
    let dir = TempDir::new("cli-bad");
    let input = fixture(dir.path(), Some(TS));
    let out = dir.path().join("g.bin");
    for extra in [
        &["--bbox", "-17.72,-63.24,-17.86,-63.10"][..],
        &["--speed", "residential=0"],
        &["--speed", "residential"],
        &["--osrm-snapshot", "08/12/2025"],
    ] {
        let mut args = vec!["--input", s(&input), "--output", s(&out)];
        args.extend_from_slice(extra);
        let o = alerta_build(&args);
        assert_eq!(o.status.code(), Some(2), "{extra:?}: {}", stderr(&o));
        assert!(!out.exists());
    }
}

#[test]
fn osrm_snapshot_mismatch_blocks_publication() {
    let dir = TempDir::new("cli-p7");
    let input = fixture(dir.path(), Some(TS));
    let out = dir.path().join("g.bin");
    let o = alerta_build(&[
        "--input",
        s(&input),
        "--output",
        s(&out),
        "--osrm-snapshot",
        "2025-12-05",
    ]);
    assert_eq!(o.status.code(), Some(3), "{}", stderr(&o));
    let err = stderr(&o);
    assert!(
        err.contains("2025-12-08T00:00:00Z") && err.contains("2025-12-05"),
        "{err}"
    );
    assert!(err.contains("3 días"), "{err}");
    assert!(err.contains("--allow-mismatch"), "{err}");
    assert!(!out.exists(), "no se publica el archivo de grafo");
    assert!(!dir.path().join("g.bin.manifest.json").exists());
}

#[test]
fn osrm_snapshot_same_day_or_same_instant_passes() {
    let dir = TempDir::new("cli-p7-ok");
    let input = fixture(dir.path(), Some(TS));
    for date in ["2025-12-08", "2025-12-08T00:00:00Z"] {
        let out = dir.path().join("g.bin");
        let o = alerta_build(&[
            "--input",
            s(&input),
            "--output",
            s(&out),
            "--osrm-snapshot",
            date,
        ]);
        assert_eq!(o.status.code(), Some(0), "{date}: {}", stderr(&o));
        let m: Value =
            serde_json::from_slice(&std::fs::read(dir.path().join("g.bin.manifest.json")).unwrap())
                .unwrap();
        assert_eq!(m["osrm"]["snapshot"], date);
        assert_eq!(m["osrm"]["match"], true);
        assert_eq!(m["osrm"]["gapSeconds"], 0);
    }
    // Instante distinto el mismo día: con hora explícita se compara el instante.
    let out = dir.path().join("h.bin");
    let o = alerta_build(&[
        "--input",
        s(&input),
        "--output",
        s(&out),
        "--osrm-snapshot",
        "2025-12-08T21:30:00Z",
    ]);
    assert_eq!(o.status.code(), Some(3), "{}", stderr(&o));
    assert!(stderr(&o).contains("21 h 30 min"), "{}", stderr(&o));
}

#[test]
fn allow_mismatch_publishes_and_records_gap() {
    let dir = TempDir::new("cli-p7-allow");
    let input = fixture(dir.path(), Some(TS));
    let out = dir.path().join("g.bin");
    let o = alerta_build(&[
        "--input",
        s(&input),
        "--output",
        s(&out),
        "--osrm-snapshot",
        "2025-12-10",
        "--allow-mismatch",
    ]);
    assert_eq!(o.status.code(), Some(0), "{}", stderr(&o));
    assert!(stderr(&o).contains("2 días"), "{}", stderr(&o));
    let m: Value =
        serde_json::from_slice(&std::fs::read(dir.path().join("g.bin.manifest.json")).unwrap())
            .unwrap();
    assert_eq!(m["osrm"]["match"], false);
    assert_eq!(m["osrm"]["gapSeconds"], -2 * 86_400);
    assert_eq!(m["osrm"]["allowMismatch"], true);
}

#[test]
fn missing_header_timestamp_needs_snapshot_date() {
    let dir = TempDir::new("cli-nots");
    let input = fixture(dir.path(), None);
    let out = dir.path().join("g.bin");
    let o = alerta_build(&["--input", s(&input), "--output", s(&out)]);
    assert_eq!(o.status.code(), Some(1));
    assert!(stderr(&o).contains("--snapshot-date"), "{}", stderr(&o));
    assert!(!out.exists());
    let o = alerta_build(&[
        "--input",
        s(&input),
        "--output",
        s(&out),
        "--snapshot-date",
        "2025-12-07T21:20:00Z",
    ]);
    assert_eq!(o.status.code(), Some(0), "{}", stderr(&o));
    let g = Graph::from_bytes(&std::fs::read(&out).unwrap()).unwrap();
    assert_eq!(g.meta().osm_snapshot_unix, TS - 9_600);
    let m: Value =
        serde_json::from_slice(&std::fs::read(dir.path().join("g.bin.manifest.json")).unwrap())
            .unwrap();
    assert_eq!(m["source"]["snapshotOrigin"], "option");
}

#[test]
fn load_db_requires_connection_env_var() {
    let dir = TempDir::new("cli-db");
    let input = fixture(dir.path(), Some(TS));
    let out = dir.path().join("g.bin");
    let o = alerta_build(&["--input", s(&input), "--output", s(&out), "--load-db"]);
    assert_eq!(o.status.code(), Some(1));
    assert!(stderr(&o).contains(DB_ENV), "{}", stderr(&o));
    assert!(!out.exists(), "se valida antes de escribir");
}

#[test]
fn missing_input_fails() {
    let dir = TempDir::new("cli-missing");
    let out = dir.path().join("g.bin");
    let o = alerta_build(&[
        "--input",
        s(&dir.path().join("no.osm.pbf")),
        "--output",
        s(&out),
    ]);
    assert_eq!(o.status.code(), Some(1));
    assert!(!out.exists());
}

#[test]
fn date_helpers() {
    use alerta_build::time::{SnapshotDate, format_unix};
    assert_eq!(format_unix(TS), "2025-12-08T00:00:00Z");
    assert_eq!(format_unix(0), "1970-01-01T00:00:00Z");
    assert_eq!(format_unix(951_782_400), "2000-02-29T00:00:00Z");
    assert_eq!(
        "2025-12-08".parse::<SnapshotDate>().unwrap(),
        SnapshotDate::Day(TS)
    );
    assert_eq!(
        "2025-12-07T21:20:00Z".parse::<SnapshotDate>().unwrap(),
        SnapshotDate::Instant(TS - 9_600)
    );
    for bad in [
        "2025-13-01",
        "2025-02-30",
        "2025-12-08T25:00:00Z",
        "ayer",
        "",
    ] {
        assert!(bad.parse::<SnapshotDate>().is_err(), "{bad}");
    }
    // Comparación: con día se compara la fecha UTC; con hora, el instante.
    assert_eq!(SnapshotDate::Day(TS).gap_seconds(TS + 86_399), 0);
    assert_eq!(SnapshotDate::Day(TS).gap_seconds(TS + 86_400), 86_400);
    assert_eq!(SnapshotDate::Instant(TS).gap_seconds(TS + 60), 60);
}
