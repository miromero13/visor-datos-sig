//! Carga en SQL Server con `tiberius` (TDS en Rust puro).
//!
//! Las tablas las crea `ScriptDatabase/11_Red_Vial.sql`. La carga corre en **una
//! transacción**: si algo falla, la base queda como estaba.
//!
//! 1. `InstantaneasOsm`: reutiliza la fila `Grafo` con la misma suma SHA-256 o crea
//!    una; si se informó la fecha de OSRM, registra también la fila `OSRM`.
//! 2. Reemplaza `RedVialTramos`, `RedVialNodos`, `Servicios` y `RedDrenaje` con el
//!    contenido del área (inserciones parametrizadas por lotes).
//! 3. `ArchivosGrafo`: registra el archivo (o reutiliza el de la misma suma) y lo deja
//!    como único `Vigente`.
//! 4. `AreaCobertura`: guarda el rectángulo usado.
//!
//! La cadena de conexión (formato ADO.NET) se lee solo de la variable de entorno
//! [`CONNECTION_ENV`]; nunca se escribe en el código ni en la línea de comandos.

use std::fmt;

use alerta_core::Coord;
use tiberius::{Client, Config, Query};
use tokio::net::TcpStream;
use tokio_util::compat::{Compat, TokioAsyncWriteCompatExt};

use crate::time::sql_datetime;
use crate::{BBox, Network};

/// Variable de entorno con la cadena de conexión ADO.NET.
pub const CONNECTION_ENV: &str = "ALERTA_BUILD_SQLSERVER";

/// Nombre del área de cobertura en `AreaCobertura`.
pub const COVERAGE_NAME: &str = "Santa Cruz metropolitana";

/// Opciones de sesión que exigen los índices espaciales y filtrados.
const SESSION_OPTIONS: &str = "SET XACT_ABORT ON; SET ANSI_NULLS ON; SET ANSI_PADDING ON; \
     SET ANSI_WARNINGS ON; SET ARITHABORT ON; SET CONCAT_NULL_YIELDS_NULL ON; \
     SET QUOTED_IDENTIFIER ON; SET NUMERIC_ROUNDABORT OFF;";

/// Máximo de parámetros por solicitud (SQL Server admite 2100).
const MAX_PARAMS: usize = 2000;
/// Máximo de filas en un `VALUES` (límite de SQL Server).
const MAX_ROWS: usize = 1000;

/// Cliente conectado.
pub type DbClient = Client<Compat<TcpStream>>;

/// Error de carga.
#[derive(Debug)]
pub struct DbError(pub String);

impl fmt::Display for DbError {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        write!(f, "SQL Server: {}", self.0)
    }
}

impl std::error::Error for DbError {}

impl From<tiberius::error::Error> for DbError {
    fn from(e: tiberius::error::Error) -> Self {
        Self(e.to_string())
    }
}

impl From<std::io::Error> for DbError {
    fn from(e: std::io::Error) -> Self {
        Self(e.to_string())
    }
}

/// Grados × 10⁷ → decimal exacto (`-631800000` → `-63.18`).
pub fn e7(v: i32) -> String {
    let sign = if v < 0 { "-" } else { "" };
    let a = v.unsigned_abs();
    let frac = format!("{:07}", a % 10_000_000);
    let frac = frac.trim_end_matches('0');
    if frac.is_empty() {
        format!("{sign}{}", a / 10_000_000)
    } else {
        format!("{sign}{}.{frac}", a / 10_000_000)
    }
}

/// Punto en WKT (x = longitud, y = latitud).
pub fn point_wkt(c: Coord) -> String {
    format!("POINT ({} {})", e7(c.lon_e7), e7(c.lat_e7))
}

/// Polilínea en WKT sin puntos consecutivos repetidos. Si no quedan dos puntos
/// distintos (tramo de longitud cero entre dos nodos en el mismo lugar), devuelve
/// `LINESTRING EMPTY`.
pub fn linestring_wkt(points: &[Coord]) -> String {
    let mut pts: Vec<Coord> = Vec::with_capacity(points.len());
    for p in points {
        if pts.last() != Some(p) {
            pts.push(*p);
        }
    }
    if pts.len() < 2 {
        return "LINESTRING EMPTY".to_owned();
    }
    let body: Vec<String> = pts
        .iter()
        .map(|c| format!("{} {}", e7(c.lon_e7), e7(c.lat_e7)))
        .collect();
    format!("LINESTRING ({})", body.join(", "))
}

