# Enlace .NET de `alerta-core` (PT-56)

| Proyecto | Contenido |
|---|---|
| `AlertaCore.Native` | `NativeMethods.g.cs`, generado por `engine/alerta-ffi/build.rs` con `csbindgen` (versionado; CI exige que esté al día; no editar a mano), y la copia de `libalerta_ffi.{so,dylib}` / `alerta_ffi.dll` desde `AlertaNativeDir` (por defecto `engine/target/release/`). |
| `AlertaCore` | Envoltorio administrado (`net10.0`): `AlertaGraph` y `RestrictionSet` con `SafeHandle`, resultados como `record`, errores como `AlertaException` con `AlertaErrorCode`. |
| `AlertaCore.Tests` | xUnit: contrato del enlace y suite de equivalencia V38 sobre `engine/fixtures/equivalence/`. |

```csharp
using var graph = AlertaGraph.Load(bytes);                  // AlertaException(FormatError) si es inválido
using var rs = graph.Restrictions([Restriction.Bloqueo(60, desde, hasta)], t);
var r = graph.RoutePoints(origen, destino, 5_000, RoutingAlgorithm.AStar, rs);
if (r.Status == RouteStatus.Ok) { /* r.Route!.Geometry, Traversed, Segments, CostMs, LengthCm */ }
// Origen/DestinoFueraDeRed: r.NearestCm = distancia al tramo más cercano (si hay)
var s = graph.Snap(punto, 2_000);                           // SnapStatus.Ok | FueraDeRed (NearestCm)
var celdas = graph.Accessibility(origenesOsm, puntos, 5_000, rs);   // resolución H3 9
var grupos = AlertaGraph.Dbscan(puntos, 15.0, 3);           // null = ruido
ulong celda = AlertaH3.Cell(-17.7834, -63.1821, 9);         // 0x898b221a42fffff; sin grafo
var disco = AlertaH3.GridDisk(celda, 1);                    // 7 celdas ordenadas; sin grafo
var (centro, contorno) = AlertaH3.CellBoundary(celda);      // centro y 6 vértices; sin grafo
var gi = AlertaStats.GiStar([(celda, 10.0), …], 1);         // Gi*: z y p por celda (null si no definidos)
```

`AlertaH3.Cell(lat, lon, resolution)` llama a `alerta_h3_cell`: redondea los grados a
10⁻⁷ (mitades lejos de cero, como `Coord::from_degrees`) y devuelve la celda H3 del
mismo `h3o` que usa el motor. Lanza `AlertaException` con `InvalidCoord` (latitud fuera
de ±90°, longitud fuera de ±180° o no finita) o `InvalidArgument` (resolución fuera de
0..15).

`AlertaH3.GridDisk(cell, k)` llama a `alerta_h3_grid_disk` y devuelve un
`IReadOnlyList<ulong>` con el disco H3 de radio `k` (la celda y sus vecinas a `k` pasos
o menos) en orden ascendente de índice: 7 celdas para `k = 1` (6 en un pentágono), 19
para `k = 2`. Hace la llamada doble (primero `cap = 0` para obtener el tamaño, luego con
el arreglo). Lanza `AlertaException` con `InvalidCell` si `cell` no es un índice H3
válido o `InvalidArgument` si `k` es negativo o mayor que `AlertaH3.GridDiskMaxK` (10).

`AlertaGraph` y `RestrictionSet` son seguros entre hilos; las restricciones solo valen
para el grafo que las creó (`AlertaErrorCode.GraphMismatch`).

```sh
cd engine && cargo build --release --locked -p alerta-ffi
dotnet test bindings/dotnet/AlertaCore.slnx
```

Para la imagen linux-x64 de la API, compilar `alerta-ffi` para
`x86_64-unknown-linux-gnu` y pasar `-p:AlertaNativeDir=<carpeta con libalerta_ffi.so>/`.

## Variables de entorno

```bash
# --- Compilación ---
# Carpeta con libalerta_ffi.{so,dylib} / alerta_ffi.dll que AlertaCore.Native copia a la salida (propiedad de MSBuild;
# también -p:AlertaNativeDir=…). Opcional; por defecto engine/target/release/. No es secreto.
export AlertaNativeDir=<ruta-a-engine/target/release/>

# --- Pruebas ---
# Carpeta de los casos de equivalencia V38 para AlertaCore.Tests. Opcional; por defecto engine/fixtures/equivalence
# (se busca subiendo desde la carpeta de la prueba). No es secreto.
export ALERTA_FIXTURES_DIR=<ruta-a-engine/fixtures/equivalence>
```
