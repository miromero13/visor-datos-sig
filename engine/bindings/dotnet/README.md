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
```

`AlertaGraph` y `RestrictionSet` son seguros entre hilos; las restricciones solo valen
para el grafo que las creó (`AlertaErrorCode.GraphMismatch`).

```sh
cd engine && cargo build --release --locked -p alerta-ffi
dotnet test bindings/dotnet/AlertaCore.slnx
```

Para la imagen linux-x64 de la API, compilar `alerta-ffi` para
`x86_64-unknown-linux-gnu` y pasar `-p:AlertaNativeDir=<carpeta con libalerta_ffi.so>/`.
