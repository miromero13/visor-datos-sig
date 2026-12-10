# Ruteo híbrido de Alerta Cruceña (Etapa 4: PT-15, PT-16, PT-17, PT-63)

La API sirve el grafo vial de `alerta-core` (Rust, D43) por P/Invoke
(`engine/bindings/dotnet/AlertaCore`) y decide qué motor atiende cada ruta
(plan §5.2). Plan: secciones 5.2, Etapa 4, 7.1, 7.3, 7.5 y 8 de
`docs/fair/PLAN_IMPLEMENTACION_FERIA.md`; contrato:
`docs/fair/etapa-0/contrato-red-vial.md`.

## Tablas

`--migrate-database` ejecuta, en orden, `10_Asignaciones_Tracking.sql`,
`11_Red_Vial.sql`, `12_Ruteo.sql`, `13_cuentas.sql`, `14_Incidentes.sql`, `15_Notificaciones.sql`
y `16_Idempotencia_Incidentes.sql` (todos idempotentes), y los demás hasta
`28_Rutas_Sin_Ruta_Segura.sql` (T70, S32: admite el resultado `SinRutaSegura`).

| Tabla | Notas |
|---|---|
| `RedVialTramos` (script 11) | **Versionada por instantánea**: PK `(IdInstantanea, IdTramo)`. `alerta-build --load-db` ya no borra las instantáneas anteriores. La vigente es la del único `ArchivosGrafo` con `Vigente = 1` (vista `dbo.RedVialTramosVigentes`). Una base creada con la primera versión del script (PK solo en `IdTramo`) se migra sola al volver a ejecutarlo. |
| `RestriccionesTramo` (script 12) | `Bloqueo` o `Penalizacion` de un tramo de una instantánea (FK `(IdInstantanea, IdTramo)`), vigente si `Activa = 1` y `Desde ≤ t < Hasta` (UTC, segundos enteros; `Hasta` NULL = hasta darla de baja). `Factor` en milésimas (≥ 1000, solo `Penalizacion`). `IdIncidente` es el incidente que la creó; `14_Incidentes.sql` agrega `FK_RestriccionesTramo_Incidente`. |
| `RutasSolicitadas` (script 12) | Una fila por `POST /api/rutas`: `Fecha`, `Canal` (App, Web), `Motor` (osrm, grafo), `Resultado` (Ruta, SinRuta, FueraDeRed, SinRutaSegura; `VARCHAR(16)` desde el script 28) y `CeldaH3Origen` (H3 resolución 7). **Sin cuenta ni coordenadas exactas** (D37). |

### Recarga de la red y restricciones

`IdTramo = OsmWayId × 10 000 + parte` solo es estable dentro de un extracto. Al
cargar una instantánea nueva, `alerta-build` (en la misma transacción):

1. inserta los tramos de la nueva instantánea sin tocar los de las anteriores;
2. la deja vigente (`ArchivosGrafo.Vigente`);
3. **re-mapea** a la nueva instantánea cada restricción activa y no vencida cuyo tramo
   sigue igual (mismo `IdTramo`, mismo `IdNodoOrigen` y mismo `IdNodoDestino`);
4. informa cuántas re-mapeó y cuántas no (`restricciones re-mapeadas …; sin re-mapear …`).

Las que no se re-mapean quedan en la instantánea vieja: la API solo aplica las de la
instantánea del grafo cargado, así que hay que volver a validarlas: el equipo las ve en
`GET /api/restricciones/sin-remapear` y en `restriccionesSinRemapear` de la bandeja, y una
persona validadora las pasa a tramos vigentes o las da de baja con
`POST /api/restricciones/{id}/revalidar` (ver `incidentes.md`). Recargar la **misma** instantánea actualiza sus tramos y
borra los que ya no están, salvo los que tienen restricciones.

## Grafo en memoria (`GrafoVigenteService`)

- Al arrancar y cada `Ruteo__IntervaloRecargaSegundos` (60) lee `ArchivosGrafo`
  (`Vigente = 1`). Si hay un archivo vigente nuevo, lo lee de
  `Ruteo__DirectorioGrafo` + **nombre de archivo** de `ArchivosGrafo.Ruta`, verifica
  tamaño y SHA-256 contra `TamanoBytes` y `Suma`, lo carga con `alerta-core` y lo
  pone en servicio de forma atómica. Un archivo que no coincide nunca se carga y el
  grafo anterior sigue en servicio (queda en el log `AlertaGrafo`).
