//! Integración con SQL Server: ejecuta `ScriptDatabase/11_Red_Vial.sql` (dos veces,
//! idempotente) y carga un `.osm.pbf` sintético con `alerta-build --load-db` (dos
//! veces, con un archivo distinto la segunda).
//!
//! Necesita `ALERTA_TEST_SQLSERVER` con una cadena ADO.NET hacia un servidor de
//! prueba (CI usa el contenedor `mcr.microsoft.com/mssql/server`). Sin la variable la
//! prueba no hace nada, salvo que `ALERTA_TEST_SQLSERVER_REQUIRED=1` exija correrla.

mod common;

use std::process::Command;

use alerta_build::db::{CONNECTION_ENV, run_script, scalar_i64};
use common::{Osm, TempDir, deg};

const TS: i64 = 1_765_152_000;

fn conn_master() -> Option<String> {
    match std::env::var("ALERTA_TEST_SQLSERVER") {
        Ok(v) if !v.trim().is_empty() => Some(v),
        _ => {
            assert!(
                std::env::var("ALERTA_TEST_SQLSERVER_REQUIRED").as_deref() != Ok("1"),
                "ALERTA_TEST_SQLSERVER no está definida y la prueba es obligatoria"
            );
            eprintln!("ALERTA_TEST_SQLSERVER no está definida: se omite la integración");
            None
        }
    }
}

fn fixture(osm_extra_way: bool) -> Osm {
    let mut o = Osm::new(TS);
    o.node(1, deg(-17.79, -63.18), &[])
        .node(2, deg(-17.79, -63.179), &[])
        .node(3, deg(-17.79, -63.178), &[])
        .node(4, deg(-17.791, -63.179), &[])
        .node(
            5,
            deg(-17.789, -63.179),
            &[("amenity", "police"), ("name", "EPI 1")],
        )
        // Dos nodos en el mismo lugar: tramo de longitud cero.
        .node(6, deg(-17.792, -63.179), &[])
        .node(7, deg(-17.792, -63.179), &[]);
    o.way(
        100,
        &[1, 2, 3],
        &[("highway", "residential"), ("name", "Calle Ñandú")],
    )
    .way(
        200,
        &[4, 2],
        &[("highway", "primary"), ("oneway", "yes"), ("bridge", "yes")],
    )
    .way(300, &[1, 3], &[("waterway", "ditch")])
    .way(400, &[6, 7], &[("highway", "service")]);
    if osm_extra_way {
        o.way(500, &[6, 4], &[("highway", "service")]);
    }
    o
}

fn count(conn: &str, sql: &str) -> i64 {
    scalar_i64(conn, sql).unwrap().unwrap_or(-1)
}