/// Parte un script T-SQL en lotes por las líneas `GO` (igual que
/// `DatabaseScriptRunner` de la API).
pub fn split_batches(sql: &str) -> Vec<String> {
    let mut out = Vec::new();
    let mut cur: Vec<&str> = Vec::new();
    for line in sql.lines() {
        if line.trim().eq_ignore_ascii_case("GO") {
            let t = cur.join("\n").trim().to_owned();
            if !t.is_empty() {
                out.push(t);
            }
            cur.clear();
        } else {
            cur.push(line);
        }
    }
    let t = cur.join("\n").trim().to_owned();
    if !t.is_empty() {
        out.push(t);
    }
    out
}

/// Conecta con la cadena ADO.NET `conn`.
pub async fn connect(conn: &str) -> Result<DbClient, DbError> {
    let config = Config::from_ado_string(conn)?;
    let tcp = TcpStream::connect(config.get_addr()).await?;
    tcp.set_nodelay(true)?;
    let mut client = Client::connect(config, tcp.compat_write()).await?;
    client
        .simple_query(SESSION_OPTIONS)
        .await?
        .into_results()
        .await?;
    Ok(client)
}

fn runtime() -> Result<tokio::runtime::Runtime, DbError> {
    tokio::runtime::Builder::new_current_thread()
        .enable_all()
        .build()
        .map_err(DbError::from)
}

/// Ejecuta un script T-SQL partido en lotes `GO` (uso: pruebas e integración).
pub fn run_script(conn: &str, sql: &str) -> Result<(), DbError> {
    runtime()?.block_on(async {
        let mut c = connect(conn).await?;
        for (i, b) in split_batches(sql).iter().enumerate() {
            c.simple_query(b.as_str())
                .await
                .map_err(|e| DbError(format!("lote {}: {e}", i + 1)))?
                .into_results()
                .await
                .map_err(|e| DbError(format!("lote {}: {e}", i + 1)))?;
        }
        Ok(())
    })
}

/// Primera columna de la primera fila como `i64` (uso: pruebas e integración).
pub fn scalar_i64(conn: &str, sql: &str) -> Result<Option<i64>, DbError> {
    runtime()?.block_on(async {
        let mut c = connect(conn).await?;
        let row = c.simple_query(sql).await?.into_row().await?;
        Ok(row.and_then(|r| {
            r.try_get::<i64, _>(0)
                .ok()
                .flatten()
                .or_else(|| r.try_get::<i32, _>(0).ok().flatten().map(i64::from))
        }))
    })
}

/// Datos del archivo de grafo para `ArchivosGrafo`.
#[derive(Clone, Debug)]
pub struct GraphFileRecord {
    /// `Ruta`: ubicación del archivo servido por la API.
    pub route: String,
    /// `TamanoBytes`.
    pub bytes: u64,
    /// `Suma` (SHA-256 en hexadecimal).
    pub sha256_hex: String,
    /// `CantidadNodos`.
    pub nodes: u32,
    /// `CantidadAristas`.
    pub edges: u32,
    /// `VersionFormato`.
    pub format_version: u32,
    /// `VersionMotor`.
    pub engine_version: String,
}

/// Todo lo que se carga.
#[derive(Clone, Debug)]
pub struct LoadInput<'a> {
    /// Red importada.
    pub network: &'a Network,
    /// `InstantaneasOsm.Fuente`.
    pub source_name: String,
    /// SHA-256 del `.osm.pbf` en hexadecimal.
    pub source_sha256_hex: String,
    /// Fecha de la instantánea del grafo (segundos Unix).
    pub snapshot_unix: i64,
    /// Fecha de la instantánea de OSRM, si se informó.
    pub osrm_snapshot_unix: Option<i64>,
    /// Área de cobertura.
    pub bbox: BBox,
    /// Archivo de grafo.
    pub graph: GraphFileRecord,
}

