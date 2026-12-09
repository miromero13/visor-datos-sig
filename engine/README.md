# `engine/` — motor geoespacial en Rust (Etapa 4b, D43)

Workspace de Cargo del motor de Alerta Cruceña: `alerta-core`, el importador
`alerta-build` (PT-55) y los crates de enlace `alerta-ffi` (.NET, `csbindgen`),
`alerta-wasm` (`wasm-bindgen`) y `alerta-uniffi` (Android).

| Ruta | Contenido |
|---|---|
| `alerta-core/` | Biblioteca: grafo CSR, archivo de grafo v1 (`alerta-core/FORMAT.md`), Dijkstra/A* con `Bloqueo`/`Penalizacion` y `SinRuta`, ajuste a la red en UTM 20S, accesibilidad H3, Gi* y DBSCAN. `#![forbid(unsafe_code)]`, sin E/S salvo el archivo de grafo. |
| `alerta-build/` | Importador (PT-55): `.osm.pbf` de Geofabrik → archivo de grafo v1 + manifiesto, y carga opcional en SQL Server (`ScriptDatabase/11_Red_Vial.sql`). Ver su `README.md`; el ejemplo `route` rutea sobre el grafo generado. |
| `alerta-ffi/` | ABI C para .NET (PT-56): handles opacos, `AlertaStatus` explícito, funciones `*_free`, ningún pánico cruza el límite (`catch_unwind`), cada `unsafe` con su `SAFETY:`. `build.rs` genera `bindings/dotnet/AlertaCore.Native/NativeMethods.g.cs`. |
| `alerta-wasm/` | Paquete WebAssembly (PT-57) para el panel; resultados con el mismo formato JSON que los casos de equivalencia. |
| `alerta-uniffi/` | UniFFI (PT-58) para Kotlin; genera `bindings/android/…/alerta_uniffi.kt`. |
| `bindings/dotnet/` | `AlertaCore.Native`, envoltorio `AlertaCore` (`SafeHandle`) y pruebas xUnit. Ver su `README.md`. |
| `bindings/android/` | AAR `alerta-core-android` y prueba JVM con JNA. Ver su `README.md`. |
| `fixtures/equivalence/` | Casos compartidos (V38): grafos binarios + consultas + resultados esperados. Ver su `README.md`. |
| `fuzz/` | `cargo-fuzz` del lector del archivo de grafo (fuera del workspace; necesita nightly). |

## Comandos

```sh
cargo fmt --check
cargo clippy --all-targets -- -D warnings
cargo test                         # unitarias, reglas de E4.2, proptest, equivalencia, alerta-build
cargo bench --bench routing        # criterion, grilla sintética 300×300
cargo build -p alerta-core --target wasm32-unknown-unknown
cargo ndk -t arm64-v8a -t armeabi-v7a -t x86_64 build -p alerta-core
cargo +nightly fuzz run graph_reader -- -max_total_time=120   # desde engine/
ALERTA_UPDATE_FIXTURES=1 cargo test -p alerta-core --test equivalence   # regenerar casos
PROPTEST_CASES=20000 cargo test --release --test properties             # más casos
cargo tree -e features -i h3o      # no debe aparecer `h3o feature "std"` ni "default"
```

## Enlaces y suite de equivalencia (PT-56..PT-58, PT-61)

Los tres enlaces exponen la misma API: cargar el grafo desde bytes, resolver
restricciones (`Bloqueo`/`Penalizacion` en un instante `t`), ruta entre nodos (ID OSM) o
entre puntos (con tramos de acceso, geometría y tramos recorridos), ajuste a la red,
accesibilidad por celda H3 y DBSCAN. `SinRuta`, `FueraDeRed`, `OrigenFueraDeRed` y
`DestinoFueraDeRed` son estados explícitos (los tres últimos con `nearest_cm`, la
distancia al tramo más cercano si lo hay); el resto son errores con código (`FormatError`, `InvalidRestriction`,
`UnknownNode`, `InvalidCoord`, `GraphMismatch`, …). La referencia es
`alerta-core/tests/equivalence.rs`; cada enlace reproduce exactamente cada `expected`
de `fixtures/equivalence/` (V38) y CI lo corre en `.github/workflows/rust.yml`.

El ABI C de .NET expone además `alerta_h3_cell(lat_e7, lon_e7, resolution, out_cell)`:
la celda H3 (`u64`) que contiene un punto en grados × 10⁷, calculada con el mismo `h3o`
(sin `std`) y sin grafo cargado. Devuelve `InvalidCoord`, `InvalidArgument` (resolución
fuera de 0..15) o `NullArgument` sin escribir `out_cell`. Referencia: Plaza 24 de
Septiembre (−17.7834, −63.1821) → `0x878b221a4ffffff` (res. 7) y `0x898b221a42fffff`
(res. 9). En C#: `AlertaH3.Cell(lat, lon, resolution)`.

