# Análisis espacial de Alerta Cruceña (Etapa 9: E9.1 a E9.3, T25)

Accesibilidad a hospitales y bomberos por hexágono H3, escenarios de la Mesa de escenarios,
concentración de reportes (Getis-Ord Gi*) e índice de susceptibilidad a anegamiento por
tramo. Plan: `docs/fair/PLAN_IMPLEMENTACION_FERIA.md` (§6 Etapa 9, §7.5, §8; D8, D26, D29,
D37, D39, D43). La alerta de lluvia (E9.4) es de T26 y no está aquí.

Código: `Application/Services/Analisis/` (`AnalisisEndpoints`, `AccesibilidadService`,
`DatosAnalisis`, `SqlAnalisisRepositories`). Todo el cálculo espacial corre en `alerta-core`
por P/Invoke (`alerta-ffi`): Dijkstra multiorigen, celdas H3, contorno de celda y Gi*.

## Tablas (`ScriptDatabase/18_Analisis.sql`)

El script es idempotente (crea solo lo que falta, no toca filas) y lo corre
`DatabaseScriptRunner` después de `16_Idempotencia_Incidentes.sql` (el 17 es de cuadrillas y
el 19 queda para `AlertasLluvia`, T26).

| Tabla | Contenido |
|---|---|
| `Servicios` (de `11_Red_Vial.sql`) | Se agregan `Fuente NVARCHAR(300)` y `FechaFuente DATETIME2(0)`. La accesibilidad usa solo `Tipo` = `Hospital` y `Bomberos`. |
| `Hexagonos` | Población por celda H3 de resolución 9 (`IdHex` BIGINT = índice H3 de h3o), `FuentePoblacion`, `FechaFuente` (WorldPop R2025A, D26/P3). |
| `SusceptibilidadTramo` | Índice AHP por `(IdInstantanea, IdTramo, VersionModelo)`, `Clase`, valores y puntajes de cada variable, `Fuente`, `FechaModelo`. |
| `EscenariosAccesibilidad` | Escenario guardado: `Tipo` (Base, Actual, Simulado), `Nombre`, `Fecha` (guardado), `Instante` (evaluado), `IdArchivoGrafo`/`IdInstantanea`/`SumaGrafo`, `SumaServicios` (SHA-256 del conjunto de servicios), `MaxAjusteM`, `Tramos` (JSON), `Resumen` (JSON por tipo de servicio), `DuracionCalculoMs`. Sin cuenta: quién lo guardó va solo a la auditoría. |
| `ResultadosAccesibilidad` | `(IdEscenario, TipoServicio, IdHex)` → `CostoMs` y `Minutos` (redondeados hacia arriba); NULL = sin ruta. Se borran con su escenario. |

## Carga de datos (paso humano en producción)

Nada se inventa (S5): sin servicios cargados la lista pública queda vacía y lo dice; sin
población el indicador queda vacío; sin índice cargado la susceptibilidad lo dice.

1. **Esquema:** `dotnet run --project backend/VisorDatosSig.Api -- --migrate-database` (o
   solo `18_Analisis.sql`).
2. **Servicios reales de OpenStreetMap** con `alerta-build` (ver
   `engine/alerta-build/README.md`). La importación del grafo (`--load-db`) ya carga
   `Servicios` y, con el script 18 aplicado, llena `Fuente` y `FechaFuente`. Para recargar
   solo hospitales y bomberos:

   ```bash
   ALERTA_BUILD_SQLSERVER='Server=tcp:HOST,1433;Database=VisorDatosSIG;User Id=…;Password=…;TrustServerCertificate=true' \
     cargo run --release -p alerta-build -- servicios \
       --input bolivia-latest.osm.pbf --output servicios.geojson --load-db
   ```

   Corrida real (2026-12-09, extracto Geofabrik `bolivia-latest.osm.pbf` con instantánea
   **2026-12-07T21:21:35Z**, rectángulo del contrato): **57 hospitales** (13 nodos, 44
   polígonos) y **6 cuarteles de bomberos** (2 nodos, 4 polígonos), en 4,6 s; 5 sin nombre en
   OSM. `Fuente` = «© colaboradores de OpenStreetMap (ODbL), Geofabrik
   bolivia-latest.osm.pbf», `FechaFuente` = la instantánea. Un mismo hospital mapeado como
   nodo y como polígono contaría dos veces: revisar en OSM (a verificar).
