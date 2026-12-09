# `alerta-build` — importador de la red vial (PT-55)

Lee el extracto `.osm.pbf` de Geofabrik (el mismo `bolivia-latest.osm.pbf` que usa OSRM),
lo recorta al área metropolitana, aplica el contrato de la red vial
(`docs/fair/etapa-0/contrato-red-vial.md`) y escribe:

- el **archivo de grafo v1** de `alerta-core` (`alerta-core/FORMAT.md`), con la fecha de la
  instantánea OSM (`osmosis_replication_timestamp`), el SHA-256 del `.pbf` y la versión del motor;
- un **manifiesto JSON** (`<salida>.manifest.json`): conteos, SHA-256 y tamaño, fecha, rectángulo,
  velocidades y comparación con OSRM;
- opcionalmente, la **carga en SQL Server** (`--load-db`) de `RedVialNodos`, `RedVialTramos`,
  `Servicios`, `RedDrenaje`, `InstantaneasOsm`, `ArchivosGrafo` (el nuevo queda como único
  `Vigente`) y `AreaCobertura`. Las tablas las crea `ScriptDatabase/11_Red_Vial.sql`; si ya corrió
  `ScriptDatabase/18_Analisis.sql`, también llena `Servicios.Fuente` («© colaboradores de OpenStreetMap
  (ODbL), » + `--source-name`) y `Servicios.FechaFuente` (la instantánea).

El subcomando **`servicios`** (T25, plan E9.1) extrae solo los hospitales (`amenity=hospital`) y cuarteles
de bomberos (`amenity=fire_station`) del mismo `.pbf` y con las mismas reglas (nodos, vías cerradas y
multipolígonos reducidos a su centroide, mismo recorte), escribe un GeoJSON con su fuente y fecha y, con
`--load-db`, reemplaza en una transacción solo las filas `Hospital` y `Bomberos` de `dbo.Servicios` con
`Fuente` y `FechaFuente` (necesita el script 18). Es la carga que usa la API de accesibilidad
(`backend/docs/analisis.md`).

### Carga versionada y restricciones (T11)

`RedVialTramos` guarda los tramos de **cada** instantánea (PK `IdInstantanea, IdTramo`): una
carga nueva no borra las anteriores, porque `RestriccionesTramo` (`ScriptDatabase/12_Ruteo.sql`)
apunta a `(IdInstantanea, IdTramo)` e `IdTramo` solo es estable dentro de un extracto. La vigente
es la del `ArchivosGrafo` con `Vigente = 1` (vista `dbo.RedVialTramosVigentes`). `RedVialNodos`
acumula nodos (agrega los nuevos y actualiza la geometría de los existentes); `Servicios` y
`RedDrenaje` se reemplazan.

En la misma transacción, si existe `RestriccionesTramo`, cada restricción activa y no vencida de
otra instantánea pasa a la nueva cuando su tramo sigue igual (mismo `IdTramo`, `IdNodoOrigen` e
`IdNodoDestino`). Las demás quedan en la instantánea anterior (la API no las aplica) y la salida
lo informa: `restricciones re-mapeadas a la instantánea vigente: N; sin re-mapear (tramo distinto,
quedan sin aplicar): M` (con `M > 0`, además, un aviso por stderr). Recargar la misma instantánea
actualiza sus tramos y borra los que ya no están, salvo los que tienen restricciones. El archivo
de grafo y el manifiesto no cambian.

## Uso

```sh
curl -fLO https://download.geofabrik.de/south-america/bolivia-latest.osm.pbf
curl -fsSL https://download.geofabrik.de/south-america/bolivia-latest.osm.pbf.md5 | md5sum -c -

cargo run --release -p alerta-build -- \
  --input bolivia-latest.osm.pbf --output santa-cruz.graph \
  --osrm-snapshot 2026-12-07            # fecha del extracto con que se construyó OSRM (P7)

# Con carga en SQL Server (la cadena ADO.NET solo se lee de la variable de entorno):
ALERTA_BUILD_SQLSERVER='Server=tcp:host,1433;Database=VisorDatosSIG;User Id=…;Password=…;TrustServerCertificate=true' \
  cargo run --release -p alerta-build -- --input … --output … --load-db --published-path santa-cruz.graph

# Solo hospitales y bomberos (E9.1), con fuente y fecha; --load-db reemplaza esas filas de dbo.Servicios:
cargo run --release -p alerta-build -- servicios \
  --input bolivia-latest.osm.pbf --output servicios.geojson [--load-db] [--bbox …] [--snapshot-date …] [--source-name …]

# Ruta de prueba sobre el archivo generado:
cargo run --release -p alerta-build --example route -- santa-cruz.graph -17.7834,-63.1821 -17.8320,-63.1260
```