/// Identificadores registrados.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct LoadResult {
    /// `InstantaneasOsm.IdInstantanea` del grafo.
    pub snapshot_id: i32,
    /// `ArchivosGrafo.IdArchivoGrafo` vigente.
    pub graph_file_id: i32,
}

/// Carga bloqueante (abre su propio runtime de `tokio`).
pub fn load(conn: &str, input: &LoadInput<'_>) -> Result<LoadResult, DbError> {
    runtime()?.block_on(async {
        let mut c = connect(conn).await?;
        load_with(&mut c, input).await
    })
}

async fn scalar_i32(c: &mut DbClient, q: Query<'_>) -> Result<Option<i32>, DbError> {
    let row = q.query(c).await?.into_row().await?;
    Ok(row.and_then(|r| r.try_get::<i32, _>(0).ok().flatten()))
}

/// Carga dentro de una transacción.
pub async fn load_with(c: &mut DbClient, input: &LoadInput<'_>) -> Result<LoadResult, DbError> {
    let missing = c
        .simple_query(
            "SELECT CASE WHEN OBJECT_ID(N'dbo.RedVialTramos', N'U') IS NULL \
             OR OBJECT_ID(N'dbo.ArchivosGrafo', N'U') IS NULL THEN 1 ELSE 0 END",
        )
        .await?
        .into_row()
        .await?
        .and_then(|r| r.get::<i32, _>(0))
        .unwrap_or(1);
    if missing == 1 {
        return Err(DbError(
            "faltan las tablas de la red vial: ejecutar ScriptDatabase/11_Red_Vial.sql".to_owned(),
        ));
    }
    c.simple_query("BEGIN TRANSACTION")
        .await?
        .into_results()
        .await?;
    match load_tx(c, input).await {
        Ok(r) => {
            c.simple_query("COMMIT TRANSACTION")
                .await?
                .into_results()
                .await?;
            Ok(r)
        }
        Err(e) => {
            // Con XACT_ABORT la transacción ya puede estar revertida.
            if let Ok(s) = c
                .simple_query("IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION")
                .await
            {
                let _ = s.into_results().await;
            }
            Err(e)
        }
    }
}