3. **Población y susceptibilidad** desde `analysis/` (ver `analysis/README.md`, «Carga en SQL
   Server»): `python -m alerta_analysis carga-sql poblacion|susceptibilidad --ruta-csv
   <ruta en el servidor>` imprime el comando `sqlcmd` con las variables tomadas del JSON de
   la salida (suma del `.pbf`, fecha y fuente del modelo); el equipo lo ejecuta.

La API lee `Servicios`, `Hexagonos` y `SusceptibilidadTramo` y los guarda en memoria
`Analisis__RecargaDatosSegundos` (300 s): una carga nueva se ve a más tardar en ese plazo.

## Accesibilidad (E9.1)

- Unidad: celdas H3 de resolución 9 que contienen nodos del grafo vigente (2047 en Santa
  Cruz; `Hexagonos` tiene 2257 celdas con centro en el rectángulo: las que no tienen calles
  no reciben minutos y su población se informa aparte).
- Orígenes: cada hospital o cuartel se ajusta a la red con `Ruteo__MaxAjusteMetros` (250 m,
  lo mismo que `POST /api/rutas` y la Mesa). Uno más lejos queda fuera del cálculo y se
  informa (`serviciosFueraDeRed`, `idsServiciosFueraDeRed`).
- Dijkstra multiorigen de `alerta-core` con costos enteros en ms; por celda, el mínimo
  sobre sus nodos; minutos = `⌈ms / 60000⌉`.
- Escenarios:
  - **Base:** sin restricciones.
  - **Actual:** las restricciones vigentes ahora de la instantánea cargada (bloqueos D29 y
    penalizaciones D39), las mismas que usa `POST /api/rutas`.
  - **Simulado:** exactamente los tramos que manda la Mesa (las vigentes que la Mesa copió
    más las agregadas a mano), en el instante indicado (por defecto ahora).
- **Caché:** Base por (SHA-256 del grafo, conjunto de servicios) y Actual por (SHA-256 del
  grafo, conjunto de servicios, restricciones en vigor: id, tramo, tipo y factor). Cambia
  cualquiera (grafo nuevo, servicios recargados, restricción agregada, vencida o dada de
  baja) y se recalcula en la siguiente consulta. Simulado no se guarda en caché. Cada cálculo
  queda en el log (`AlertaAccesibilidad: escenario … calculado en N ms`) y la respuesta trae
  `calculo: { ms, enCache, calculadoEn }`.
- **Tiempos medidos** (2026-12-09, macOS, grafo real de Santa Cruz 30 056 nodos / 74 871
  aristas, servicios reales, enlace .NET con P/Invoke, mediana de 11): Base hospitales
  (57) **2,99 ms**, Base bomberos (6) **2,52 ms**, Simulado con un tramo bloqueado para los
  dos tipos **5,68 ms**; 2047 celdas, 9 sin ruta (componentes de la red sin conexión).
- **Umbral de población:** `Analisis__UmbralMinutos` **no tiene valor por defecto** (el plan
  pide un umbral configurable y justificado; S5 prohíbe cifras inventadas) y solo se aplica
  junto con `Analisis__UmbralJustificacion`. Sin ellos `umbral.minutos` y
  `umbral.poblacionSobreUmbral` son null y `umbral.nota` lo explica. Con ambos y la
  población cargada: `poblacionSobreUmbral` (celdas con minutos > umbral), `poblacionSinRuta`
  (celdas sin servicio alcanzable) y `poblacionSinDato` (celdas de `Hexagonos` sin nodos de la
  red), siempre sobre toda el área, no solo el `bbox`.

### Respuesta de accesibilidad (`data`)

Ejemplo con el grafo sintético de las pruebas (`grilla`):