#[test]
fn scripts_and_load_are_idempotent() {
    let Some(master) = conn_master() else {
        return;
    };
    run_script(
        &master,
        "IF DB_ID(N'VisorDatosSIG') IS NULL CREATE DATABASE VisorDatosSIG;",
    )
    .unwrap();
    let script_path = concat!(
        env!("CARGO_MANIFEST_DIR"),
        "/../../ScriptDatabase/11_Red_Vial.sql"
    );
    let script = std::fs::read_to_string(script_path).unwrap();
    run_script(&master, &script).expect("primera ejecución del script 11");
    run_script(&master, &script).expect("segunda ejecución del script 11 (idempotente)");
    let db = format!("{};Database=VisorDatosSIG", master.trim_end_matches(';'));
    assert_eq!(
        count(&db, "SELECT COUNT(*) FROM dbo.ZonasValidacionCampo"),
        1
    );
    assert_eq!(count(&db, "SELECT COUNT(*) FROM dbo.AreaCobertura"), 1);

    let dir = TempDir::new("sql");
    let run = |osm: &Osm, name: &str| {
        let input = osm.write(dir.path(), name);
        let out = dir.path().join(format!("{name}.graph"));
        let o = Command::new(env!("CARGO_BIN_EXE_alerta-build"))
            .args([
                "--input",
                input.to_str().unwrap(),
                "--output",
                out.to_str().unwrap(),
            ])
            .args(["--load-db", "--osrm-snapshot", "2025-12-08"])
            .env(CONNECTION_ENV, &db)
            .output()
            .unwrap();
        assert_eq!(
            o.status.code(),
            Some(0),
            "{}",
            String::from_utf8_lossy(&o.stderr)
        );
    };
    run(&fixture(false), "a.osm.pbf");
    run(&fixture(false), "a.osm.pbf");
    assert_eq!(count(&db, "SELECT COUNT(*) FROM dbo.RedVialNodos"), 6);
    assert_eq!(count(&db, "SELECT COUNT(*) FROM dbo.RedVialTramos"), 4);
    assert_eq!(count(&db, "SELECT COUNT(*) FROM dbo.Servicios"), 1);
    assert_eq!(count(&db, "SELECT COUNT(*) FROM dbo.RedDrenaje"), 1);
    assert_eq!(
        count(
            &db,
            "SELECT COUNT(*) FROM dbo.InstantaneasOsm WHERE UsadoPor = 'Grafo'"
        ),
        1,
        "la misma suma reutiliza la instantánea"
    );
    assert_eq!(
        count(
            &db,
            "SELECT COUNT(*) FROM dbo.InstantaneasOsm WHERE UsadoPor = 'OSRM'"
        ),
        1
    );
    assert_eq!(count(&db, "SELECT COUNT(*) FROM dbo.ArchivosGrafo"), 1);
    assert_eq!(
        count(
            &db,
            "SELECT CAST(LongitudM * 100 AS BIGINT) FROM dbo.RedVialTramos WHERE IdTramo = 1000000"
        ),
        {
            let g = alerta_core::units::polyline_length_cm(&[
                alerta_core::Coord::new(deg(-17.79, -63.18).0, deg(-17.79, -63.18).1),
                alerta_core::Coord::new(deg(-17.79, -63.179).0, deg(-17.79, -63.179).1),
            ])
            .unwrap();
            i64::from(g)
        }
    );
    assert_eq!(
        count(
            &db,
            "SELECT COUNT(*) FROM dbo.RedVialTramos WHERE IdTramo = 2000000 AND EsPuente = 1 \
             AND SentidoUnico = 1 AND IdNodoOrigen = 4 AND IdNodoDestino = 2"
        ),
        1
    );
    assert_eq!(
        count(
            &db,
            "SELECT COUNT(*) FROM dbo.RedVialTramos WHERE Nombre = N'Calle Ñandú' \
             AND Geom.STGeometryType() = 'LineString' AND Geom.STSrid = 4326"
        ),
        2
    );
    assert_eq!(
        count(
            &db,
            "SELECT COUNT(*) FROM dbo.RedVialTramos WHERE IdTramo = 4000000 AND Geom.STIsEmpty() = 1"
        ),
        1,
        "tramo de longitud cero"
    );

    // Otro extracto: nueva instantánea y nuevo archivo; solo el nuevo queda vigente.
    run(&fixture(true), "b.osm.pbf");
    assert_eq!(count(&db, "SELECT COUNT(*) FROM dbo.RedVialTramos"), 5);
    assert_eq!(count(&db, "SELECT COUNT(*) FROM dbo.ArchivosGrafo"), 2);
    assert_eq!(
        count(
            &db,
            "SELECT COUNT(*) FROM dbo.ArchivosGrafo WHERE Vigente = 1"
        ),
        1
    );
    assert_eq!(
        count(
            &db,
            "SELECT TOP (1) CAST(Vigente AS INT) FROM dbo.ArchivosGrafo ORDER BY IdArchivoGrafo DESC"
        ),
        1
    );
    assert_eq!(
        count(
            &db,
            "SELECT COUNT(*) FROM dbo.InstantaneasOsm WHERE UsadoPor = 'Grafo'"
        ),
        2
    );
}