| Opción | Efecto |
|---|---|
| `--bbox S,O,N,E` | Rectángulo de recorte (por defecto `-17.86,-63.24,-17.72,-63.1`). |
| `--speed clase=kmh` | Cambia la velocidad por defecto de una clase (repetible). Un `_link` sin valor propio usa el de su clase base. |
| `--snapshot-date FECHA` | Fecha de la instantánea si el `.pbf` no trae `osmosis_replication_timestamp`. |
| `--osrm-snapshot FECHA` | Compara con la fecha de OSRM. `AAAA-MM-DD` compara el día UTC; `AAAA-MM-DDTHH:MM:SSZ`, el instante. Si difieren, informa el desfase y termina con código 3 **sin escribir nada**. |
| `--allow-mismatch` | Publica aunque difieran; el desfase queda en el manifiesto (`osrm.gapSeconds`, grafo − OSRM). |
| `--load-db` | Carga SQL Server en una transacción (variable `ALERTA_BUILD_SQLSERVER`). |
| `--published-path` / `--source-name` | `ArchivosGrafo.Ruta` / `InstantaneasOsm.Fuente`. |

Códigos de salida: `0` correcto, `1` error, `2` opciones inválidas, `3` desfase con OSRM.

`servicios` acepta `--input`, `--output` (GeoJSON), `--bbox`, `--snapshot-date` (si el `.pbf` no trae fecha;
sin ella termina con código 1 sin escribir nada), `--source-name` y `--load-db` (misma variable
`ALERTA_BUILD_SQLSERVER`). El GeoJSON lleva `fuente`, `fechaFuente`, `sha256Pbf`, `bbox`, `conteo` por tipo
y un punto por servicio (`tipo`, `nombre`, `osmTipo`, `osmId`, `fechaFuente`). Corrida real del 2026-12-09
sobre `bolivia-latest.osm.pbf` (instantánea 2026-12-07T21:21:35Z): **57 hospitales y 6 cuarteles de
bomberos** en 4,6 s (los mismos conteos que `servicesByKind` del manifiesto del grafo).

## Reglas que aplica

- **Recorte:** solo los nodos dentro del rectángulo (bordes incluidos). Cada vía se reduce a sus partes
  continuas dentro del área; un nodo fuera la corta.
- **Vías:** `highway` = `motorway`, `trunk`, `primary`, `secondary`, `tertiary`, `unclassified`,
  `residential`, `living_street`, `service` y sus `_link`; se excluyen `access=no|private` y `area=yes`.
- **Nodos y tramos:** es nodo todo extremo de una parte y todo nodo que aparece dos o más veces en las
  vías transitables. `IdTramo` = `OsmWayId × 10 000 + parte` (estable para el mismo extracto).
  Un puente sin nodo compartido no se conecta con la calle de abajo.
- **Sentido:** `oneway=yes|true|1` → origen→destino; `oneway=-1` se guarda invertido como sentido
  único; `junction=roundabout` implica sentido único.
- **Velocidad:** `maxspeed` entero en km/h (`60`, `60 km/h`, `60kmh`, `60 kph`); cualquier otro valor
  usa la de la clase. Longitud en cm sobre UTM 20S; tiempo `⌈36 · cm / kmh⌉` ms.
- **Servicios:** `amenity=hospital|clinic|fire_station|police` en nodos, vías cerradas y multipolígonos
  (centroide de área). **Drenaje:** `waterway=canal|drain|ditch`, `IdDrenaje` = `OsmWayId × 10 000 + parte`.
- El `.pbf` debe estar ordenado (`Sort.Type_then_ID`, como los de Geofabrik).

## Pruebas

`cargo test -p alerta-build` arma `.osm.pbf` sintéticos (`tests/common`) y prueba las reglas del contrato y
la línea de comandos (`tests/servicios.rs`: subcomando `servicios`). `tests/sqlserver.rs` solo corre si `ALERTA_TEST_SQLSERVER` tiene una cadena de
conexión: en CI la da un contenedor `mcr.microsoft.com/mssql/server` (job `sqlserver` de
`.github/workflows/rust.yml`); localmente se omite y no hace falta Docker.

## Variables de entorno

```bash
# --- Carga en SQL Server ---
# Cadena ADO.NET para --load-db (nunca va en la línea de comandos). Obligatoria solo con --load-db; sin valor por
# defecto. Secreto (lleva la contraseña).
export ALERTA_BUILD_SQLSERVER='Server=tcp:<servidor>,1433;Database=VisorDatosSIG;User Id=<usuario>;Password=<secreto>;TrustServerCertificate=true'

# --- Pruebas ---
# Cadena ADO.NET de un SQL Server de prueba (a master) para tests/sqlserver.rs. Opcional; sin valor por defecto (sin
# ella se omite; en CI la da un contenedor). Secreto.
export ALERTA_TEST_SQLSERVER='Server=tcp:localhost,1433;User Id=sa;Password=<secreto>;TrustServerCertificate=true;Encrypt=true'
# 1 = la prueba falla si ALERTA_TEST_SQLSERVER no está definida (CI). Opcional; sin valor por defecto. No es secreto.
export ALERTA_TEST_SQLSERVER_REQUIRED=1
```