```json
{
  "escenario": "Actual", "idEscenario": null, "servicio": "Hospital", "instante": "…",
  "hexagonos": { "type": "FeatureCollection", "features": [
    { "type": "Feature", "id": "898b221a093ffff",
      "geometry": { "type": "Polygon", "coordinates": [[[lon, lat], …]] },
      "properties": { "idHex": "898b221a093ffff", "costoMs": 38157, "minutos": 1,
                      "costoMsBase": 38157, "minutosBase": 1, "diferenciaMinutos": 0, "poblacion": 120.5 } } ] },
  "resumen": { "celdas": 7, "celdasSinRuta": 0, "serviciosEnRed": 1, "serviciosFueraDeRed": 0, "idsServiciosFueraDeRed": [] },
  "umbral": { "minutos": null, "justificacion": null, "poblacionSobreUmbral": null, "poblacionSinRuta": null, "poblacionSinDato": null, "nota": "No hay un umbral configurado …" },
  "fuentes": {
    "servicios": { "fuente": "© colaboradores de OpenStreetMap (ODbL), Geofabrik bolivia-latest.osm.pbf", "fecha": "2026-12-07T21:21:35+00:00" },
    "red": { "fuente": "© colaboradores de OpenStreetMap (ODbL); grafo vial de alerta-build", "fecha": "2026-12-07T21:21:35+00:00", "idArchivoGrafo": 1, "sha256": "…" },
    "poblacion": { "fuente": "WorldPop R2025A …", "fecha": "2025-09-01" },
    "restricciones": { "fuente": "Bloqueos y penalizaciones vigentes …", "cantidad": 2, "instante": "…" } },
  "calculo": { "ms": 2.99, "enCache": false, "calculadoEn": "…" }
}
```

`idHex` va como texto hexadecimal (un entero de 64 bits no cabe en un número de
JavaScript). `poblacion` es null si la celda no está en `Hexagonos`; `fuentes.poblacion` es
null si no hay población cargada. `diferenciaMinutos` = minutos − minutos base (null si
alguno es null).

## Endpoints

| Método y ruta | Acceso | Respuesta |
|---|---|---|
| `GET /api/public/servicios` | Anónimo; límite por IP `RateLimits__Publico__*` (T30) | `{ items: [{ id, tipo, nombre, lat, lon, fuente, fecha, osm }], fuente, fecha, nota }`: hospitales y bomberos con fuente y fecha (D8). La forma de cada ítem es la `ServicioEmergencia` de la web (`FuenteServicios` de la Mesa). Sin servicios: `items: []` y `nota`. |
| `GET /api/public/accesibilidad?servicio=&bbox=` | Anónimo; límite por IP `RateLimits__Publico__*` (T30) | Escenario **Actual** con diferencia contra la base, población por hexágono si está cargada, fuente y fecha (D8). `servicio` = `Hospital` o `Bomberos` (obligatorio); `bbox` = `minLon,minLat,maxLon,maxLat` (opcional; filtra por centro de celda). |
| `GET /api/analisis/accesibilidad?escenario=&servicio=&bbox=` | Validador, Administrador | `escenario` = `Base`, `Actual` (por defecto) o el número de un escenario guardado. Para uno guardado lee `ResultadosAccesibilidad` y compara con la base vigente solo si el grafo y los servicios son los mismos (`comparacionBase` lo dice). 404 «El escenario no existe.». |
| `POST /api/analisis/escenarios` | Validador, Administrador; límite `RateLimits__PorCuenta__*` | Calcula y guarda un escenario **Simulado**; 201 con `Location: /api/analisis/accesibilidad?escenario={id}&servicio=Hospital` y `{ escenario, resultados: { Hospital: { hexagonos, resumen }, Bomberos: {…} }, calculo }`. Auditoría `AlertaEscenarioGuardado` (cuenta, id, tramos, ms). |
| `GET /api/analisis/escenarios` | Validador, Administrador | Los últimos `Analisis__MaxEscenarios` (100): `{ id, tipo, nombre, fecha, instante, cantidadTramos, grafo, calculoMs }`. |
| `GET /api/analisis/concentracion?desde=&hasta=&categoria=&tipo=` | Validador, Administrador | Gi* (ver abajo). |
| `GET /api/analisis/susceptibilidad?bbox=` | Validador, Administrador | Índice por tramo (ver abajo). |

Errores con ProblemDetails (voseo): 400 «Indicá el servicio: Hospital o Bomberos.»,
«bbox debe ser minLon,minLat,maxLon,maxLat en grados (WGS 84).», «escenario debe ser Base,
Actual o el número de un escenario guardado.»; 503 sin grafo (el mismo mensaje del ruteo) o
si falla SQL Server («El análisis no está disponible. Volvé a intentar en unos minutos.»;
el detalle solo va al log `AlertaAnalisis`). Sin sesión 401; un ciudadano o una cuadrilla
reciben 403 en `/api/analisis/*`.

