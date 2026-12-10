//! Línea de comandos de `alerta-build`.
//!
//! Códigos de salida: `0` correcto, `1` error, `2` opciones inválidas, `3` la fecha
//! de la instantánea OSM del grafo no coincide con la de OSRM (P7, V42) y no se usó
//! `--allow-mismatch`.

use std::collections::BTreeMap;
use std::io::Write;
use std::path::{Path, PathBuf};
use std::time::Instant;

use clap::Parser;

use crate::db::{self, CONNECTION_ENV, GraphFileRecord, LoadInput};
use crate::manifest::{BBoxInfo, Counts, DatabaseInfo, GraphInfo, Manifest, OsrmInfo, SourceInfo};
use crate::osm::import_with_places;
use crate::places;
use crate::time::{Gap, SnapshotDate, format_unix};
use crate::{BBox, Config, SpeedTable, hex, import, read_snapshot, sha256_bytes};

/// Salida correcta.
pub const EXIT_OK: i32 = 0;
/// Error de ejecución.
pub const EXIT_ERROR: i32 = 1;
/// Desfase de instantánea con OSRM.
pub const EXIT_SNAPSHOT_MISMATCH: i32 = 3;

/// Importa el `.osm.pbf` de Geofabrik y escribe el archivo de grafo v1 de Alerta
/// Cruceña (contrato de la red vial, PT-55).
#[derive(Debug, Parser)]
#[command(name = "alerta-build", version, about, long_about = None)]
pub struct Args {
    /// Extracto `.osm.pbf` (el mismo `bolivia-latest.osm.pbf` que usa OSRM).
    #[arg(long, value_name = "PBF")]
    pub input: PathBuf,
    /// Archivo de grafo v1 a escribir.
    #[arg(long, value_name = "ARCHIVO")]
    pub output: PathBuf,
    /// Manifiesto JSON (por defecto `<output>.manifest.json`).
    #[arg(long, value_name = "JSON")]
    pub manifest: Option<PathBuf>,
    /// Escribe lugares OSM con nombre en `<output>.places.geojson`.
    #[arg(long)]
    pub places: bool,
    /// Rectángulo de recorte `sur,oeste,norte,este` en grados.
    #[arg(long, value_name = "S,O,N,E", default_value_t = BBox::default(), allow_hyphen_values = true)]
    pub bbox: BBox,
    /// Velocidad por defecto de una clase, `clase=kmh` (repetible), p. ej. `residential=30`.
    #[arg(long = "speed", value_name = "CLASE=KMH", value_parser = parse_speed)]
    pub speeds: Vec<(String, u32)>,
    /// Fecha de la instantánea si el `.pbf` no trae `osmosis_replication_timestamp`
    /// (la de publicación de Geofabrik): `AAAA-MM-DD` o `AAAA-MM-DDTHH:MM:SSZ`.
    #[arg(long, value_name = "FECHA")]
    pub snapshot_date: Option<SnapshotDate>,
    /// Fecha de la instantánea de OSRM (P7): `AAAA-MM-DD` compara por día UTC;
    /// `AAAA-MM-DDTHH:MM:SSZ` compara el instante.
    #[arg(long, value_name = "FECHA")]
    pub osrm_snapshot: Option<SnapshotDate>,
    /// Publica aunque la fecha de OSRM no coincida (el desfase queda en el manifiesto).
    #[arg(long)]
    pub allow_mismatch: bool,
    /// Carga la red en SQL Server; la cadena de conexión ADO.NET se lee de la
    /// variable de entorno `ALERTA_BUILD_SQLSERVER`.
    #[arg(long)]
    pub load_db: bool,
    /// `ArchivosGrafo.Ruta`: ubicación del archivo servido por la API (por defecto,
    /// el nombre del archivo de salida).
    #[arg(long, value_name = "RUTA")]
    pub published_path: Option<String>,
    /// `InstantaneasOsm.Fuente` (por defecto `Geofabrik <nombre del pbf>`).
    #[arg(long, value_name = "TEXTO")]
    pub source_name: Option<String>,
}

