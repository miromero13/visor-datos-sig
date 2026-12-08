# `engine/` — motor geoespacial en Rust (Etapa 4b, D43)

Workspace de Cargo del motor de Alerta Cruceña: `alerta-core` y los crates de enlace
`alerta-ffi` (.NET, `csbindgen`), `alerta-wasm` (`wasm-bindgen`) y `alerta-uniffi`
(Android). `alerta-build` (PT-55) se agrega como miembro nuevo.

| Ruta | Contenido |
|---|---|
| `alerta-core/` | Biblioteca: grafo CSR, archivo de grafo v1 (`alerta-core/FORMAT.md`), Dijkstra/A* con `Bloqueo`/`Penalizacion` y `SinRuta`, ajuste a la red en UTM 20S, accesibilidad H3, Gi* y DBSCAN. `#![forbid(unsafe_code)]`, sin E/S salvo el archivo de grafo. |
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
cargo test                         # unitarias, reglas de E4.2, proptest, equivalencia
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
entre puntos (con tramos de acceso), ajuste a la red, accesibilidad por celda H3 y
DBSCAN. `SinRuta`, `FueraDeRed`, `OrigenFueraDeRed` y `DestinoFueraDeRed` son estados
explícitos; el resto son errores con código (`FormatError`, `InvalidRestriction`,
`UnknownNode`, `InvalidCoord`, `GraphMismatch`, …). La referencia es
`alerta-core/tests/equivalence.rs`; cada enlace reproduce exactamente cada `expected`
de `fixtures/equivalence/` (V38) y CI lo corre en `.github/workflows/rust.yml`.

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
- A* da siempre el mismo costo que Dijkstra (heurística admisible y reapertura de nodos);
  ante empates de costo el camino puede diferir.
