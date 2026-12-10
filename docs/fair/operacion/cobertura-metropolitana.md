# Pasar la red vial al área metropolitana (S33)

Procedimiento del operador para reconstruir en el servidor el grafo y todo lo que depende de él con la cobertura
metropolitana: Santa Cruz de la Sierra, Warnes, Cotoca, La Guardia y Porongo (Ayacucho). Antes, la red solo cubría el
centro (sur −17,86, oeste −63,24, norte −17,72, este −63,10) y un origen al sur de la ciudad, como
−17,875633, −63,163750, quedaba `FueraDeRed` (L167).

| Rectángulo | Sur | Oeste | Norte | Este |
|---|---:|---:|---:|---:|
| Área metropolitana (S33) | −18,2715 | −63,5272 | −17,0356 | −62,7486 |

**Orden de los valores:** `alerta-build --bbox` usa `sur,oeste,norte,este`
(`-18.2715,-63.5272,-17.0356,-62.7486`); `analysis --bbox` usa `oeste,sur,este,norte`
(`-63.5272,-18.2715,-62.7486,-17.0356`). Los dos programas ya usan este rectángulo por defecto. Igual se indica
explícitamente en cada comando para que la corrida no dependa de la versión del código.

No se modifica el servidor de mapas ni el módulo de agua. No hacen falta variables de entorno nuevas.

## Tamaños esperados

Medido el 2026-12-10 con `bolivia-latest.osm.pbf` (instantánea 2026-12-07T21:21:35Z). Con un extracto más nuevo,
los números cambian un poco.

| Magnitud | Centro (antes) | Área metropolitana |
|---|---:|---:|
| Archivo de grafo | 2 781 608 bytes | 10 647 988 bytes (5 277 997 comprimido con gzip) |
| Nodos / aristas | 30 056 / 74 871 | 93 841 / 252 944 |
| Tramos (`RedVialTramos` por instantánea) | 44 402 | 137 428 (19 152 km) |
| Servicios en el grafo | — | 315 (Hospital 100, Clínica 145, Policía 64, Bomberos 6) |
| Drenaje | 1543 partes | 2697 |
| Lugares OSM (`--places`) | — | 371 (suburb 30, neighbourhood 341, quarter 0) |
| Hexágonos H3 res. 9 | 2257 | 110 853 (CSV ≈ 36 MB) |
| `alerta-build` | — | 5,2 s y 150 MB de memoria (sin `--load-db`) |
| Carga del grafo en el motor | — | 0,4–1,3 s; ruta La Guardia → Warnes (54 km) en 5 ms |

Con el mismo extracto, el 98,24 % de los tramos del centro (43 622 de 44 402) conserva su `IdTramo` y sus nodos
extremos. Las restricciones de esos tramos se re-mapean solas; las del resto, casi todas cerca del borde
anterior, quedan para re-validar (paso 3).

## Cómo ejecutar las consultas

En el host de Coolify, desde la copia del repositorio, se definen una vez por sesión (la clave de `sa` no sale del
contenedor):

```sh
export COMPOSE_PROJECT=<proyecto>
. scripts/ops/comun.sh
consulta() { sql_en "$(contenedor_de sqlserver)" -d VisorDatosSIG -W -Q "SET NOCOUNT ON; $1"; }
```

## 0. Preparación

1. Hacer y verificar un respaldo (`scripts/ops/respaldo.sh`, ver [respaldos.md](respaldos.md)). Sin respaldo
   verificado no se continúa.
2. Registrar el estado actual. Anotar `IdInstantanea`, `SumaPbf` y `Tramos`:

   ```sh
   consulta "SELECT g.IdArchivoGrafo, g.IdInstantanea, g.Ruta, g.TamanoBytes, g.Suma AS SumaGrafo,
       g.CantidadNodos, g.CantidadAristas, i.Suma AS SumaPbf, i.FechaExtracto,
       (SELECT COUNT_BIG(*) FROM dbo.RedVialTramos t WHERE t.IdInstantanea = g.IdInstantanea) AS Tramos,
       (SELECT a.Geom.STAsText() FROM dbo.AreaCobertura a WHERE a.Nombre = N'Santa Cruz metropolitana') AS Cobertura
     FROM dbo.ArchivosGrafo g JOIN dbo.InstantaneasOsm i ON i.IdInstantanea = g.IdInstantanea
     WHERE g.Vigente = 1;"
   consulta "SELECT IdInstantanea, Tipo, COUNT(*) AS Activas FROM dbo.RestriccionesTramo
     WHERE Activa = 1 AND (Hasta IS NULL OR Hasta > SYSUTCDATETIME())
     GROUP BY IdInstantanea, Tipo ORDER BY IdInstantanea;"
   consulta "EXEC sp_spaceused;"
   ```

   La base es SQL Server Express, con un límite de 10 GB. Cada carga del grafo agrega unas 137 000 filas a
   `RedVialTramos` porque las instantáneas anteriores no se borran. Si `database_size` se acerca al límite, se
   detiene el procedimiento y se consulta con el equipo.