### `POST /api/analisis/escenarios`

Mismos tramos y opciones que la Mesa (`TramoEscenario` de la web) y que `POST /api/rutas`:

```json
{
  "nombre": "Corte en la avenida (opcional, hasta 120 caracteres)",
  "instante": "2026-12-09T15:00:00Z",
  "tramos": [
    { "idTramo": 7534139290001, "tipo": "Bloqueo", "factor": null },
    { "idTramo": 7534139290002, "tipo": "Penalizacion", "factor": 2000,
      "desde": "2026-12-09T12:00:00Z", "hasta": "2026-12-10T12:00:00Z" }
  ]
}
```

- `factor` en milésimas (≥ 1000; 2000 = el doble de tiempo) solo en una penalización; un
  bloqueo no lleva factor. Sin `desde`/`hasta` el tramo vale siempre (como los agregados a
  mano en la Mesa, `desde 0` hasta `Number.MAX_SAFE_INTEGER`).
- Hasta `Ruteo__MaxTramosPorConsulta` (200) tramos. Un `IdTramo` que no está en el grafo
  vigente da 400 con la lista; nada se guarda.
- `instante` se redondea al segundo (el motor evalúa la vigencia en segundos Unix).

**V40 (lado API):** `AccesibilidadEquivalenciaTests` guarda por la API el escenario de la
consulta `accesibilidad-simulado` de `engine/fixtures/equivalence/grilla.json` (dos
servicios, un bloqueo y una penalización, ajuste de 250 m) y exige los mismos costos por celda
que `alerta-core`, que reproducen también .NET, WebAssembly (la Mesa) y Android. Falta la
comparación en vivo desde el navegador (T27).

## Concentración de reportes (E9.2)

- Conteo de reportes por celda H3 de resolución 9 (`Incidentes.CeldaH3`) con
  `desde ≤ FechaReporte < hasta` (obligatorios, ISO 8601), sin los `Rechazado` ni
  `Fusionado`; filtros opcionales `categoria` (AguaDrenaje, TransitoVias, ServiciosLimpieza,
  Riesgo) y `tipo` (IdTipo).
- Área de estudio: las celdas con población (`Hexagonos`) o con nodos de la red; las que no
  tienen reportes cuentan con 0. Los reportes de celdas fuera del área se informan en
  `reportesFueraDelArea`.
- Gi* de `alerta-core` con pesos binarios de `Analisis__GiAnillos` (1) anillos H3 y valor p
  bilateral; se devuelven las celdas con `p < Analisis__GiAlfa` (0,05), ordenadas por z, con
  `concentracion` = `Alta` (z > 0) o `Baja` (z < 0). Sin corrección por comparaciones
  múltiples (lo dice `metodo`).
- `aviso`: las zonas muestran dónde se agrupan los reportes; **no indican causa**. La web no
  debe presentarlas como causa ni como zonas de riesgo.

```json
{ "desde": "…", "hasta": "…", "categoria": "TransitoVias", "idTipo": null, "anillos": 1, "alfa": 0.05,
  "celdasAnalizadas": <celdas del área>, "reportes": <n>, "reportesFueraDelArea": <n>,
  "zonas": { "type": "FeatureCollection", "features": [{ "type": "Feature", "id": "898b221a42fffff",
    "geometry": { "type": "Polygon", … },
    "properties": { "idHex": "898b221a42fffff", "reportes": <n>, "vecinos": 7, "z": <z>, "p": <p>, "concentracion": "Alta" } }] },
  "metodo": "…", "aviso": "…", "nota": null }
```

## Susceptibilidad por tramo (E9.3)

- `bbox` obligatorio. Devuelve los tramos del grafo vigente cuya envolvente toca el `bbox`
  y que tienen índice en `SusceptibilidadTramo` para la **instantánea cargada** (la versión
  del modelo cargada última), con la geometría del archivo de grafo (como `GET /api/tramos`).
  Más de `Analisis__MaxTramosSusceptibilidad` (5000) tramos → 400 «acercá el mapa».
