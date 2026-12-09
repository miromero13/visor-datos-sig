//! Integración con SQL Server: ejecuta `ScriptDatabase/11_Red_Vial.sql` y
//! `12_Ruteo.sql` (dos veces, idempotentes) y carga `.osm.pbf` sintéticos con
//! `alerta-build --load-db`: dos veces el mismo, otro extracto (carga versionada: la
//! instantánea anterior se conserva) y un tercero con tramos cambiados para probar el
//! re-mapeo de restricciones.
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

/// `variant`: 0 = base; 1 = agrega la vía 500; 2 = además la vía 200 termina en el
/// nodo 3, así que el nodo 2 deja de ser nodo y cambian los tramos 1000000 y 2000000.
fn fixture(variant: u8) -> Osm {
    let osm_extra_way = variant >= 1;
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
        if variant == 2 { &[4, 3] } else { &[4, 2] },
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
    let run = |osm: &Osm, name: &str| -> String {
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
        String::from_utf8_lossy(&o.stdout).into_owned()
    };
    run(&fixture(0), "a.osm.pbf");
    run(&fixture(0), "a.osm.pbf");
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
    // Carga versionada: los 4 tramos de la instantánea anterior se conservan.
    run(&fixture(1), "b.osm.pbf");
    assert_eq!(
        count(&db, "SELECT COUNT(*) FROM dbo.RedVialTramosVigentes"),
        5
    );
    assert_eq!(count(&db, "SELECT COUNT(*) FROM dbo.RedVialTramos"), 9);
    assert_eq!(count(&db, "SELECT COUNT(*) FROM dbo.RedVialNodos"), 6);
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

    // Restricciones (12_Ruteo.sql) sobre la instantánea vigente (b) y un extracto con
    // tramos cambiados (c): solo se re-mapea la activa cuyo tramo sigue igual.
    let script12 = std::fs::read_to_string(concat!(
        env!("CARGO_MANIFEST_DIR"),
        "/../../ScriptDatabase/12_Ruteo.sql"
    ))
    .unwrap();
    run_script(&master, &script12).expect("primera ejecución del script 12");
    run_script(&master, &script12).expect("segunda ejecución del script 12 (idempotente)");
    let snapshot_b = count(
        &db,
        "SELECT CAST(IdInstantanea AS BIGINT) FROM dbo.ArchivosGrafo WHERE Vigente = 1",
    );
    run_script(
        &db,
        &format!(
            "INSERT INTO dbo.RestriccionesTramo (IdInstantanea, IdTramo, Tipo, Factor, Desde, Hasta, Activa) VALUES \
             ({snapshot_b}, 4000000, 'Bloqueo', NULL, '2025-01-01', NULL, 1), \
             ({snapshot_b}, 1000000, 'Penalizacion', 3000, '2025-01-01', '2999-01-01', 1), \
             ({snapshot_b}, 4000000, 'Bloqueo', NULL, '2025-01-01', '2025-01-02', 1), \
             ({snapshot_b}, 5000000, 'Bloqueo', NULL, '2025-01-01', NULL, 0);"
        ),
    )
    .unwrap();
    let out = run(&fixture(2), "c.osm.pbf");
    assert!(
        out.contains(
            "restricciones re-mapeadas a la instantánea vigente: 1; sin re-mapear (tramo distinto, quedan sin aplicar): 1"
        ),
        "{out}"
    );
    let snapshot_c = count(
        &db,
        "SELECT CAST(IdInstantanea AS BIGINT) FROM dbo.ArchivosGrafo WHERE Vigente = 1",
    );
    assert_ne!(snapshot_b, snapshot_c);
    assert_eq!(
        count(
            &db,
            &format!(
                "SELECT COUNT(*) FROM dbo.RestriccionesTramo WHERE IdInstantanea = {snapshot_c} \
                 AND IdTramo = 4000000 AND Hasta IS NULL AND Activa = 1"
            )
        ),
        1,
        "la restricción activa sobre un tramo igual pasa a la nueva instantánea"
    );
    assert_eq!(
        count(
            &db,
            &format!(
                "SELECT COUNT(*) FROM dbo.RestriccionesTramo WHERE IdInstantanea = {snapshot_b}"
            )
        ),
        3,
        "el tramo cambiado, la vencida y la dada de baja quedan en la instantánea anterior"
    );
    assert_eq!(
        count(
            &db,
            &format!("SELECT COUNT(*) FROM dbo.RedVialTramos WHERE IdInstantanea = {snapshot_b}")
        ),
        5,
        "la instantánea anterior se conserva"
    );
    assert_eq!(
        count(
            &db,
            "SELECT COUNT(*) FROM dbo.RedVialTramosVigentes WHERE IdTramo = 1000000 AND IdNodoDestino = 3"
        ),
        1
    );

    // T25: ScriptDatabase/18_Analisis.sql agrega Servicios.Fuente/FechaFuente; la
    // importación del grafo las llena y `servicios --load-db` reemplaza solo
    // hospitales y bomberos.
    let script18 = std::fs::read_to_string(concat!(
        env!("CARGO_MANIFEST_DIR"),
        "/../../ScriptDatabase/18_Analisis.sql"
    ))
    .unwrap();
    run_script(&master, &script18).expect("primera ejecución del script 18");
    run_script(&master, &script18).expect("segunda ejecución del script 18 (idempotente)");
    run(&fixture(2), "c.osm.pbf");
    assert_eq!(
        count(
            &db,
            "SELECT COUNT(*) FROM dbo.Servicios WHERE Fuente = N'© colaboradores de OpenStreetMap (ODbL), Geofabrik c.osm.pbf' \
             AND FechaFuente = '2025-12-08T00:00:00'"
        ),
        1,
        "la importación del grafo llena la fuente y la fecha de los servicios"
    );
    let mut o = Osm::new(TS);
    o.node(1, deg(-17.79, -63.18), &[])
        .node(2, deg(-17.79, -63.179), &[])
        .node(
            3,
            deg(-17.7834, -63.1821),
            &[("amenity", "hospital"), ("name", "Hospital Ñ")],
        );
    o.way(100, &[1, 2], &[("highway", "residential")]);
    let input = o.write(dir.path(), "s.osm.pbf");
    let out = dir.path().join("servicios.geojson");
    for _ in 0..2 {
        let r = Command::new(env!("CARGO_BIN_EXE_alerta-build"))
            .args(["servicios", "--input", input.to_str().unwrap()])
            .args(["--output", out.to_str().unwrap(), "--load-db"])
            .env(CONNECTION_ENV, &db)
            .output()
            .unwrap();
        assert_eq!(
            r.status.code(),
            Some(0),
            "{}",
            String::from_utf8_lossy(&r.stderr)
        );
    }
    assert_eq!(
        count(
            &db,
            "SELECT COUNT(*) FROM dbo.Servicios WHERE Tipo = 'Hospital' AND OsmTipo = 'N' AND OsmId = 3 \
             AND Nombre = N'Hospital Ñ' AND FechaFuente = '2025-12-08T00:00:00' \
             AND Fuente = N'© colaboradores de OpenStreetMap (ODbL), Geofabrik s.osm.pbf'"
        ),
        1,
        "servicios --load-db es idempotente"
    );
    assert_eq!(
        count(
            &db,
            "SELECT COUNT(*) FROM dbo.Servicios WHERE Tipo = 'Policia'"
        ),
        1,
        "las comisarías de la importación del grafo no se tocan"
    );
}