fn parse_speed(s: &str) -> Result<(String, u32), String> {
    let (class, kmh) = s
        .split_once('=')
        .ok_or_else(|| format!("se espera clase=kmh: `{s}`"))?;
    let kmh: u32 = kmh
        .trim()
        .parse()
        .map_err(|_| format!("velocidad inválida: `{s}`"))?;
    SpeedTable::default().set(class.trim(), kmh)?;
    Ok((class.trim().to_owned(), kmh))
}

fn path_str(p: &Path) -> String {
    p.display().to_string()
}

fn suffixed(path: &Path, suffix: &str) -> PathBuf {
    let mut name = path.as_os_str().to_owned();
    name.push(suffix);
    PathBuf::from(name)
}

/// Escribe `bytes` en `path` pasando por un temporal en el mismo directorio.
pub(crate) fn write_atomic(path: &Path, bytes: &[u8]) -> std::io::Result<()> {
    let tmp = suffixed(path, ".tmp");
    {
        let mut f = std::fs::File::create(&tmp)?;
        f.write_all(bytes)?;
        f.sync_all()?;
    }
    std::fs::rename(&tmp, path)
}

// Normaliza el directorio sin seguir un enlace en la entrada que se reemplazaría.
fn file_slot(path: &Path) -> std::io::Result<PathBuf> {
    let name = path.file_name().ok_or_else(|| {
        std::io::Error::new(std::io::ErrorKind::InvalidInput, "se esperaba una ruta de archivo")
    })?;
    let parent = path
        .parent()
        .filter(|p| !p.as_os_str().is_empty())
        .unwrap_or_else(|| Path::new("."));
    Ok(parent.canonicalize()?.join(name))
}

fn validate_places_path(
    path: &Path,
    args: &Args,
    manifest: &Path,
) -> Result<(), Box<dyn std::error::Error>> {
    let slots = [file_slot(path)?, file_slot(&suffixed(path, ".tmp"))?];
    for other in [
        file_slot(&args.input)?,
        args.input.canonicalize()?,
        file_slot(&args.output)?,
        file_slot(&suffixed(&args.output, ".tmp"))?,
        file_slot(manifest)?,
        file_slot(&suffixed(manifest, ".tmp"))?,
    ] {
        if slots.contains(&other) {
            return Err("--places no puede sobrescribir la entrada, el grafo ni el manifiesto".into());
        }
    }
    Ok(())
}

/// Punto de entrada del binario: `alerta-build servicios …` corre el subcomando de
/// servicios de emergencia ([`crate::servicios`]); cualquier otra línea es la
/// importación del grafo, sin cambios.
pub fn main_from(argv: Vec<std::ffi::OsString>) -> i32 {
    if argv.get(1).is_some_and(|a| a == "servicios") {
        let mut rest = argv;
        rest.remove(1);
        return crate::servicios::run(crate::servicios::ServiciosArgs::parse_from(rest));
    }
    run(Args::parse_from(argv))
}

/// Ejecuta la línea de comandos y devuelve el código de salida.
pub fn run(args: Args) -> i32 {
    match run_inner(&args) {
        Ok(code) => code,
        Err(e) => {
            eprintln!("alerta-build: error: {e}");
            EXIT_ERROR
        }
    }
}