async fn load_tx(c: &mut DbClient, input: &LoadInput<'_>) -> Result<LoadResult, DbError> {
    let date = sql_datetime(input.snapshot_unix);
    let mut q = Query::new(
        "SELECT TOP (1) IdInstantanea FROM dbo.InstantaneasOsm \
         WHERE UsadoPor = 'Grafo' AND Suma = @P1 ORDER BY IdInstantanea DESC",
    );
    q.bind(input.source_sha256_hex.clone());
    let snapshot_id = match scalar_i32(c, q).await? {
        Some(id) => id,
        None => {
            let mut q = Query::new(
                "INSERT INTO dbo.InstantaneasOsm (Fuente, FechaExtracto, Suma, UsadoPor) \
                 OUTPUT INSERTED.IdInstantanea \
                 VALUES (@P1, CONVERT(datetime2(0), @P2, 120), @P3, 'Grafo')",
            );
            q.bind(input.source_name.clone());
            q.bind(date.clone());
            q.bind(input.source_sha256_hex.clone());
            scalar_i32(c, q)
                .await?
                .ok_or_else(|| DbError("no se obtuvo IdInstantanea".to_owned()))?
        }
    };
    if let Some(osrm) = input.osrm_snapshot_unix {
        let mut q = Query::new(
            "IF NOT EXISTS (SELECT 1 FROM dbo.InstantaneasOsm WHERE UsadoPor = 'OSRM' \
             AND FechaExtracto = CONVERT(datetime2(0), @P1, 120)) \
             INSERT INTO dbo.InstantaneasOsm (Fuente, FechaExtracto, Suma, UsadoPor) \
             VALUES (N'OSRM maps.devhooh.com (fecha informada a alerta-build)', \
             CONVERT(datetime2(0), @P1, 120), NULL, 'OSRM')",
        );
        q.bind(sql_datetime(osrm));
        q.execute(c).await?;
    }

    c.simple_query(
        "DELETE FROM dbo.RedVialTramos; DELETE FROM dbo.RedVialNodos; \
         DELETE FROM dbo.Servicios; DELETE FROM dbo.RedDrenaje;",
    )
    .await?
    .into_results()
    .await?;

    let n = input.network;
    insert_rows(
        c,
        "dbo.RedVialNodos (IdNodo, Geom)",
        "(@{}, geometry::STGeomFromText(@{}, 4326))",
        2,
        n.nodes.iter(),
        |q, node| {
            q.bind(node.id);
            q.bind(point_wkt(node.coord));
        },
    )
    .await?;
    insert_rows(
        c,
        "dbo.RedVialTramos (IdTramo, OsmWayId, IdNodoOrigen, IdNodoDestino, Clase, SentidoUnico, \
         Nombre, LongitudM, VelocidadKmh, EsPuente, EsTunel, Capa, IdInstantanea, Geom)",
        "(@{}, @{}, @{}, @{}, @{}, @{}, @{}, CAST(@{} / 100.0 AS DECIMAL(12, 2)), @{}, @{}, @{}, \
         @{}, @{}, geometry::STGeomFromText(@{}, 4326))",
        14,
        n.segments.iter(),
        |q, s| {
            q.bind(s.id);
            q.bind(s.way_id);
            q.bind(s.from);
            q.bind(s.to);
            q.bind(s.class.clone());
            q.bind(s.oneway);
            q.bind(s.name.clone());
            q.bind(i64::from(s.length_cm));
            q.bind(i32::try_from(s.speed_kmh).unwrap_or(i32::MAX));
            q.bind(s.bridge);
            q.bind(s.tunnel);
            q.bind(s.layer);
            q.bind(snapshot_id);
            q.bind(linestring_wkt(&s.geometry));
        },
    )
    .await?;
    insert_rows(
        c,
        "dbo.Servicios (OsmId, OsmTipo, Tipo, Nombre, Geom)",
        "(@{}, @{}, @{}, @{}, geometry::STGeomFromText(@{}, 4326))",
        5,
        n.services.iter(),
        |q, s| {
            q.bind(s.osm_id);
            q.bind(s.osm_type.letter());
            q.bind(s.kind.as_str());
            q.bind(s.name.clone());
            q.bind(point_wkt(s.coord));
        },
    )
    .await?;
    insert_rows(
        c,
        "dbo.RedDrenaje (IdDrenaje, OsmWayId, Tipo, Nombre, Geom)",
        "(@{}, @{}, @{}, @{}, geometry::STGeomFromText(@{}, 4326))",
        5,
        n.drains.iter(),
        |q, d| {
            q.bind(d.id);
            q.bind(d.way_id);
            q.bind(d.kind.as_str());
            q.bind(d.name.clone());
            q.bind(linestring_wkt(&d.geometry));
        },
    )
    .await?;

    let g = &input.graph;
    let mut q = Query::new(
        "SELECT TOP (1) IdArchivoGrafo FROM dbo.ArchivosGrafo WHERE Suma = @P1 \
         ORDER BY IdArchivoGrafo DESC",
    );
    q.bind(g.sha256_hex.clone());
    let graph_file_id = match scalar_i32(c, q).await? {
        Some(id) => {
            let mut q = Query::new(
                "UPDATE dbo.ArchivosGrafo SET Ruta = @P1, IdInstantanea = @P2 \
                 WHERE IdArchivoGrafo = @P3",
            );
            q.bind(g.route.clone());
            q.bind(snapshot_id);
            q.bind(id);
            q.execute(c).await?;
            id
        }
        None => {
            let mut q = Query::new(
                "INSERT INTO dbo.ArchivosGrafo (IdInstantanea, VersionFormato, VersionMotor, Ruta, \
                 TamanoBytes, Suma, CantidadNodos, CantidadAristas, Vigente) \
                 OUTPUT INSERTED.IdArchivoGrafo \
                 VALUES (@P1, @P2, @P3, @P4, @P5, @P6, @P7, @P8, 0)",
            );
            q.bind(snapshot_id);
            q.bind(i32::try_from(g.format_version).unwrap_or(i32::MAX));
            q.bind(g.engine_version.clone());
            q.bind(g.route.clone());
            q.bind(i64::try_from(g.bytes).unwrap_or(i64::MAX));
            q.bind(g.sha256_hex.clone());
            q.bind(i64::from(g.nodes));
            q.bind(i64::from(g.edges));
            scalar_i32(c, q)
                .await?
                .ok_or_else(|| DbError("no se obtuvo IdArchivoGrafo".to_owned()))?
        }
    };
    let mut q = Query::new(
        "UPDATE dbo.ArchivosGrafo SET Vigente = 0 WHERE Vigente = 1 AND IdArchivoGrafo <> @P1; \
         UPDATE dbo.ArchivosGrafo SET Vigente = 1 WHERE IdArchivoGrafo = @P1;",
    );
    q.bind(graph_file_id);
    q.execute(c).await?;

    let mut q = Query::new(
        "UPDATE dbo.AreaCobertura SET Geom = geometry::STGeomFromText(@P1, 4326) \
         WHERE Nombre = @P2; \
         IF @@ROWCOUNT = 0 INSERT INTO dbo.AreaCobertura (Nombre, Geom) \
         VALUES (@P2, geometry::STGeomFromText(@P1, 4326));",
    );
    q.bind(input.bbox.wkt());
    q.bind(COVERAGE_NAME);
    q.execute(c).await?;

    Ok(LoadResult {
        snapshot_id,
        graph_file_id,
    })
}