- Las solicitudes en curso siguen con el grafo que leyeron; el grafo reemplazado no se
  libera a mano (lo libera el finalizador de su `SafeHandle` cuando nadie lo usa).
- Las restricciones activas de la instantánea cargada viven en memoria y se
  reconstruyen desde `RestriccionesTramo` en cada recarga y después de cada cambio
  hecho con `RestriccionService`. Cuál aplica en cada momento lo decide el reloj
  (`Desde ≤ t < Hasta`).
- Sin grafo cargado, los endpoints de ruteo y consulta de tramos responden **503** con «El ruteo no está
  disponible: todavía no hay un grafo vial cargado. Volvé a intentar en unos
  minutos.» Nunca se responde con líneas rectas.

## Gestión de restricciones (`RestriccionService`, sin endpoint genérico)

`AgregarAsync(NuevaRestriccion)`, `ExpirarAsync(id)`, `ListarActivasAsync()`,
`ListarDeIncidenteAsync(id)`, `ExpirarDeIncidenteAsync(id)`, `ListarSinRemapearAsync()` y
`RevalidarAsync(id, tramos)` (re-validación de una sin re-mapear: agrega las nuevas con
`AgregarAsync` y después expira la vieja).
`IncidenteService` (Etapa 5) los usa al validar, resolver, expirar o renovar un incidente cuyo
tipo afecta el ruteo (D29, D39; ver `incidentes.md`).
`AgregarAsync` rechaza (`ArgumentException`) un tramo que no está en el grafo
cargado, una penalización con factor menor a 1000 o sin factor, un bloqueo con factor
y `Hasta ≤ Desde`; sin grafo cargado lanza `GrafoNoDisponibleException`. La
restricción se guarda contra la instantánea del grafo cargado. `ExpirarAsync` pone
`Activa = 0` y `FechaBaja`.

## Endpoints

