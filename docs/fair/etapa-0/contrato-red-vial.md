# Contrato de datos de la red vial (PT-02)

Etapa 0 del plan (`docs/fair/PLAN_IMPLEMENTACION_FERIA.md`, sección 7.1). Este contrato fija lo que comparten `alerta-build`, `alerta-core`, la API, el navegador y la app Android. Cualquier cambio sube `VersionFormato` y se registra en la sección 15 del plan.

## 1. Fuente

| Tema | Regla |
|---|---|
| Extracto | `bolivia-latest.osm.pbf` de Geofabrik, el mismo que usa `map-server/scripts/prepare-osrm.sh` para OSRM. |
| Integridad | Se verifica el MD5 publicado por Geofabrik y se guarda el SHA-256 en `InstantaneasOsm.Suma`. |
| Fecha | `osmosis_replication_timestamp` del encabezado del `.pbf`; si falta, la fecha de publicación de Geofabrik. Se guarda en `InstantaneasOsm.FechaExtracto`. |
| Área | Área metropolitana de Santa Cruz de la Sierra. Por defecto, el rectángulo sur −17.86, oeste −63.24, norte −17.72, este −63.10 (el de `docs/fair/mapas-osm/ciudad.json`), ampliable por configuración de `alerta-build`. Se guarda en `AreaCobertura`. |
| Zona de validación en campo | Plan 3000: sur −17.852, oeste −63.148, norte −17.812, este −63.103. Se guarda en `ZonasValidacionCampo`. |

## 2. Qué se importa

| Elemento OSM | Destino |
|---|---|
| `highway` transitable en auto: `motorway`, `trunk`, `primary`, `secondary`, `tertiary`, `unclassified`, `residential`, `living_street`, `service` y sus `_link` | `RedVialTramos` |
| Se excluyen: `footway`, `path`, `cycleway`, `steps`, `pedestrian`, `track`, `construction`, `proposed`, `access=no|private`, `area=yes` | — |
| `amenity=hospital|clinic|fire_station|police` (nodos y polígonos; el polígono se reduce a su centroide) | `Servicios` |
| `waterway=canal|drain|ditch` | `RedDrenaje` |

## 3. Topología

- **Nodos:** solo los nodos OSM que son extremo de vía o compartidos por dos o más vías transitables. `IdNodo` es el ID de nodo OSM.
- **Tramos:** cada vía se parte en esos nodos. Un tramo conserva la geometría intermedia completa.
- **Puentes y túneles:** no se conectan con la vía que cruzan salvo que compartan un nodo OSM.
- **Sentido:** `oneway=yes|true|1` → solo origen→destino; `oneway=-1` → solo destino→origen; `junction=roundabout` implica sentido único; el resto, doble sentido.
- **Capa:** `layer` entero; por defecto 0.
- **Estabilidad de `IdTramo`:** `IdTramo = OsmWayId × 10 000 + parte` solo es estable dentro de un mismo extracto. Por eso en SQL Server los tramos se guardan por instantánea (`RedVialTramos`, clave `IdInstantanea, IdTramo`) y las restricciones apuntan a `(IdInstantanea, IdTramo)`; al cargar un extracto nuevo se re-mapean las que caen en un tramo igual (mismo `IdTramo` y mismos nodos). Es una regla de almacenamiento: no cambia el archivo de grafo ni `VersionFormato`.

## 4. Pesos y unidades (enteros, para resultados idénticos en todos los destinos)

| Magnitud | Unidad y tipo |
|---|---|
| Coordenadas | Grados × 10⁷ en `i32` (la precisión nativa de OSM). En SQL Server se guardan como `geometry` SRID 4326. |
| Longitud | Centímetros en `u32`, medida en UTM 20S (EPSG:32720). |
| Tiempo de recorrido | Milisegundos en `u32` = longitud / velocidad, redondeado hacia arriba. |
| Velocidad | `maxspeed` si existe y es numérico (km/h); si no, la velocidad por defecto de la clase (tabla configurable de `alerta-build`, valores iniciales: motorway 80, trunk 70, primary 50, secondary 40, tertiary 35, unclassified 30, residential 25, living_street 10, service 15, `_link` = clase base). |
| Penalización | Factor en milésimas (`u32`; 1000 = sin cambio). Costo penalizado = costo × factor / 1000, redondeado hacia arriba. |
| Bloqueo | La arista no se recorre mientras la restricción esté vigente. |
| Vigencia | Segundos Unix en `i64`; una restricción aplica si `desde ≤ t < hasta`. |

**Desempate determinista:** ante costos iguales, gana el nodo con menor índice interno; los índices internos se asignan ordenando los `IdNodo` OSM de menor a mayor. Así .NET, WebAssembly y Android devuelven exactamente la misma ruta (V38).

## 5. Archivo de grafo

- Formato binario little-endian, versionado (`VersionFormato`), con encabezado mágico, CSR (`offsets`, `destinos`, `costos`, `longitudes`, `IdTramo`), coordenadas de nodos y metadatos (fecha OSM, suma del `.pbf`, versión del motor).
- Lo escribe `alerta-build`; lo leen `alerta-core` en la API, el navegador y Android. Su SHA-256 y tamaño se registran en `ArchivosGrafo`.
- El detalle byte a byte vive en `engine/alerta-core/FORMAT.md`, junto al código que lo lee.

## 6. Ajuste a la red

- Un punto se ajusta al tramo más cercano (R-tree) midiendo en UTM 20S.
- Distancia máxima configurable; por encima se responde `FueraDeRed`.
- La ruta incluye el tramo de acceso desde el punto ajustado hasta el nodo y su longitud cuenta en la distancia informada.

## 7. Hexágonos

- H3 resolución 9 para accesibilidad y población (aprox. 0,1 km² por celda); resolución 7 para métricas de rutas solicitadas (`RutasSolicitadas.CeldaH3Origen`, D37).

## 8. Cómo se aprueba

Ilse Romero y Luis Janco revisan este archivo en el PR de la Etapa 0. La aprobación queda en el PR.
