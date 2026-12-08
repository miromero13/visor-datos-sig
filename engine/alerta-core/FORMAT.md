# Archivo de grafo de `alerta-core` — formato v1

Detalle byte a byte del archivo de grafo del contrato de la red vial
(`docs/fair/etapa-0/contrato-red-vial.md`, sección 5). Lo escribe `alerta-build`
(con `GraphBuilder` y `Graph::to_bytes`/`write_to`) y lo leen la API (P/Invoke), el
navegador (WebAssembly) y Android (UniFFI) con `Graph::from_bytes`/`read_from`.

Cualquier cambio de este documento sube `FORMAT_VERSION` y se registra en la sección
15 del plan.

## Convenciones

- Todos los enteros son **little-endian**, sin relleno entre campos ni entre secciones.
- `N` = cantidad de nodos, `M` = cantidad de aristas dirigidas, `G` = cantidad de
  puntos intermedios de geometría.
- Coordenadas: grados × 10⁷ en `i32` (latitud en ±900 000 000, longitud en
  ±1 800 000 000), WGS84.
- El archivo no tiene suma de control propia: su SHA-256 y tamaño se registran en
  `ArchivosGrafo` y cada destino los verifica al descargarlo.

## Encabezado (104 bytes)

| Desplazamiento | Tamaño | Tipo | Campo | Regla |
|---:|---:|---|---|---|
| 0 | 8 | `[u8; 8]` | mágico | `41 4C 45 52 54 41 47 52` (`"ALERTAGR"`) |
| 8 | 4 | `u32` | `version` | `1` |
| 12 | 4 | `u32` | `flags` | `0` (reservado) |
| 16 | 4 | `u32` | `node_count` (N) | `< 2³² − 1` |
| 20 | 4 | `u32` | `edge_count` (M) | `< 2³² − 1` |
| 24 | 4 | `u32` | `geometry_point_count` (G) | `< 2³² − 1` |
| 28 | 4 | `u32` | reservado | `0` |
| 32 | 8 | `i64` | `osm_snapshot_unix` | fecha de la instantánea OSM, segundos Unix (`InstantaneasOsm.FechaExtracto`) |
| 40 | 32 | `[u8; 32]` | `source_sha256` | SHA-256 del `.osm.pbf` de origen (`InstantaneasOsm.Suma`) |
| 72 | 32 | `[u8; 32]` | `engine_version` | UTF-8 sin NUL interno, rellenado con `0x00` hasta 32 bytes (`ArchivosGrafo.VersionMotor`) |

## Secciones (en este orden, inmediatamente después del encabezado)

| # | Sección | Tipo | Cantidad | Bytes | Contenido |
|---:|---|---|---:|---:|---|
| 1 | `node_osm_id` | `i64` | N | 8N | ID de nodo OSM; **estrictamente creciente**. La posición es el índice interno del nodo (desempate determinista). |
| 2 | `node_lat_e7` | `i32` | N | 4N | Latitud del nodo. |
| 3 | `node_lon_e7` | `i32` | N | 4N | Longitud del nodo. |
| 4 | `offsets` | `u32` | N + 1 | 4(N + 1) | CSR: las aristas salientes del nodo `u` son `offsets[u] .. offsets[u+1]`. `offsets[0] = 0`, no decreciente, `offsets[N] = M`. |
| 5 | `targets` | `u32` | M | 4M | Índice interno del nodo destino, `< N`. |
| 6 | `cost_ms` | `u32` | M | 4M | Tiempo de recorrido en ms (`⌈36 · longitud_cm / velocidad_kmh⌉`). |
| 7 | `length_cm` | `u32` | M | 4M | Longitud en cm medida en UTM 20S sobre la geometría completa. |
| 8 | `segment_id` | `i64` | M | 8M | `IdTramo` (`RedVialTramos`). Las dos aristas de un tramo de doble sentido comparten el valor. |
| 9 | `geom_offsets` | `u32` | M + 1 | 4(M + 1) | Los puntos intermedios de la arista `e` son `geom_offsets[e] .. geom_offsets[e+1]`. `geom_offsets[0] = 0`, no decreciente, `geom_offsets[M] = G`. |
| 10 | `geom_lat_e7` | `i32` | G | 4G | Latitud de cada punto intermedio. |
| 11 | `geom_lon_e7` | `i32` | G | 4G | Longitud de cada punto intermedio. |

Tamaño total exacto:

```text
104 + 16·N + 4·(N + 1) + 20·M + 4·(M + 1) + 8·G   bytes
```

### Geometría

La geometría completa de la arista `e` (de `u` a `v`) es
`coord(u), geom[geom_offsets[e]..geom_offsets[e+1]], coord(v)`, **en el sentido de
recorrido de la arista**: la gemela de un tramo de doble sentido guarda los mismos
puntos en orden inverso. Los puntos intermedios no son nodos del grafo (contrato,
sección 3: solo son nodos los extremos de vía y los nodos compartidos); se guardan
para ajustar puntos a la red y dibujar la ruta.

### Orden canónico

`GraphBuilder` ordena las aristas por (origen, destino, `segment_id`, `cost_ms`,
`length_cm`) de forma estable. El lector **no** exige ese orden dentro de un nodo,
pero dos archivos con el mismo contenido escritos por `alerta-core` son idénticos
byte a byte, y leer y volver a escribir cualquier archivo válido reproduce sus bytes.

## Validación del lector

`Graph::from_bytes` nunca entra en pánico y devuelve `FormatError`:

| Condición | Error |
|---|---|
| Menos de 104 bytes (con mágico incorrecto si hay al menos 8) | `Truncated` / `BadMagic` |
| Mágico distinto de `"ALERTAGR"` | `BadMagic` |
| `version ≠ 1` | `UnsupportedVersion` |
| `flags ≠ 0` o reservado ≠ 0 | `NonZeroReserved` |
| `N`, `M` o `G` igual a `2³² − 1` | `TooLarge` |
| `engine_version` no UTF-8, o bytes no nulos después del primer NUL | `InvalidEngineVersion` |
| Tamaño menor / mayor que el calculado (se valida **antes** de reservar memoria) | `Truncated` / `TrailingBytes` |
| `node_osm_id` no estrictamente creciente | `NodeIdsNotIncreasing` |
| Coordenada de nodo fuera de rango | `CoordinateOutOfRange` |
| `offsets` inválidos | `BadOffsets` |
| Destino `≥ N` | `TargetOutOfRange` |
| `geom_offsets` inválidos | `BadGeometryOffsets` |
| Punto de geometría fuera de rango | `GeometryOutOfRange` |

## Estructuras derivadas (no se guardan)

Al cargar, `alerta-core` calcula: el nodo de origen de cada arista, la gemela de cada
arista (la primera arista `v→u` con el mismo `segment_id`), las coordenadas de nodo en
UTM 20S (EPSG:32720), el índice `segment_id → aristas` y la cota inferior
`mín(cost_ms / longitud geométrica)` que usa la heurística de A*.