| Método y ruta | Acceso | Respuestas |
|---|---|---|
| `POST /api/rutas` | Cuenta (`AlertaCuenta`; app o web con Google, D40), límite `por-cuenta` | 200 con el resultado; 400 cuerpo inválido; 401 sin sesión de Alerta (también con una sesión del módulo de agua); 409 `SinRutaSegura` (S32, C8: no se puede garantizar una ruta que evite los bloqueos vigentes; ver abajo); 429 límite; 503 sin grafo o si el motor falla. |
| `GET /api/grafo/vigente` | Cualquier cuenta de Alerta (`AlertaCuenta`, S32 C8: también ciudadanos, para calcular sin conexión), sin límite de tasa; 401 sin sesión (también con una del módulo de agua) | `{ idArchivoGrafo, idInstantanea, versionFormato, versionMotor, sha256, tamanoBytes, fechaInstantaneaOsm, fechaGeneracion }`; 503 sin grafo. |
| `GET /api/grafo/vigente/archivo` | Cualquier cuenta de Alerta (`AlertaCuenta`), límite `por-cuenta` (el único de las tres descargas, porque es el archivo pesado) | Los bytes del archivo cargado (`application/octet-stream`), `ETag: "<sha256>"`, `Cache-Control: private, no-cache`; `If-None-Match` con la misma suma → 304. |
| `GET /api/tramos/buscar?q=&lat=&lon=&limite=8` | Validador o Administrador (`AlertaValidador`) | S30 C2: `{ items: [{ idTramo, nombre, clase, longitudM, distanciaM, geometria, nivelSusceptibilidad, indiceSusceptibilidad, barrio }] }`. Tramos con nombre de la instantánea del grafo cargado cuyo `Nombre` contiene **todas** las palabras de `q` (sin distinguir mayúsculas ni acentos: `Latin1_General_CI_AI`; se usan hasta 10 palabras). Con `lat` y `lon` (juntos, WGS 84) van primero los más cercanos y `distanciaM` es la distancia en metros (geografía, 0,1 m); sin punto `distanciaM` es `null` y van por nombre. `limite` por defecto 8, entre 1 y 20 (un valor mayor se toma como 20). `geometria` = LineString GeoJSON del tramo en el grafo cargado (solo se devuelven tramos de ese grafo). `nivelSusceptibilidad` (`"alta"` = Alta o Muy alta, `"media"`, `"baja"` = Baja o Muy baja) e `indiceSusceptibilidad` (0 a 1) salen de la última versión de `SusceptibilidadTramo`; `null` sin dato. `barrio`: ver «Barrio de un tramo» (T64). 400 «Escribí al menos 2 letras del nombre de la calle.», «Indicá lat y lon juntos, en grados (WGS 84).»; 503 sin grafo o si la búsqueda falla. |
| `GET /api/restricciones/vigentes?desde=&geometria=` | Cualquier cuenta de Alerta (`AlertaCuenta`), sin límite de tasa: la Sala la recarga con cada evento de operación | `{ idArchivoGrafo, idInstantanea, sha256, desde, generadoEn, restricciones: [{ idTramo, tipo, factor, desde, hasta }] }` — sin datos personales: ni incidente, ni quién reportó o validó: las activas de la instantánea cargada que no terminaron en `desde` (ISO 8601; por defecto ahora), incluidas las que empiezan después. `factor` en milésimas (null en un bloqueo); `hasta` null = sin fin. Con `geometria=1` (o `true`) cada restricción trae además `geometria`: el LineString GeoJSON de su tramo (como en `GET /api/tramos`). 400 si `desde` no es una fecha o «geometria debe ser 1 (con la geometría de cada tramo) o 0.». |
| `GET /api/tramos?ids=<IdTramo>,<IdTramo>,…` | Validador, Cuadrilla (o Administrador) | `{ type: "FeatureCollection", idInstantanea, features: [{ type: "Feature", id: IdTramo, geometry: { type: "LineString", coordinates: [[lon, lat], …] }, properties: { idTramo, nombre, clase, longitudM, indiceSusceptibilidad, nivelSusceptibilidad, barrio } }], desconocidos: [IdTramo, …] }`: los tramos pedidos del grafo cargado (sin repetir, en el orden pedido); `desconocidos` = los que no están en esa instantánea. Hasta `Ruteo__MaxTramosPorConsulta` (200) ids. 400 «Indicá los tramos con ids=<IdTramo>,<IdTramo>,… (números enteros).», «Pedí hasta N tramos por consulta.»; 503 sin grafo. |
| `GET /api/tramos/area?bbox=minLon,minLat,maxLon,maxLat` | Validador o Administrador (`AlertaValidador`); 401 sin sesión, 403 sin el rol | GeoJSON con todos los tramos del grafo cargado que intersectan el rectángulo; ver contrato debajo. 400 si el `bbox` no es válido, 422 si se supera un límite de consulta, 503 sin grafo o si falla la lectura de los datos. |

### `POST /api/rutas`

```json
{
  "origen": { "lat": -17.7834, "lon": -63.1821 },
  "destino": { "lat": -17.8320, "lon": -63.1260 },
  "osrm": "<polilínea codificada> | { \"type\": \"LineString\", \"coordinates\": [[lon, lat], …] }",
  "osrmPrecision": 5,
  "canal": "App",
  "preferirGrafo": false
}
```

- `osrm` es opcional (5 = `polyline`, 6 = `polyline6`; también se acepta un
  `Feature` con geometría LineString). Sin `osrm` (OSRM no respondió, §5.2 paso 4)
  calcula el grafo.
- `preferirGrafo` es opcional (por defecto `false`): cuando es `true` y ambos extremos
  están dentro de la cobertura del grafo, calcula directo con `alerta-core` aunque se
  haya enviado `osrm` (que queda como respaldo fuera de cobertura).
