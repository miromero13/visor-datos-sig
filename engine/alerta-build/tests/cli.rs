//! Interfaz de línea de comandos: salidas, manifiesto y comparación con la fecha de
//! OSRM (P7, V42).

mod common;

use std::path::Path;
use std::process::{Command, Output};

use alerta_core::Graph;
use common::{Osm, TempDir, deg};
use serde_json::{Value, json};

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
    // Por defecto, el área metropolitana (S33).
    assert_eq!(m["bbox"]["south"], -18.2715);
    assert_eq!(m["bbox"]["west"], -63.5272);
    assert_eq!(m["bbox"]["north"], -17.0356);
    assert_eq!(m["bbox"]["east"], -62.7486);
    assert_eq!(m["osrm"], Value::Null);
    assert!(String::from_utf8_lossy(&o.stdout).contains("nodos=4"));
}

#[test]
fn places_extracts_named_nodes_from_the_graph_pbf_without_changing_graph_outputs() {
    for plain_nodes in [false, true] {
        let dir = TempDir::new("cli-places");
        let mut osm = Osm {
            plain_nodes,
            ..Osm::new(TS)
        };
        let inside = deg(-17.79, -63.18);
        osm.node(
            40,
            deg(-17.78, -63.179),
            &[("place", "suburb"), ("name", "Piraí")],
        )
            .node(
                10,
                deg(-17.80, -63.18),
                &[
                    ("place", "neighbourhood"),
                    ("name", " Piraí · Ñandú o\u{301} "),
                    ("name:es", "Otro nombre"),
                ],
            )
            .node(20, inside, &[("place", "quarter"), ("name", "Piraí")])
            .node(
                50,
                inside,
                &[
                    ("place", "suburb"),
                    ("name:es", "Traducción"),
                    ("alt_name", "Alias"),
                    ("official_name", "Oficial"),
                ],
            )
            .node(60, inside, &[("place", "quarter"), ("name", " \t ")])
            .node(65, inside, &[("place", "quarter"), ("name", "")])
            .node(70, inside, &[("place", "city"), ("name", "Ciudad")])
            .node(80, deg(-17.77, -63.18), &[("place", "suburb"), ("name", "Fuera")])
            .node(90, inside, &[("name", "Sin clase")]);
        osm.way(100, &[10, 20], &[("highway", "residential"), ("name", "Calle")])
            .way(200, &[10, 20, 40, 10], &[("place", "quarter"), ("name", "Polígono")])
            .relation(
                300,
                &[(1, 200, "outer")],
                &[("type", "multipolygon"), ("place", "suburb"), ("name", "Relación")],
            );
        let input = osm.write(dir.path(), "in.osm.pbf");
        let graph = dir.path().join("g.bin");
        let manifest = dir.path().join("g.bin.manifest.json");
        let places = dir.path().join("g.bin.places.geojson");
        let args = [
            "--input", s(&input), "--output", s(&graph), "--bbox", "-17.80,-63.19,-17.78,-63.17",
        ];

        let without = alerta_build(&args);
        assert_eq!(without.status.code(), Some(0), "{}", stderr(&without));
        assert_eq!(without.stderr, b"");
        assert!(!places.exists());
        let graph_bytes = std::fs::read(&graph).unwrap();
        let graph_sha = alerta_build::hex(&alerta_build::sha256_bytes(&graph_bytes));
        let summary = format!(
            "alerta-build: nodos=2 aristas=2 tramos=1 servicios=0 drenaje=0 bytes={} sha256={graph_sha} instantánea=2025-12-08T00:00:00Z",
            graph_bytes.len()
        );
        assert_summary(&without, &summary);
        let manifest_without = graph_manifest_without_elapsed(&manifest);

        let with_args = [&args[..], &["--places"]].concat();
        let with = alerta_build(&with_args);
        assert_eq!(with.status.code(), Some(0), "{}", stderr(&with));
        assert_eq!(with.stderr, without.stderr);
        assert_summary(&with, &summary);
        assert_eq!(std::fs::read(&graph).unwrap(), graph_bytes);
        assert_eq!(graph_manifest_without_elapsed(&manifest), manifest_without);
        let pbf_sha = alerta_build::hex(&alerta_build::sha256_file(&input).unwrap());
        assert_eq!(manifest_without["source"]["sha256"], pbf_sha);
        assert_eq!(
            alerta_build::hex(&Graph::from_bytes(&graph_bytes).unwrap().meta().source_sha256),
            pbf_sha
        );
        let places_bytes = std::fs::read(&places).unwrap();
        let actual: Value = serde_json::from_slice(&places_bytes).unwrap();
        let feature = |id, class, name, lon, lat| json!({
            "type": "Feature",
            "geometry": { "type": "Point", "coordinates": [lon, lat] },
            "properties": { "osmTipo": "N", "osmId": id, "place": class, "nombre": name }
        });
        assert_eq!(actual, json!({
            "type": "FeatureCollection",
            "formatVersion": 1,
            "sha256Pbf": pbf_sha,
            "fuente": "© colaboradores de OpenStreetMap (ODbL)",
            "fechaFuente": "2025-12-08T00:00:00Z",
            "origenFechaFuente": "pbf-header",
            "bbox": [-63.19, -17.80, -63.17, -17.78],
            "conteo": { "suburb": 1, "neighbourhood": 1, "quarter": 1 },
            "features": [
                feature(10, "neighbourhood", " Piraí · Ñandú o\u{301} ", -63.18, -17.80),
                feature(20, "quarter", "Piraí", -63.18, -17.79),
                feature(40, "suburb", "Piraí", -63.179, -17.78)
            ]
        }));
        let repeat = alerta_build(&with_args);
        assert_eq!(repeat.status.code(), Some(0), "{}", stderr(&repeat));
        assert_eq!(repeat.stderr, b"");
        assert_summary(&repeat, &summary);
        assert_eq!(std::fs::read(&places).unwrap(), places_bytes);
    }
}