fn run_inner(args: &Args) -> Result<i32, Box<dyn std::error::Error>> {
    let started = Instant::now();
    let conn = if args.load_db {
        match std::env::var(CONNECTION_ENV) {
            Ok(v) if !v.trim().is_empty() => Some(v),
            _ => {
                return Err(format!(
                    "--load-db necesita la cadena de conexión en la variable de entorno {CONNECTION_ENV}"
                )
                .into());
            }
        }
    } else {
        None
    };

    let header = read_snapshot(&args.input)?;
    let (snapshot, origin) = match (header, args.snapshot_date) {
        (Some(t), _) => (t, "pbf-header"),
        (None, Some(d)) => (d.unix(), "option"),
        (None, None) => {
            return Err(format!(
                "el .osm.pbf no trae osmosis_replication_timestamp: indicar la fecha de \
                 publicación de Geofabrik con --snapshot-date ({})",
                path_str(&args.input)
            )
            .into());
        }
    };
    if let (Some(h), Some(d)) = (header, args.snapshot_date)
        && d.gap_seconds(h) != 0
    {
        eprintln!(
            "alerta-build: aviso: se usa la fecha del encabezado {} y se ignora --snapshot-date {d}",
            format_unix(h)
        );
    }

    let mut osrm = None;
    if let Some(o) = args.osrm_snapshot {
        let gap = o.gap_seconds(snapshot);
        if gap != 0 {
            let relation = if gap > 0 { "posterior" } else { "anterior" };
            eprintln!(
                "alerta-build: la instantánea OSM del grafo ({}) no coincide con la de OSRM ({o}): \
                 el grafo es {} {relation} (P7, V42).",
                format_unix(snapshot),
                Gap(gap)
            );
            if !args.allow_mismatch {
                eprintln!(
                    "alerta-build: no se publica el archivo de grafo. Reimportar con el extracto \
                     del mismo día que OSRM o repetir con --allow-mismatch para publicar igual."
                );
                return Ok(EXIT_SNAPSHOT_MISMATCH);
            }
        }
        osrm = Some(OsrmInfo {
            snapshot: o.to_string(),
            snapshot_unix: o.unix(),
            gap_seconds: gap,
            matches: gap == 0,
            allow_mismatch: args.allow_mismatch,
        });
    }

    let mut speeds = SpeedTable::default();
    for (class, kmh) in &args.speeds {
        speeds.set(class, *kmh)?;
    }
    let config = Config {
        bbox: args.bbox,
        speeds,
    };
    let manifest_path = args
        .manifest
        .clone()
        .unwrap_or_else(|| suffixed(&args.output, ".manifest.json"));
    let (imported, places) = if args.places {
        let path = suffixed(&args.output, ".places.geojson");
        validate_places_path(&path, args, &manifest_path)?;
        let (imported, places) = import_with_places(&args.input, &config)?;
        if imported.source.snapshot_unix != header {
            return Err("cambió el encabezado del .osm.pbf durante la importación".into());
        }
        (imported, Some((path, places)))
    } else {
        (import(&args.input, &config)?, None)
    };
    let graph = imported.network.to_graph(imported.graph_meta(snapshot))?;
    let bytes = graph.to_bytes();
    let graph_sha = hex(&sha256_bytes(&bytes));
    write_atomic(&args.output, &bytes)?;

    let n = &imported.network;
    let mut services_by_kind = BTreeMap::new();
    for s in &n.services {
        *services_by_kind
            .entry(s.kind.as_str().to_owned())
            .or_insert(0) += 1;
    }
    let mut drains_by_kind = BTreeMap::new();
    for d in &n.drains {
        *drains_by_kind
            .entry(d.kind.as_str().to_owned())
            .or_insert(0) += 1;
    }
    let total_cm: u64 = n.segments.iter().map(|s| u64::from(s.length_cm)).sum();
    let [south, west, north, east] = args.bbox.degrees();
    let source_sha = hex(&imported.source.sha256);
    let mut manifest = Manifest {
        format_version: alerta_core::FORMAT_VERSION,
        engine_version: graph.meta().engine_version.clone(),
        graph: GraphInfo {
            path: path_str(&args.output),
            bytes: bytes.len() as u64,
            sha256: graph_sha.clone(),
            nodes: graph.node_count(),
            edges: graph.edge_count(),
            geometry_points: (0..graph.edge_count())
                .map(|e| graph.edge_intermediate_points(e).len() as u64)
                .sum(),
        },
        source: SourceInfo {
            path: path_str(&args.input),
            bytes: imported.source.size_bytes,
            sha256: source_sha.clone(),
            snapshot_unix: snapshot,
            snapshot_utc: format_unix(snapshot),
            snapshot_origin: origin,
        },
        bbox: BBoxInfo {
            south,
            west,
            north,
            east,
        },
        counts: Counts {
            drivable_ways: n.drivable_ways,
            segments: n.segments.len(),
            oneway_segments: n.segments.iter().filter(|s| s.oneway).count(),
            bridge_segments: n.segments.iter().filter(|s| s.bridge).count(),
            tunnel_segments: n.segments.iter().filter(|s| s.tunnel).count(),
            zero_length_segments: n.segments.iter().filter(|s| s.length_cm == 0).count(),
            nodes: n.nodes.len(),
            services: n.services.len(),
            services_by_kind,
            drains: n.drains.len(),
            drains_by_kind,
            total_length_km: (total_cm as f64 / 1e5 * 1000.0).round() / 1000.0,
        },
        speeds: config
            .speeds
            .entries()
            .map(|(k, v)| (k.to_owned(), v))
            .collect(),
        osrm,
        database: None,
        elapsed_seconds: (started.elapsed().as_secs_f64() * 1000.0).round() / 1000.0,
    };
    write_atomic(&manifest_path, &serde_json::to_vec_pretty(&manifest)?)?;
    if let Some((path, places)) = places {
        let geojson = places::geojson(&places, &manifest.source, args.bbox);
        write_atomic(&path, &serde_json::to_vec_pretty(&geojson)?)?;
    }

    println!(
        "alerta-build: nodos={} aristas={} tramos={} servicios={} drenaje={} bytes={} sha256={} \
         instantánea={} ({:.1} s)",
        graph.node_count(),
        graph.edge_count(),
        n.segments.len(),
        n.services.len(),
        n.drains.len(),
        bytes.len(),
        graph_sha,
        format_unix(snapshot),
        manifest.elapsed_seconds
    );

    if let Some(conn) = conn {
        let input_name = args
            .input
            .file_name()
            .map(|s| s.to_string_lossy().into_owned())
            .unwrap_or_default();
        let output_name = args
            .output
            .file_name()
            .map(|s| s.to_string_lossy().into_owned())
            .unwrap_or_default();
        let load = LoadInput {
            network: n,
            source_name: args
                .source_name
                .clone()
                .unwrap_or_else(|| format!("Geofabrik {input_name}")),
            source_sha256_hex: source_sha,
            snapshot_unix: snapshot,
            osrm_snapshot_unix: args.osrm_snapshot.map(SnapshotDate::unix),
            bbox: args.bbox,
            graph: GraphFileRecord {
                route: args.published_path.clone().unwrap_or(output_name),
                bytes: bytes.len() as u64,
                sha256_hex: graph_sha,
                nodes: graph.node_count(),
                edges: graph.edge_count(),
                format_version: alerta_core::FORMAT_VERSION,
                engine_version: graph.meta().engine_version.clone(),
            },
        };
        let t = Instant::now();
        let r = db::load(&conn, &load)?;
        manifest.database = Some(DatabaseInfo {
            id_instantanea: r.snapshot_id,
            id_archivo_grafo: r.graph_file_id,
        });
        write_atomic(&manifest_path, &serde_json::to_vec_pretty(&manifest)?)?;
        println!(
            "alerta-build: SQL Server cargado: IdInstantanea={} IdArchivoGrafo={} (vigente) \
             en {:.1} s",
            r.snapshot_id,
            r.graph_file_id,
            t.elapsed().as_secs_f64()
        );
        println!(
            "alerta-build: restricciones re-mapeadas a la instantánea vigente: {}; \
             sin re-mapear (tramo distinto, quedan sin aplicar): {}",
            r.restrictions_remapped, r.restrictions_unmapped
        );
        if r.restrictions_unmapped > 0 {
            eprintln!(
                "alerta-build: aviso: {} restricciones activas apuntan a tramos que cambiaron; \
                 hay que volver a validarlas",
                r.restrictions_unmapped
            );
        }
    }
    Ok(EXIT_OK)
}