- Cobertura: primero se ajusta origen y destino contra el grafo a `Ruteo__MaxAjusteMetros`
  (250) o menos. Si alguno queda fuera de cobertura y el cliente envió `osrm`, `RuteoHibrido`
  verifica si la geometría de OSRM entra a la red vial de Santa Cruz:
  - Si entra, calcula con Rust `alerta-core` todo el tramo dentro de cobertura (evitando todos
    los cortes y bloqueos vigentes) y cose el prefijo/sufijo de OSRM afuera, respondiendo
    `motor: "grafo"`, `resultado: "Ruta"`, `sinCoberturaIncidentes: true` y `coberturaParcial: true`
    (o `SinRuta` si el corredor dentro de Santa Cruz está completamente bloqueado). El tramo de
    grafo empieza en el primer punto de OSRM (muestreado cada 150 m) que se ajusta a un tramo libre;
    si ese punto cae sobre un tramo bloqueado, se pasa al tramo libre más cercano a
    `Ruteo__MaxAjusteMetros` o menos. Si un punto del prefijo o del sufijo de OSRM que queda afuera
    se ajusta a la red (está sobre un tramo bloqueado sin tramo libre cerca), la ruta cosida pasaría
    por el bloqueo: **409 `SinRutaSegura`**.
  - Si no se puede armar ningún tramo dentro de la red (nunca entra al grafo, o todos sus puntos en
    la red caen sobre tramos bloqueados), la línea de OSRM solo se responde si **no cruza ni
    recorre** ningún tramo con restricción vigente (la misma prueba de abajo): `motor: "osrm"`,
    `resultado: "Ruta"`, `sinCoberturaIncidentes: true`, `coberturaParcial: false`, `punto` y
    `nearest_cm`. Si la cruza: **409 `SinRutaSegura`**.
  - Sin `osrm` responde `FueraDeRed` (el cliente pide OSRM y vuelve a llamar con `osrm` y
    `preferirGrafo: true`).
- Dentro de cobertura y con `osrm`: si `preferirGrafo` no es `true` y la geometría
  **no cruza ni recorre** ningún tramo con restricción vigente responde `motor: "osrm"`
  con `sinCoberturaIncidentes: false`. Se mide en UTM 20S: un tramo cuenta como afectado
  si la ruta intersecta su interior (recortado 1 m en cada extremo para no disparar por
  solo compartir un nodo) o si un punto de su interior (recortado `mín(tol/3, 4 m)` en
  cada extremo) queda a `Ruteo__ToleranciaMetros` (15) o menos en la misma dirección
  (±30°).
- Si lo cruza o recorre, calcula con `alerta-core` (A*, mismo costo que Dijkstra) con
  todas las restricciones vigentes. Si el motor no pudo ajustar un extremo, la línea de OSRM
  enviada se responde solo si no cruza ninguna restricción vigente; si la cruza, **409
  `SinRutaSegura`**.

#### 409 `SinRutaSegura` (S32, contrato C8)

Ninguna respuesta 200 lleva una ruta sin comprobar: `motor: "grafo"` es una ruta de
`alerta-core` con todas las restricciones vigentes (o cosida con OSRM afuera de la red sin
pasar por ningún bloqueo) y `motor: "osrm"` es una línea de OSRM que `CruceRestricciones`
comprobó que no cruza ni recorre ninguna restricción vigente. Cuando no se puede garantizar
una ruta que evite los bloqueos, la API responde 409 `application/problem+json`:

```json
{ "title": "Conflict", "status": 409,
  "detail": "No pudimos calcular una ruta que evite las calles bloqueadas. Probá de nuevo en un momento.",
  "codigo": "SinRutaSegura" }
```

(más los campos estándar de problem+json que agrega ASP.NET Core).

El cliente no dibuja ninguna ruta y muestra `detail`. Se registra en `RutasSolicitadas` con
`Motor = grafo`, `Resultado = SinRutaSegura`. `SinRuta` (el grafo comprobó que no hay camino) y
`FueraDeRed` siguen como 200; los 503 (sin grafo, motor que falla) no cambian.

Respuesta (`data`; siempre con la fecha de la instantánea OSM del grafo cargado):

```json
{ "motor": "osrm", "resultado": "Ruta", "fechaInstantaneaOsm": "2026-12-07T21:21:35+00:00", "ruta": null, "sinCoberturaIncidentes": false }
{ "motor": "osrm", "resultado": "Ruta", "fechaInstantaneaOsm": "…", "ruta": null, "sinCoberturaIncidentes": true, "punto": "origen", "nearest_cm": <cm> }
{ "motor": "grafo", "resultado": "Ruta", "fechaInstantaneaOsm": "…", "sinCoberturaIncidentes": false,
  "ruta": { "geometria": { "type": "LineString", "coordinates": [[lon, lat], …] },
            "distanciaM": <metros>, "duracionS": <segundos>,
            "tramos": [{ "idTramo": <IdTramo>, "desdeNodo": <IdNodo>, "hastaNodo": <IdNodo> }] } }
{ "motor": "grafo", "resultado": "SinRuta", "fechaInstantaneaOsm": "…", "ruta": null, "sinCoberturaIncidentes": false }
{ "motor": "grafo", "resultado": "FueraDeRed", "fechaInstantaneaOsm": "…", "ruta": null, "sinCoberturaIncidentes": true,
  "punto": "origen", "nearest_cm": <cm> }
```