`alerta_h3_cell_boundary(cell, out_center, out_vertices, cap, out_len)` (T25) da el centro y el contorno
(5 a `ALERTA_H3_MAX_BOUNDARY` = 10 vértices, sin repetir el primero) de una celda en grados × 10⁷, con la
misma llamada doble que el disco (`cap = 0` → `BufferTooSmall` con el tamaño). `alerta_gi_star(cells,
values, len, rings, out)` corre Getis-Ord Gi* de `alerta_core::stats` (anillos 0..`ALERTA_GI_STAR_MAX_RINGS`
= 10) y escribe en `out` (de `len` elementos) un `AlertaGiStar { cell, value, neighbors, has_z, z, p }`
por celda, ordenado por celda. En C#: `AlertaH3.CellBoundary(cell)` y `AlertaStats.GiStar(valores,
anillos)`. Los usa la API de análisis (`backend/docs/analisis.md`); WASM y Android no los exponen todavía.

También `alerta_h3_grid_disk(cell, k, out_buf, cap, out_len)`: el disco H3 de radio `k`
(0..`ALERTA_H3_GRID_DISK_MAX_K` = 10; 7 celdas para `k = 1` en un hexágono, 331 como
mucho) con el mismo `h3o::CellIndex::grid_disk`, en orden ascendente de índice para que
la salida sea igual en toda plataforma. El búfer lo reserva quien llama: con `cap = 0`
(y `out_buf` nulo) devuelve `BufferTooSmall` (17) con la cantidad necesaria en
`*out_len` y sin tocar `out_buf`; con `cap` suficiente devuelve `Ok` y escribe
`out_buf[..*out_len]`. Errores sin escribir nada: `InvalidCell` (18, índice H3
inválido), `InvalidArgument` (`k` > 10) y `NullArgument` (`out_len` nulo u `out_buf`
nulo con `cap > 0`). Referencia: `0x898b221a42fffff` tiene 7 celdas con `k = 1`
(`0x898b221a093ffff` … `0x898b221a55bffff`) y 19 con `k = 2`
(`0x898b221a083ffff` … `0x898b221a5cbffff`). En C#: `AlertaH3.GridDisk(cell, k)`.

```sh
# .NET (P/Invoke)
cargo build --release --locked -p alerta-ffi
dotnet test bindings/dotnet/AlertaCore.slnx

# WebAssembly (Node)
cd alerta-wasm
wasm-pack build --release --target web --out-dir pkg -- --locked         # panel
wasm-pack build --release --target nodejs --out-dir pkg-node -- --locked # pruebas
node --test tests/equivalence.test.mjs
cd ..

# Kotlin (UniFFI + JNA en la JVM del host)
cargo build --release --locked -p alerta-uniffi
cargo run --locked -p alerta-uniffi --features cli --bin uniffi-bindgen -- generate \
  --library target/release/libalerta_uniffi.dylib --language kotlin --no-format \
  --out-dir bindings/android/alerta-core-android/src/main/kotlin      # .so en Linux
cd bindings/android && ./gradlew :alerta-core-jvm-test:test
```

## Reglas de determinismo (V38)

- Costos en ms (`u32` por arista, `u64` acumulado), longitudes en cm, coordenadas en
  grados × 10⁷. Ningún costo de ruta usa coma flotante.
- Índices internos de nodo en orden creciente de ID OSM; la cola de prioridad desempata
  por índice de nodo y, a igual costo, se conserva el predecesor por la arista de menor
  índice.
- La proyección UTM 20S (series de Krüger/Karney, `alerta_core::projection`) y toda la
  trigonometría usan el crate `libm` (Rust puro), no la libm de cada plataforma. `h3o`
  se compila **sin** su característica `std` por el mismo motivo: si un crate de enlace
  la activa, H3 pasa a usar la libm de la plataforma. No activarla.

## Semántica de ruteo (resumen; detalle en la documentación de cada módulo)

- `Restriction { segment_id, kind, desde, hasta }` aplica a todas las aristas del tramo
  si `desde ≤ t < hasta`. `Bloqueo` quita la arista; `Penalizacion` usa
  `⌈costo × factor / 1000⌉` con `factor ≥ 1000` (un factor menor es error). Sobre un
  mismo tramo, un bloqueo domina y entre penalizaciones gana el factor mayor.
- `route_snapped` incluye los tramos de acceso: desde el punto ajustado hasta el primer
  nodo y desde el último nodo hasta el destino, con costo proporcional
  `⌈costo_efectivo × parte / longitud⌉`. Un tramo bloqueado no se recorre ni en parte.
- Geometría de la ruta (decisión L11): `Route::geometry` es la polilínea completa en
  el orden de recorrido, en grados × 10⁷ (`i32`): el tramo de acceso parcial desde el
  punto de origen ajustado, la geometría de cada arista en su sentido de recorrido
  (invertida si el tramo se recorre en contra de su digitalización) y el tramo de
  acceso parcial hasta el punto de destino ajustado. Empieza y termina exactamente en
  los puntos ajustados (en `route_nodes`, en los nodos), nunca repite dos vértices
  seguidos y tiene un solo vértice si origen y destino coinciden. Si ambos puntos van
  directo por el mismo tramo, solo lleva los vértices intermedios entre ellos.
- `Route::traversed_segments` lista en orden cada tramo recorrido (acceso inicial,
  aristas, acceso final; mismos `IdTramo` que `segment_ids`) con su sentido como
  `from_osm → to_osm` de la arista recorrida; comparándolo con
  `IdNodoOrigen`/`IdNodoDestino` de `RedVialTramos` se sabe si va a favor o en contra.
- A* da siempre el mismo costo que Dijkstra (heurística admisible y reapertura de nodos);
  ante empates de costo el camino puede diferir.

## Variables de entorno

Todo el workspace. Los binarios y bibliotecas del motor (`alerta-core`, `alerta-ffi`, `alerta-uniffi`,
`alerta-wasm`) no leen variables de entorno; solo `alerta-build --load-db`, las pruebas y las herramientas. Detalle
por parte en `alerta-build/README.md`, `bindings/dotnet/README.md`, `bindings/android/README.md` y
`fixtures/equivalence/README.md`.

```bash
# --- alerta-build ---
# Cadena ADO.NET de SQL Server para --load-db (nunca va en la línea de comandos). Obligatoria solo con --load-db; sin
# valor por defecto. Secreto (lleva la contraseña).
export ALERTA_BUILD_SQLSERVER='Server=tcp:<servidor>,1433;Database=VisorDatosSIG;User Id=<usuario>;Password=<secreto>;TrustServerCertificate=true'

