# Casos de equivalencia (V38)

Los genera `alerta-core/tests/equivalence.rs` (`ALERTA_UPDATE_FIXTURES=1 cargo test -p
alerta-core --test equivalence`) y la misma prueba falla si lo generado difiere de lo
versionado. Cada enlace (.NET, WASM, Android) debe cargar el `.graph` con su lector y
reproducir **exactamente** cada `expected`. Son grafos sintéticos de prueba, no datos
reales.

## `<nombre>.json`

```jsonc
{
  "schema": 1,
  "format_version": 1,          // FORMAT_VERSION del archivo de grafo
  "graph": "<nombre>.graph",    // archivo de grafo v1 (alerta-core/FORMAT.md)
  "graph_bytes": 644,
  "queries": [ /* ver abajo */ ]
}
```

Campos comunes de las consultas: `id`, `kind`, `t` (segundos Unix) y `restrictions`
(`[{ "segment_id", "kind": "Bloqueo" | "Penalizacion", "factor_permille"?, "desde", "hasta" }]`).
Las coordenadas son `{ "lat_e7", "lon_e7" }`.

| `kind` | Entrada | `expected` |
|---|---|---|
| `route_nodes` | `algorithm` (`dijkstra` \| `astar`), `from_osm`, `to_osm` | `{ "status": "ok", "nodes_osm", "segments", "start", "end", "cost_ms", "length_cm", "geometry", "traversed" }` o `{ "status": "SinRuta" }` |
| `route_points` | `algorithm`, `from`, `to`, `max_snap_cm` | igual; `start`/`end` = `{ "segment_id", "length_cm", "cost_ms" }` de los tramos de acceso (`null` si no hay). Si origen y destino van directo por el mismo tramo, `nodes_osm` es `[]` y solo hay `start`. Si un extremo no se ajusta: `{ "status": "OrigenFueraDeRed" \| "DestinoFueraDeRed", "nearest_cm": n \| null }`. |
| `snap` | `point`, `max_distance_cm` | `{ "status": "ok", "segment_id", "edge_from_osm", "edge_to_osm", "offset_cm", "distance_cm", "snapped" }` o `{ "status": "FueraDeRed", "nearest_cm" }` |
| `accessibility` | `resolution` (9), `origins_osm`, `origin_points`?, `max_snap_cm`? | `[{ "cell": "<índice H3 en hex>", "min_cost_ms": n \| null }]` ordenado por celda |
| `dbscan` | `points`, `eps_m`, `min_points` | etiqueta por punto (`n` o `null` = ruido) |

`segments` lista en orden el `IdTramo` del acceso inicial (si hay), de cada arista
completa y del acceso final (si hay). `traversed` son los mismos tramos con su sentido:
`[{ "segment_id", "from_osm", "to_osm" }]`, nodos de la arista recorrida. `geometry` es
la polilínea completa en el orden de recorrido (coordenadas), del punto de origen
ajustado al de destino (o de nodo a nodo), con cada arista en su sentido de recorrido y
sin vértices consecutivos repetidos (decisión L11; ver `engine/README.md`).

| Archivo | Cubre |
|---|---|
| `topologia` | cruce, puente sin nodo compartido, sentido único, ajuste |
| `dos_caminos` | bloqueos vigente/vencido/futuro, penalizaciones, `SinRuta` |
| `grilla` | rutas entre puntos, mismo tramo, puntos sobre nodos, fuera de la red, ajuste, accesibilidad H3, DBSCAN; `accesibilidad-simulado`: escenario de la Mesa (solo servicios como puntos, ajuste de 250 m, tramos siempre vigentes) que la API reproduce por `POST /api/analisis/escenarios` (V40, `backend/VisorDatosSig.Api.Tests/AccesibilidadEquivalenciaTests.cs`) |
| `geometria` | tramos con vértices intermedios recorridos a favor y en contra, accesos cortados, atajo por el mismo tramo, punto sobre un vértice, acceso bloqueado |

## Variables de entorno

```bash
# --- Generación ---
# Cualquier valor = alerta-core/tests/equivalence.rs reescribe estos archivos en vez de compararlos. Opcional; sin
# valor por defecto. No es secreto.
export ALERTA_UPDATE_FIXTURES=1

# --- Consumo desde los enlaces ---
# Otra carpeta de casos para las suites de .NET, WASM y Kotlin. Opcional; por defecto esta carpeta. No es secreto.
export ALERTA_FIXTURES_DIR=<ruta-a-engine/fixtures/equivalence>
```