`distanciaM` incluye los tramos de acceso; `tramos` lista cada tramo recorrido con el
sentido de la arista (comparar con `IdNodoOrigen`/`IdNodoDestino`). `nearest_cm` es
null si no hay ningún tramo cerca.

### Geometría de los tramos

`GET /api/tramos`, `GET /api/tramos/area`, `?geometria=1` en restricciones y
`tramosSugeridosGeometria` del detalle de un incidente leen la geometría del **archivo de grafo cargado** (`GrafoGeometria`): nodo de origen,
vértices intermedios y nodo de destino de la primera arista del tramo en el archivo. Así es
siempre la instantánea con la que rutea la API, sin consultar `RedVialTramosVigentes`. En
un tramo de doble sentido la línea va en el sentido de esa arista, no necesariamente de
`IdNodoOrigen` a `IdNodoDestino`.

**Metadatos de tramo.** En las consultas por ids y por área y en
`tramosSugeridosGeometria`, cada `Feature` conserva `id`, `geometry` y
`properties.idTramo`. Sus propiedades agregan `nombre`, `clase` (clase OSM),
`longitudM` (metros), `indiceSusceptibilidad` (0 a 1, índice AHP, no una predicción)
y `nivelSusceptibilidad` (`"alta"`, `"media"`, `"baja"`, como en la búsqueda).
Nombre, clase y largo salen de `RedVialTramos`; el índice y nivel, de la última versión
de `SusceptibilidadTramo` **de esa instantánea** (mayor fecha de carga; desempate por
versión, descendente). Son `null` cuando no hay dato: no se inventa un nombre ni se
busca en otra instantánea o en una versión previa del modelo.
Si una reconstrucción reemplazó las filas de un archivo que la API aún tiene en memoria,
sus metadatos se omiten cuando no se puede verificar que siguen correspondiéndole.
Las lecturas por ids y del detalle conservan la geometría con metadatos `null` si el
enriquecimiento falla; las restricciones no cambian su formato.

**Barrio de un tramo (T64, D5).** `properties.barrio` (y `barrio` de cada ítem de
`GET /api/tramos/buscar`) es el `Nombre` del nodo OSM `place=suburb/neighbourhood/quarter`
de `BarriosOsm` (script 26) **más cercano a la línea del tramo**, de la misma instantánea
(`IdInstantanea`) que el grafo cargado, a **1500 m o menos** (distancia geodésica con
`geography`; constante `BarriosOsm.MaxDistanciaM`; empate: menor `OsmId`). Es `null` si esa
instantánea no tiene carga en `BarriosOsmCarga`, si no hay ningún lugar a 1500 m o menos, o
si el tramo no tiene metadatos. No es un polígono administrativo: es el lugar OSM más
cercano (© colaboradores de OpenStreetMap, ODbL). Se calcula en la misma consulta en lote
de los metadatos, con la misma verificación de archivo, y un prefiltro plano de 0,0272°
(válido hasta 60° de latitud) antes de la distancia geodésica.

#### Consulta por área (Sala)

- Enviá un único `bbox` de hasta 128 caracteres: cuatro números finitos en grados
  WGS 84, con punto decimal y en orden `minLon,minLat,maxLon,maxLat`. Ambos mínimos
  deben ser menores que sus máximos; longitudes de −180 a 180 y latitudes de −90 a 90,
  sin cruce del antimeridiano. Ancho y alto de hasta **0.05°** cada uno.
- Respuesta `200`: `{ data: { type: "FeatureCollection", idInstantanea, idArchivoGrafo, features: [...] }, meta: { completo: true } }`.
  El borde cuenta como intersección, incluso si los dos extremos del tramo quedan fuera.
  La línea se devuelve completa, sin recorte. Un tramo aparece una sola vez, en orden
  ascendente por `idTramo`. Sin intersecciones: `features: []` con `completo: true`.
  Para combinar recuadros, deduplicá por `idTramo` solo mientras coincidan
  `idInstantanea` e `idArchivoGrafo`; si cambia alguno, descartá la selección anterior.