#[test]
fn places_writes_an_explicit_empty_collection_with_fallback_snapshot() {
    let dir = TempDir::new("cli-places-empty");
    let input = fixture(dir.path(), None);
    let graph = dir.path().join("g.bin");
    let places = dir.path().join("g.bin.places.geojson");
    let o = alerta_build(&[
        "--input",
        s(&input),
        "--output",
        s(&graph),
        "--places",
        "--snapshot-date",
        "2025-12-08",
    ]);
    assert_eq!(o.status.code(), Some(0), "{}", stderr(&o));
    assert_eq!(o.stderr, b"");
    let bytes = std::fs::read(&graph).unwrap();
    let sha = alerta_build::hex(&alerta_build::sha256_bytes(&bytes));
    assert_summary(&o, &format!(
        "alerta-build: nodos=4 aristas=5 tramos=3 servicios=1 drenaje=1 bytes={} sha256={sha} instantánea=2025-12-08T00:00:00Z",
        bytes.len()
    ));
    let actual: Value = serde_json::from_slice(&std::fs::read(&places).unwrap()).unwrap();
    assert_eq!(actual, json!({
        "type": "FeatureCollection",
        "formatVersion": 1,
        "sha256Pbf": alerta_build::hex(&alerta_build::sha256_file(&input).unwrap()),
        "fuente": "© colaboradores de OpenStreetMap (ODbL)",
        "fechaFuente": "2025-12-08T00:00:00Z",
        "origenFechaFuente": "option",
        "bbox": [-63.5272, -18.2715, -62.7486, -17.0356],
        "conteo": { "suburb": 0, "neighbourhood": 0, "quarter": 0 },
        "features": []
    }));
}