- `{ idInstantanea, versionModelo, fuente, fechaModelo, clases, tramos: FeatureCollection
  (properties: idTramo, indice, clase, versionModelo), nota }`. Se presenta como **índice de
  susceptibilidad**, relativo a esta ciudad; la API nunca lo llama pronóstico ni predicción.
- Sin índice para la instantánea vigente (por ejemplo, después de cargar un grafo nuevo:
  `IdTramo` solo vale para su extracto) `versionModelo` es null y `nota` pide volver a cargar.

## Configuración

Todas opcionales; la API arranca sin ellas.

| Variable (forma `Seccion__Clave`) | Por defecto | Significado |
|---|---|---|
| `Analisis__UmbralMinutos` | **sin valor** | Minutos al servicio más cercano por encima de los cuales la población de un hexágono cuenta en el indicador. Sin valor (o sin justificación) el indicador es null. |
| `Analisis__UmbralJustificacion` | sin valor | Fuente o razón del umbral (texto que devuelve la API). El umbral solo se aplica con ella. |
| `Analisis__GiAnillos` | `1` | Anillos H3 de la vecindad de Gi* (1..10). |
| `Analisis__GiAlfa` | `0.05` | Nivel de significación de las celdas Gi* informadas (0 < α ≤ 0,5). |
| `Analisis__RecargaDatosSegundos` | `300` | Cuánto se guardan en memoria servicios, población y susceptibilidad leídos de SQL Server (1..86400). |
| `Analisis__MaxTramosSusceptibilidad` | `5000` | Tramos máximos por consulta de susceptibilidad (1..50000). |
| `Analisis__MaxEscenarios` | `100` | Escenarios guardados que lista `GET /api/analisis/escenarios` (1..1000). |

```bash
# Análisis espacial (Etapa 9). Todas opcionales.
Analisis__UmbralMinutos=            # sin valor por defecto: sin umbral el indicador de población es null
Analisis__UmbralJustificacion=      # fuente o razón del umbral; obligatoria para aplicarlo
Analisis__GiAnillos=1               # anillos H3 de la vecindad de Gi* (1..10)
Analisis__GiAlfa=0.05               # nivel de significación de Gi* (0 < α ≤ 0.5)
Analisis__RecargaDatosSegundos=300  # caché de Servicios, Hexagonos y SusceptibilidadTramo
Analisis__MaxTramosSusceptibilidad=5000
Analisis__MaxEscenarios=100
```

Usa además las de otros módulos: `ConnectionStrings__MigrationDb` (SQL Server),
`Ruteo__DirectorioGrafo` y `Ruteo__MaxAjusteMetros` (ajuste de los servicios a la red),
`Ruteo__MaxTramosPorConsulta` (tramos por escenario) y `RateLimits__PorCuenta__PermitLimit` /
`RateLimits__PorCuenta__WindowSeconds` (límite de `POST /api/analisis/escenarios`). Los
endpoints públicos no tienen límite por cuenta: tienen el límite por IP de cliente
`RateLimits__Publico__PermitLimit` / `RateLimits__Publico__WindowSeconds` (300 cada 60 s, T30;
ver `seguridad.md`), como `GET /api/public/incidentes`; Base y Actual salen de la caché
mientras no cambien grafo, servicios o restricciones.

## Pruebas

- `AnalisisEndpointTests`: matriz de acceso, fuente y fecha en las respuestas públicas,
  diferencia contra la base, `bbox`, caché e invalidación al cambiar restricciones, umbral
  nulo sin configuración o sin justificación, guardado y lectura de escenarios, validación de
  tramos, forma de Gi* y su aviso, susceptibilidad sin la palabra «predicción». Grafo
  sintético `grilla` de `engine/fixtures/equivalence` con la biblioteca nativa real.
- `AccesibilidadEquivalenciaTests`: V40 contra el caso de `alerta-core`.
- `AnalisisScriptTests`: estructura y orden de `18_Analisis.sql` (sin SQL Server).
- `SqlAnalisisRepositoryTests`: repositorios contra SQL Server real; solo en CI
  (`CI=true` o `VISOR_SQL_CONTAINER_TESTS=1`); localmente se omiten y no hace falta Docker.