# --- Pruebas ---
# Cualquier valor = regenera fixtures/equivalence en vez de compararlos (alerta-core/tests/equivalence.rs). Opcional;
# sin valor por defecto. No es secreto.
export ALERTA_UPDATE_FIXTURES=1
# Casos por propiedad de proptest. Opcional; por defecto 256 (alerta-core/tests/properties.rs; CI usa 2048). No es secreto.
export PROPTEST_CASES=2048
# Cadena ADO.NET de un SQL Server de prueba para alerta-build/tests/sqlserver.rs. Opcional; sin valor por defecto
# (sin ella se omite; en CI la da un contenedor). Secreto.
export ALERTA_TEST_SQLSERVER='Server=tcp:localhost,1433;User Id=sa;Password=<secreto>;TrustServerCertificate=true;Encrypt=true'
# 1 = falla si ALERTA_TEST_SQLSERVER no está definida (CI). Opcional; sin valor por defecto. No es secreto.
export ALERTA_TEST_SQLSERVER_REQUIRED=1
# Carpeta de los casos de equivalencia para las suites de .NET, WASM y Kotlin. Opcional; por defecto
# engine/fixtures/equivalence. No es secreto.
export ALERTA_FIXTURES_DIR=<ruta-a-engine/fixtures/equivalence>
# Paquete de alerta-wasm que prueban los node:test de alerta-wasm/tests. Opcional; por defecto pkg-node y pkg si
# existen. No es secreto.
export ALERTA_WASM_PKG=<ruta-a-engine/alerta-wasm/pkg-node>

# --- Compilación de los enlaces ---
# Carpeta con libalerta_ffi que copia AlertaCore.Native (propiedad de MSBuild; también -p:AlertaNativeDir=…).
# Opcional; por defecto engine/target/release/. No es secreto.
export AlertaNativeDir=<ruta-a-engine/target/release/>
# Carpeta con libalerta_uniffi para la suite Kotlin en la JVM (propiedad de Gradle alertaNativeDir; también
# -PalertaNativeDir=…). Opcional; por defecto engine/target/release. No es secreto.
export ORG_GRADLE_PROJECT_alertaNativeDir=<ruta-a-engine/target/release>
# NDK que usa cargo ndk para las .so de Android. Obligatoria para cargo ndk si no lo encuentra solo; sin valor por
# defecto. No es secreto.
export ANDROID_NDK_HOME=<ruta-al-ndk>
# Android SDK para el build Gradle de bindings/android. Obligatoria si no está sdk.dir en su local.properties; sin
# valor por defecto. No es secreto.
export ANDROID_HOME=<ruta-al-android-sdk>
# cargo, rustup y wasm-pack en el PATH (rustup instala en ~/.cargo/bin). No es secreto.
export PATH="$HOME/.cargo/bin:$PATH"

# --- CI (.github/workflows/rust.yml, fijadas para todos los jobs) ---
# Salida de cargo con colores y sin compilación incremental. Opcionales; por defecto las de cargo. No son secretas.
export CARGO_TERM_COLOR=always
export CARGO_INCREMENTAL=0
```
