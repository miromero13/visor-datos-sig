# `engine/` — motor geoespacial en Rust (Etapa 4b, D43)

Workspace de Cargo del motor de Alerta Cruceña. Hoy contiene `alerta-core`; `alerta-build`
(PT-55) y los crates de enlace `alerta-ffi` (.NET, `csbindgen`), `alerta-wasm`
(`wasm-bindgen`) y `alerta-uniffi` (Android) se agregan como miembros nuevos.

| Ruta | Contenido |
|---|---|
| `alerta-core/` | Biblioteca: grafo CSR, archivo de grafo v1 (`alerta-core/FORMAT.md`), Dijkstra/A* con `Bloqueo`/`Penalizacion` y `SinRuta`, ajuste a la red en UTM 20S, accesibilidad H3, Gi* y DBSCAN. `#![forbid(unsafe_code)]`, sin E/S salvo el archivo de grafo. |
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