- Límites: hasta `Ruteo__MaxTramosPorConsulta` resultados (200 por defecto; configurable
  de 1 a 5000), 50.000 vértices en la respuesta y 200.000 vértices de líneas candidatas
  del índice. Si se supera cualquiera, **422 sin datos parciales**: achicá o dividí el
  recuadro. El índice espacial se construye con cada grafo cargado; los metadatos se
  consultan en un solo lote, con 5 s de timeout del comando SQL. Cancelar la solicitud
  cancela la consulta.
- Errores (`application/problem+json`, campo `detail`):
  - 400: «Indicá un bbox en grados WGS 84 (minLon,minLat,maxLon,maxLat), de hasta 0.05° por lado.»
  - 422: «El área supera el límite de consulta. Reducí el bbox y volvé a intentar.»
  - 503: el mensaje de grafo no cargado de arriba, o «No se pudieron consultar los datos de los tramos del área. Volvé a intentar en unos minutos.»

Errores 400 de `POST /api/rutas` (`detail`): «Indicá el origen y el destino con lat y lon.», «Indicá el
canal: App o Web.», «osrmPrecision debe ser 5 o 6.», «La geometría de OSRM no es
válida: mandá una polilínea codificada o un LineString GeoJSON.»

### Celda H3 del origen

`CeldaH3Origen` sale de `IH3Indexer.Cell(lat, lon, 7)`. La implementación registrada es
`NativeH3Indexer`, que llama a `alerta_h3_cell` de `alerta-ffi` (h3o, el mismo H3 del motor), así que la
API, el navegador y Android calculan la misma celda. Coordenadas o resolución inválidas dan `null` y la
columna queda NULL, sin hacer fallar la ruta.

## Configuración en producción (solo nombres)

- `Ruteo__DirectorioGrafo`: carpeta del volumen `alerta-grafo-data` (imagen: `/app/grafo`, solo lectura).
- Opcionales: `Ruteo__ToleranciaMetros` (15), `Ruteo__MaxAjusteMetros` (250),
  `Ruteo__IntervaloRecargaSegundos` (60), `Ruteo__MaxTramosPorConsulta` (200; de 1 a 5000:
  tramos por `GET /api/tramos`, por área y por re-validación), `RateLimits__PorCuenta__PermitLimit`,
  `RateLimits__PorCuenta__WindowSeconds`.
- Publicar un grafo: `alerta-build --load-db --published-path <archivo>.graph` y copiar
  el archivo al volumen con ese nombre; la API lo toma en la próxima recarga.

## Biblioteca nativa

- Imagen: la etapa `native` de `backend/Dockerfile` compila `alerta-ffi` para
  linux-x64 y `dotnet publish -p:AlertaNativeDir=/native/` deja `libalerta_ffi.so`
  junto a `VisorDatosSig.Api.dll`. La API sigue corriendo como uid 10001.
- Local y pruebas: `cd engine && cargo build --release --locked -p alerta-ffi`
  (macOS: `libalerta_ffi.dylib`); el proyecto la copia desde `engine/target/release/`.

## Pruebas

- Sin SQL Server, con la biblioteca nativa real y los grafos sintéticos de
  `engine/fixtures/equivalence`: `RuteoEndpointTests` (V3, V11, V18, V33, ETag,
  503, permisos, RutasSolicitadas), `RuteoRutaSeguraTests` (S32, C8: 409 `SinRutaSegura`,
  desvío cosido cuando OSRM entra a la red y recorre un bloqueo, descargas para cualquier
  cuenta), `RutasSinRutaSeguraScriptTests` (script 28), `GrafoVigenteServiceTests` (SHA-256, recarga
  en caliente, gestión de restricciones, geometría, UTM 20S, polilíneas),
  `TramosGeometriaTests` (metadatos, intersección, límites, autorización, cancelación y recarga) y `RuteoScriptTests`.
- Con SQL Server en contenedor (solo CI): `SqlRuteoRepositoryTests`, `SqlSalaRepositoryTests`
  (lote de metadatos por archivo e instantánea, `OPENJSON`, compatibilidad 130 o superior) y, en Rust,
  `engine/alerta-build/tests/sqlserver.rs` (carga versionada y re-mapeo).
- Datos reales (V20, local, sin base): con `ALERTA_SMOKE_GRAPH=<santa-cruz.graph>`,
  `Real_santa_cruz_graph_routes_plaza_to_plan_3000_through_pinvoke_V20` carga el grafo
  con `GrafoVigenteService` y mide la ruta Plaza → Plan 3000 por P/Invoke.