3. Elegir una ventana de poca actividad. Entre el paso 2 y el paso 3, las restricciones que no se re-mapean no se
   aplican al ruteo.

## 1. Extracto OSM nuevo

En una carpeta de trabajo nueva y vacía del host (`<carpeta>`):

```sh
cd <carpeta>
curl -fLO https://download.geofabrik.de/south-america/bolivia-latest.osm.pbf
curl -fsSL https://download.geofabrik.de/south-america/bolivia-latest.osm.pbf.md5 | md5sum -c -
sha256sum bolivia-latest.osm.pbf
```

**El SHA-256 tiene que ser distinto de `SumaPbf` del paso 0.** Con el mismo `.pbf`, `alerta-build --load-db`
reutiliza la misma `IdInstantanea`. Esto genera dos problemas:

- La carga de lugares OSM rechaza un recorte distinto para una instantánea que ya tiene lugares cargados.
- Las restricciones de tramos que cambiaron no se re-mapean ni aparecen en `GET /api/restricciones/sin-remapear`.

Si el SHA-256 coincide, se espera a la publicación siguiente de Geofabrik, que es diaria, y se repite este paso.

La fecha del extracto con que se construyó OSRM (P7) se obtiene igual que en [despliegue.md](despliegue.md#5-red-vial-grafo-de-alerta-build).
**A verificar.**

## 2. Grafo, lugares OSM y carga en SQL Server

Una sola corrida escribe el grafo, el manifiesto y el sidecar de lugares en el volumen `alerta-grafo-data`. Después,
la misma corrida carga SQL Server y deja el grafo como vigente:

```sh
COMPOSE_PROJECT=<proyecto> ALERTA_BUILD_WORKDIR=<carpeta> scripts/ops/alerta-build-en-red.sh \
  --input bolivia-latest.osm.pbf --output /grafo/santa-cruz-metro-AAAAMMDD.graph \
  --bbox -18.2715,-63.5272,-17.0356,-62.7486 --places \
  --osrm-snapshot <fecha de P7> --load-db --published-path santa-cruz-metro-AAAAMMDD.graph
```

- Código 3: la fecha del `.pbf` no coincide con la de OSRM y no se escribió nada. Hay dos opciones: usar el
  extracto del mismo día que OSRM o tomar la decisión explícita de repetir con `--allow-mismatch`.
- La salida informa `nodos=… aristas=… tramos=…` (del orden de la tabla anterior) y
  `restricciones re-mapeadas a la instantánea vigente: N; sin re-mapear (tramo distinto, quedan sin aplicar): M`.
  Se anotan N y M.

Verificación:

```sh
consulta "SELECT g.IdArchivoGrafo, g.IdInstantanea, g.Ruta, g.TamanoBytes, g.Suma AS SumaGrafo,
    g.CantidadNodos, g.CantidadAristas, i.Suma AS SumaPbf, i.FechaExtracto,
    (SELECT COUNT_BIG(*) FROM dbo.RedVialTramos t WHERE t.IdInstantanea = g.IdInstantanea) AS Tramos,
    (SELECT a.Geom.STAsText() FROM dbo.AreaCobertura a WHERE a.Nombre = N'Santa Cruz metropolitana') AS Cobertura
  FROM dbo.ArchivosGrafo g JOIN dbo.InstantaneasOsm i ON i.IdInstantanea = g.IdInstantanea
  WHERE g.Vigente = 1;"
docker run --rm -v "$(volumen_de alerta-grafo-data)":/grafo:ro alpine:3.22 ls -l /grafo
```

Resultado esperado:

- Una sola fila vigente, con una `IdInstantanea` nueva, mayor que la del paso 0.
- `SumaPbf` igual al `sha256sum` del paso 1.
- `Ruta` igual a `santa-cruz-metro-AAAAMMDD.graph`.
- `TamanoBytes`, `CantidadNodos`, `CantidadAristas` y `Tramos` iguales a `graph.bytes`, `graph.nodes`,
  `graph.edges` y `counts.segments` del manifiesto.
- `Cobertura` igual a
  `POLYGON ((-63.5272 -18.2715, -62.7486 -18.2715, -62.7486 -17.0356, -63.5272 -17.0356, -63.5272 -18.2715))`.
- En el volumen, el `.graph`, el `.graph.manifest.json` y el `.graph.places.geojson`.

La API toma el grafo en la próxima recarga (`Ruteo__IntervaloRecargaSegundos`, 60 s por defecto). Pasado ese
tiempo, se verifica:

```sh
curl --fail https://api-alerta.devhooh.com/healthz
docker logs --since 10m "$(contenedor_de api)" 2>&1 | grep AlertaGrafo
```

`healthz` tiene que responder con `grafo` en `true`. Si el log muestra un error de `AlertaGrafo` (tamaño o
SHA-256 distinto, archivo ilegible), la API sigue con el grafo anterior. En ese caso, se corrige y se repite el
paso 2.

## 3. Restricciones sin re-mapear (inmediatamente)

Las restricciones activas de la instantánea anterior cuyo tramo cambió **no se aplican al ruteo** hasta que se
re-validan. Por eso este paso va enseguida del grafo y no al final.

```sh
consulta "SELECT r.IdRestriccion, r.IdInstantanea, r.IdTramo, r.Tipo, r.Factor, r.Desde, r.Hasta, r.IdIncidente
  FROM dbo.RestriccionesTramo r
  WHERE r.Activa = 1 AND (r.Hasta IS NULL OR r.Hasta > SYSUTCDATETIME())
    AND r.IdInstantanea <> (SELECT IdInstantanea FROM dbo.ArchivosGrafo WHERE Vigente = 1)
  ORDER BY r.IdRestriccion;"
```

La cantidad de filas tiene que ser igual a M del paso 2. Una persona con rol de validación las resuelve desde la
Sala, en la bandeja (lista «restricciones sin re-mapear», `GET /api/restricciones/sin-remapear`). Cada una se pasa
a los tramos equivalentes de la red vigente (`remapear`) o se da de baja (`expirar`). Los dos casos usan
`POST /api/restricciones/{id}/revalidar` (ver
[backend/docs/incidentes.md](../../../backend/docs/incidentes.md)). Para ubicar el tramo nuevo se usa la calle
del incidente y la búsqueda de tramos de la Sala.

Se repite la consulta hasta que devuelva **0 filas**.

## 4. Servicios de emergencia

La carga del paso 2 ya reemplazó `dbo.Servicios` con los servicios de OSM del área. Después, se recargan los
hospitales y los cuarteles de bomberos con su fuente y fecha:

```sh
COMPOSE_PROJECT=<proyecto> ALERTA_BUILD_WORKDIR=<carpeta> scripts/ops/alerta-build-en-red.sh \
  servicios --input bolivia-latest.osm.pbf --output servicios.geojson \
  --bbox -18.2715,-63.5272,-17.0356,-62.7486 --load-db
```

Verificación:

```sh
consulta "SELECT Tipo, COUNT(*) AS Cantidad, MIN(Geom.STY) AS SurLat, MAX(Geom.STY) AS NorteLat,
    MIN(Geom.STX) AS OesteLon, MAX(Geom.STX) AS EsteLon
  FROM dbo.Servicios GROUP BY Tipo ORDER BY Tipo;"
```

Resultado esperado:

- `Hospital` y `Bomberos` iguales a `conteo` de `<carpeta>/servicios.geojson` y a `counts.servicesByKind` del
  manifiesto. Con el extracto del 2026-12-07 son 100 y 6.
- Coordenadas dentro del rectángulo metropolitano, salvo los servicios cargados manualmente de otro origen.

## 5. Lugares OSM (barrios)

1. Copiar los artefactos de **esta** corrida del volumen a la carpeta de trabajo y comprobar el SHA-256 del grafo
   contra `SumaGrafo` del paso 2:

   ```sh
   docker run --rm -v "$(volumen_de alerta-grafo-data)":/grafo:ro -v <carpeta>:/trabajo alpine:3.22 \
     cp /grafo/santa-cruz-metro-AAAAMMDD.graph /grafo/santa-cruz-metro-AAAAMMDD.graph.manifest.json \
        /grafo/santa-cruz-metro-AAAAMMDD.graph.places.geojson /trabajo/
   sha256sum <carpeta>/santa-cruz-metro-AAAAMMDD.graph
   ```

2. Comprobar que el esquema 26 está aplicado. La consulta tiene que devolver un número, no `NULL`:

   ```sh
   consulta "SELECT OBJECT_ID(N'dbo.BarriosOsmCarga') AS BarriosOsmCarga;"
   ```

3. En la máquina con `analysis/.venv`, desde `analysis/`, preparar el lote. Si el código de salida no es 0, el
   lote no se usa:

   ```sh
   .venv/bin/python -m alerta_analysis.barrios_osm <carpeta>/santa-cruz-metro-AAAAMMDD.graph.places.geojson \
     <carpeta>/santa-cruz-metro-AAAAMMDD.graph.manifest.json > <carpeta>/barrios_osm_carga.sql
   echo $?
   ```

4. Ejecutar el lote en el contenedor `sqlserver`:

   ```sh
   sql=$(contenedor_de sqlserver)
   docker exec -i "$sql" sh -c 'mkdir -p /var/opt/mssql/carga && cat > /var/opt/mssql/carga/barrios_osm_carga.sql' \
     < <carpeta>/barrios_osm_carga.sql
   sql_en "$sql" -d VisorDatosSIG -I -x -i /var/opt/mssql/carga/barrios_osm_carga.sql
   docker exec "$sql" rm -f /var/opt/mssql/carga/barrios_osm_carga.sql
   ```

   El resultado esperado es `Cargado`. Los demás resultados se interpretan como se indica en
   [datos-sala.md](datos-sala.md#cargar-lugares-osm-t64-d5). Un error deja las tablas intactas.

Verificación:

```sh
consulta "SELECT c.IdInstantanea, c.SumaGrafo, c.OesteE7, c.SurE7, c.EsteE7, c.NorteE7,
    SUM(CASE WHEN b.Place = 'suburb' THEN 1 ELSE 0 END) AS Suburb,
    SUM(CASE WHEN b.Place = 'neighbourhood' THEN 1 ELSE 0 END) AS Neighbourhood,
    SUM(CASE WHEN b.Place = 'quarter' THEN 1 ELSE 0 END) AS Quarter
  FROM dbo.BarriosOsmCarga c
  JOIN dbo.ArchivosGrafo g ON g.IdInstantanea = c.IdInstantanea AND g.Vigente = 1
  LEFT JOIN dbo.BarriosOsm b ON b.IdInstantanea = c.IdInstantanea
  GROUP BY c.IdInstantanea, c.SumaGrafo, c.OesteE7, c.SurE7, c.EsteE7, c.NorteE7;"
```

Resultado esperado:

- Una fila, con `SumaGrafo` igual a la del grafo vigente.
- Rectángulo `-635272000, -182715000, -627486000, -170356000`.
- Conteos iguales a `conteo` del sidecar. Con el extracto del 2026-12-07 son 30, 341 y 0.

## 6. Población por hexágono

En la máquina con `analysis/.venv`, desde `analysis/`. La salida va a una carpeta nueva, no a `analysis/out`:

```sh
.venv/bin/python -m alerta_analysis poblacion --bbox -63.5272,-18.2715,-62.7486,-17.0356 --out <salida>
```

Comprobar en `<salida>/hexagonos_poblacion.json` lo siguiente:

- `area_bbox_wgs84` es `[-63.5272, -18.2715, -62.7486, -17.0356]`.
- `resultado.celdas` es 110 853.
- `fuente` es WorldPop.

Después, copiar el CSV al host y cargarlo:

```sh
COMPOSE_PROJECT=<proyecto> scripts/ops/cargar-csv-sql.sh <carpeta>/hexagonos_poblacion.csv analysis/sql/hexagonos.sql
```

`hexagonos.sql` hace `MERGE` por `IdHex`: actualiza las celdas del centro e inserta las nuevas.

Verificación:

```sh
consulta "SELECT Resolucion, COUNT_BIG(*) AS Celdas, SUM(Poblacion) AS Poblacion,
    MIN(FechaCarga) AS PrimeraCarga, MAX(FechaCarga) AS UltimaCarga
  FROM dbo.Hexagonos GROUP BY Resolucion;"
```

Resultado esperado:

- En resolución 9, `Celdas` es 110 853, `Poblacion` es `resultado.poblacion_total_celdas` y `PrimeraCarga` es la
  fecha de esta carga.
- Si `PrimeraCarga` es anterior, hay celdas que esta carga no tocó, porque quedan fuera del rectángulo. Se revisa
  con el equipo y no se borran a mano.

La API relee los datos cada `Analisis__RecargaDatosSegundos` (300 s por defecto).

## 7. Susceptibilidad por tramo

La susceptibilidad se calcula con el **mismo** `.pbf` y el **mismo** grafo vigente, porque el `IdTramo` solo vale
dentro de su extracto. Se calcula en la máquina con `analysis/.venv` y 16 GB de memoria o más, desde `analysis/`.

1. Impermeabilidad Sentinel-2 sobre el área metropolitana. No publica PMTiles:

   ```sh
   .venv/bin/python -m alerta_analysis s2 --no-pmtiles --bbox -63.5272,-18.2715,-62.7486,-17.0356 --out <salida>
   ```

   En `<salida>/alerta-s2-construido.json` se revisa `pixeles_validos_en_area_pct` de cada escena. El área
   abarca varias teselas de Sentinel-2. Si una parte queda sin escenas válidas, se repite con `--max-scenes`
   mayor, por ejemplo 12. La memoria crece en proporción: unos 450 MB por escena.

2. Índice por tramo. El DEM se lee de las cuatro teselas GLO-30 que cubren el área:

   ```sh
   .venv/bin/python -m alerta_analysis susceptibilidad --bbox -63.5272,-18.2715,-62.7486,-17.0356 \
     --graph <carpeta>/santa-cruz-metro-AAAAMMDD.graph --pbf <carpeta>/bolivia-latest.osm.pbf --out <salida>
   ```

   No se continúa si se cumple alguna de estas condiciones:

   - `verificacion_id_tramo` no es `true`.
   - En `<salida>/susceptibilidad_tramo.json`, `red_vial.pbf_sha256` difiere del `sha256sum` del paso 1.
   - `red_vial.grafo_sha256` difiere de `SumaGrafo`.
   - `red_vial.tramos` difiere de `Tramos` del paso 2.

3. Preparar las variables de la carga. Este comando no conecta a la base:

   ```sh
   .venv/bin/python -m alerta_analysis carga-sql susceptibilidad --out <salida> \
     --ruta-csv /var/opt/mssql/carga/susceptibilidad_tramo.csv
   ```

4. En el host, primero se ejecuta el control de [datos-sala.md](datos-sala.md#antes-de-cargar). Tiene que devolver
   una sola fila, `SumaPbf` tiene que ser igual a `red_vial.pbf_sha256` y no puede haber otra instantánea
   posterior del mismo PBF. Después se carga con los valores que imprimió el paso 3:

   ```sh
   COMPOSE_PROJECT=<proyecto> scripts/ops/cargar-csv-sql.sh <carpeta>/susceptibilidad_tramo.csv \
     analysis/sql/susceptibilidad_tramo.sql SumaPbf=<sha256 del pbf> FechaModelo=<AAAA-MM-DD> 'Fuente=<fuente>'
   ```

Verificación:

```sh
consulta "SELECT s.IdInstantanea, s.VersionModelo, COUNT_BIG(*) AS Tramos, MIN(s.Indice) AS IndiceMin,
    MAX(s.Indice) AS IndiceMax
  FROM dbo.SusceptibilidadTramo s
  JOIN dbo.ArchivosGrafo g ON g.IdInstantanea = s.IdInstantanea AND g.Vigente = 1
  GROUP BY s.IdInstantanea, s.VersionModelo;"
```

`Tramos` tiene que ser igual a `red_vial.tramos` y a `TramosCargados` de la salida de la carga. `IndiceMin` e
`IndiceMax` tienen que ser iguales a `resultado.indice_min` e `indice_max`.

## 8. Comprobación final

1. En la web pública, con sesión, pedir la ruta del caso L167: de −17,875633, −63,163750 a −17,757388, −63,199494.
   La ruta tiene que calcularse sobre el grafo y no puede pasar por una calle bloqueada.

   ```sh
   consulta "SELECT TOP (10) Fecha, Canal, Motor, Resultado FROM dbo.RutasSolicitadas ORDER BY IdRuta DESC;"
   ```

   La fila de esa ruta tiene que mostrar `Motor = grafo` y `Resultado = Ruta`, no `FueraDeRed`.
2. Repetir la consulta de restricciones sin re-mapear del paso 3. Tiene que devolver 0 filas.
3. `consulta "EXEC sp_spaceused;"`: anotar el tamaño de la base después de las cargas. El límite de Express es de
   10 GB.
4. Las apps descargan el grafo nuevo (10,6 MB) en su próxima sincronización de la copia sin conexión.
   La descarga solo ocurre si cambió el SHA-256.