/// Inserta `rows` en lotes `INSERT INTO <table> VALUES (...), (...)`. `row_sql`
/// tiene `params` marcadores `@{}` que se numeran en orden.
async fn insert_rows<'r, T: 'r>(
    c: &mut DbClient,
    table: &str,
    row_sql: &str,
    params: usize,
    rows: impl Iterator<Item = &'r T>,
    bind: impl for<'q> Fn(&mut Query<'q>, &'r T),
) -> Result<(), DbError> {
    let per_batch = (MAX_PARAMS / params).clamp(1, MAX_ROWS);
    let rows: Vec<&T> = rows.collect();
    for chunk in rows.chunks(per_batch) {
        let mut sql = format!("INSERT INTO {table} VALUES ");
        let mut k = 0;
        for (i, _) in chunk.iter().enumerate() {
            if i > 0 {
                sql.push_str(", ");
            }
            let mut row = String::with_capacity(row_sql.len() + 4 * params);
            let mut parts = row_sql.split("@{}");
            row.push_str(parts.next().unwrap_or_default());
            for p in parts {
                k += 1;
                row.push_str(&format!("@P{k}"));
                row.push_str(p);
            }
            sql.push_str(&row);
        }
        let mut q = Query::new(sql);
        for r in chunk {
            bind(&mut q, r);
        }
        q.execute(c).await?;
    }
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn exact_decimal_coordinates() {
        assert_eq!(e7(-631_800_000), "-63.18");
        assert_eq!(e7(-177_834_123), "-17.7834123");
        assert_eq!(e7(5), "0.0000005");
        assert_eq!(e7(-5), "-0.0000005");
        assert_eq!(e7(0), "0");
        assert_eq!(e7(1_800_000_000), "180");
    }

    #[test]
    fn wkt_forms() {
        let a = Coord::new(-177_800_000, -631_800_000);
        let b = Coord::new(-177_810_000, -631_800_000);
        assert_eq!(point_wkt(a), "POINT (-63.18 -17.78)");
        assert_eq!(
            linestring_wkt(&[a, a, b]),
            "LINESTRING (-63.18 -17.78, -63.18 -17.781)"
        );
        assert_eq!(linestring_wkt(&[a, a]), "LINESTRING EMPTY");
        assert_eq!(
            BBox::default().wkt(),
            "POLYGON ((-63.24 -17.86, -63.1 -17.86, -63.1 -17.72, -63.24 -17.72, -63.24 -17.86))"
        );
    }

    #[test]
    fn go_batches() {
        let s = "USE X;\nGO\n\nSELECT 1;\n  go  \nSELECT 2;\nGOTO_label:\n";
        assert_eq!(
            split_batches(s),
            ["USE X;", "SELECT 1;", "SELECT 2;\nGOTO_label:"]
        );
    }
}