#[test]
fn places_never_writes_on_snapshot_mismatch_or_manifest_collision() {
    let dir = TempDir::new("cli-places-rejected");
    let input = fixture(dir.path(), Some(TS));
    let graph = dir.path().join("g.bin");
    let manifest = dir.path().join("g.bin.manifest.json");
    let places = dir.path().join("g.bin.places.geojson");
    for path in [&graph, &manifest, &places] {
        std::fs::write(path, b"previo").unwrap();
    }
    let base = ["--input", s(&input), "--output", s(&graph), "--places"];
    let mismatch = alerta_build(&[&base[..], &["--osrm-snapshot", "2025-12-05"]].concat());
    assert_eq!(mismatch.status.code(), Some(3), "{}", stderr(&mismatch));
    assert_eq!(mismatch.stdout, b"");
    assert_eq!(stderr(&mismatch), concat!(
        "alerta-build: la instantánea OSM del grafo (2025-12-08T00:00:00Z) no coincide con la de OSRM (2025-12-05): el grafo es 3 días posterior (P7, V42).\n",
        "alerta-build: no se publica el archivo de grafo. Reimportar con el extracto del mismo día que OSRM o repetir con --allow-mismatch para publicar igual.\n"
    ));
    let nested = dir.path().join("nested");
    std::fs::create_dir(&nested).unwrap();
    let alias = nested.join("../g.bin.places.geojson");
    let collision = alerta_build(&[&base[..], &["--manifest", s(&alias)]].concat());
    assert_eq!(collision.status.code(), Some(1), "{}", stderr(&collision));
    assert_eq!(collision.stdout, b"");
    assert_eq!(
        stderr(&collision),
        "alerta-build: error: --places no puede sobrescribir la entrada, el grafo ni el manifiesto\n"
    );
    for path in [&graph, &manifest, &places] {
        assert_eq!(std::fs::read(path).unwrap(), b"previo");
    }
}

fn graph_manifest_without_elapsed(path: &Path) -> Value {
    let mut value: Value = serde_json::from_slice(&std::fs::read(path).unwrap()).unwrap();
    assert!(value.as_object_mut().unwrap().remove("elapsedSeconds").is_some_and(|v| v.is_number()));
    value
}

fn assert_summary(output: &Output, summary: &str) {
    let stdout = std::str::from_utf8(&output.stdout).unwrap();
    let elapsed = stdout
        .strip_prefix(&format!("{summary} ("))
        .unwrap()
        .strip_suffix(" s)\n")
        .unwrap();
    let (seconds, tenths) = elapsed.split_once('.').unwrap();
    assert!(seconds.parse::<u64>().is_ok());
    assert_eq!(tenths.len(), 1);
    assert!(tenths.as_bytes()[0].is_ascii_digit());
}

/// S33: sin `--bbox`, el grafo cubre el área metropolitana (Santa Cruz de la Sierra,
/// Warnes, Cotoca, La Guardia y Porongo), no solo el centro. El origen que quedaba
/// `FueraDeRed` (L167, −17,875633, −63,163750) y una calle de Warnes entran; una vía
/// al norte del rectángulo queda fuera.
#[test]
fn default_bbox_covers_the_metropolitan_area() {
    let dir = TempDir::new("cli-metro");
    let mut o = Osm::new(TS);
    o.node(1, deg(-17.875633, -63.163750), &[])
        .node(2, deg(-17.8760, -63.1630), &[])
        .node(3, deg(-17.4500, -63.1700), &[])
        .node(4, deg(-17.4510, -63.1700), &[])
        .node(5, deg(-18.2715, -63.5272), &[])
        .node(6, deg(-18.2700, -63.5260), &[])
        .node(7, deg(-17.0300, -63.1800), &[])
        .node(8, deg(-17.0290, -63.1800), &[]);
    o.way(10, &[1, 2], &[("highway", "residential")])
        .way(20, &[3, 4], &[("highway", "primary")])
        .way(30, &[5, 6], &[("highway", "tertiary")])
        .way(40, &[7, 8], &[("highway", "residential")]);
    let input = o.write(dir.path(), "metro.osm.pbf");
    let out = dir.path().join("metro.graph");
    let o = alerta_build(&["--input", s(&input), "--output", s(&out)]);
    assert_eq!(o.status.code(), Some(0), "{}", stderr(&o));
    let m: Value = serde_json::from_slice(
        &std::fs::read(dir.path().join("metro.graph.manifest.json")).unwrap(),
    )
    .unwrap();
    assert_eq!(
        m["bbox"],
        json!({ "south": -18.2715, "west": -63.5272, "north": -17.0356, "east": -62.7486 })
    );
    // Vías 10 (sur de la ciudad), 20 (Warnes) y 30 (esquina suroeste, borde incluido).
    assert_eq!(m["counts"]["drivableWays"], 3);
    assert_eq!(m["counts"]["segments"], 3);
    let g = Graph::from_bytes(&std::fs::read(&out).unwrap()).unwrap();
    for id in [1, 2, 3, 4, 5, 6] {
        assert!(g.node_index(id).is_some(), "nodo {id} dentro del área");
    }
    assert!(g.node_index(7).is_none(), "nodo 7 al norte del área");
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
