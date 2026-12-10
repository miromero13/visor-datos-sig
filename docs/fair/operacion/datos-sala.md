# Cargar población, susceptibilidad y lugares OSM en la Sala

Este procedimiento lo ejecuta el operador del servidor. La población agrega datos a los hexágonos de accesibilidad; la susceptibilidad agrega un índice AHP por tramo, **no una predicción**. No se modifica el grafo, el servidor de mapas ni el módulo de agua.

**Cobertura metropolitana (S33).** El grafo, los servicios, los lugares OSM, la población y la susceptibilidad cubren el área metropolitana (sur −18,2715, oeste −63,5272, norte −17,0356, este −62,7486), no solo el centro. Para reconstruir todo en ese orden (grafo con `--bbox` y `--places`, restricciones sin re-mapear, servicios, lugares, población y susceptibilidad), con las consultas de verificación de cada paso, ver [cobertura-metropolitana.md](cobertura-metropolitana.md). Los pasos de esta página se aplican a cada carga; la cobertura esperada es `POLYGON ((-63.5272 -18.2715, -62.7486 -18.2715, -62.7486 -17.0356, -63.5272 -17.0356, -63.5272 -18.2715))` en `dbo.AreaCobertura` (`Nombre = N'Santa Cruz metropolitana'`) y `area_bbox_wgs84` = `[-63.5272, -18.2715, -62.7486, -17.0356]` en los JSON de `analysis/`.

## Antes de cargar

1. Confirmar el entorno, la base `VisorDatosSIG` y que exista una copia recuperable. No ejecutar SQL si el destino no está confirmado.
2. Validar localmente los CSV y conservar sus JSON de metadatos. Desde `analysis/`, ejecutar `.venv/bin/python -m alerta_analysis carga-sql poblacion --ruta-csv /ruta/en/sql/hexagonos_poblacion.csv` y `.venv/bin/python -m alerta_analysis carga-sql susceptibilidad --ruta-csv /ruta/en/sql/susceptibilidad_tramo.csv`. Estos comandos **solo preparan** las invocaciones para `sqlcmd`; no abren una conexión.
3. En el servidor, consultar el PBF y la cobertura del grafo activo. **No cargar susceptibilidad** si la consulta no devuelve exactamente una fila, si `SumaPbf` no coincide con `red_vial.pbf_sha256` de `susceptibilidad_tramo.json`, si hay otra instantánea del mismo PBF posterior a la activa, o si la cobertura esperada no coincide. Regenerar con el grafo activo, no ajustar el hash a mano.

```sql
SELECT g.IdArchivoGrafo, g.IdInstantanea, i.Suma AS SumaPbf,
       (SELECT COUNT_BIG(*) FROM dbo.RedVialTramos t
        WHERE t.IdInstantanea = g.IdInstantanea) AS Tramos,
       (SELECT MAX(j.IdInstantanea) FROM dbo.InstantaneasOsm j
        WHERE j.Suma = i.Suma AND j.UsadoPor = 'Grafo') AS UltimaInstantaneaDelPbf
FROM dbo.ArchivosGrafo g
JOIN dbo.InstantaneasOsm i ON i.IdInstantanea = g.IdInstantanea
WHERE g.Vigente = 1 AND i.UsadoPor = 'Grafo';
```

Población no depende del SHA del grafo. Verificar el área de Santa Cruz, la resolución H3 y la procedencia WorldPop declaradas en `hexagonos_poblacion.json`. La población es una estimación; los hexágonos que queden fuera de la cobertura no se completan con valores inventados.

## Carga y comprobación

- Copiar cada CSV a una ruta de carga que pueda leer **el motor** de SQL Server. Ejecutar por separado los comandos generados, con autenticación del operador y `sqlcmd -b -I` para detectar errores y mantener `QUOTED_IDENTIFIER`. No poner credenciales en documentación, historial o chat. El detalle está en [el README de análisis](../../../analysis/README.md#carga-en-sql-server).
- **Población:** `analysis/sql/hexagonos.sql` actualiza los hexágonos coincidentes por `IdHex` e inserta los nuevos. Revisar conteos, fuente y fecha en la base y comprobar que Accesibilidad conserva sus tiempos y muestra la cobertura WorldPop donde corresponde.
- **Susceptibilidad:** `analysis/sql/susceptibilidad_tramo.sql` reemplaza, dentro de una transacción, las filas del modelo e instantánea de destino. Confirmar la cantidad cargada y, con una sesión de equipo, que el tramo y la capa muestran el índice real. No continuar con verificaciones de interfaz si el servidor reportó una carga incompleta.

## Cargar lugares OSM (T64, D5)

Son puntos de nodos OSM, no polígonos de barrios. Las categorías se conservan tal cual:
`suburb`, `neighbourhood` y `quarter`. Atribución: © colaboradores de OpenStreetMap (ODbL).

1. Confirmá el entorno, la base `VisorDatosSIG` y la copia recuperable. Aplicá primero
   [el esquema 26](../../../ScriptDatabase/26_Barrios_Osm.sql) después del 11. Este corte reserva
   el 26; no lo registra en el migrador.
2. Conservá `<grafo>.places.geojson` y `<grafo>.manifest.json` de la **misma** corrida con
   [`alerta-build --places`](../../../engine/alerta-build/README.md#lugares-osm-del-grafo-t64-d5)
   que produjo el grafo vigente. No se vuelve a consultar OSM ni se retoca el sidecar. Si no existe
   o hay duda sobre su procedencia, regeneralo offline en una ruta nueva con el PBF y los parámetros
   originales y comprobá que el SHA-256 del grafo reproducido sea el vigente. El formato 1 no firma
   el sidecar ni lo hashea en el manifiesto: el operador debe conservar los artefactos juntos.
3. Desde `analysis/`, prepará el lote a un archivo nuevo y separado de los insumos. Revisá el código
   de salida y no ejecutes un archivo de una preparación fallida. La salida estándar es el lote
   completo, no una conexión, y no hay que copiar un CSV al servidor ni habilitar `BULK INSERT`.

   ```sh
   .venv/bin/python -m alerta_analysis.barrios_osm /ruta/santa-cruz.graph.places.geojson \
     /ruta/santa-cruz.graph.manifest.json > /ruta/de/trabajo/barrios_osm_carga.sql
   ```

4. Consultá el único grafo activo y compará su `SumaGrafo` con `graph.sha256` del manifiesto, y
   `SumaPbf` y `FechaExtracto` con `sha256Pbf` y `fechaFuente` del sidecar (UTC). Si no coincide,
   no cargues. El lote repite estas comprobaciones dentro de la transacción; no selecciona la última
   instantánea por fecha o por hash.

   ```sql
   SELECT g.IdArchivoGrafo, g.IdInstantanea, g.Suma AS SumaGrafo,
          i.Suma AS SumaPbf, i.FechaExtracto, i.UsadoPor
   FROM dbo.ArchivosGrafo g
   JOIN dbo.InstantaneasOsm i ON i.IdInstantanea = g.IdInstantanea
   WHERE g.Vigente = 1;
   ```

5. Solo en el destino confirmado, ejecutá el lote generado (no la plantilla
   [`barrios_osm.sql`](../../../analysis/sql/barrios_osm.sql)) con autenticación de operador y
   `sqlcmd -b -I -x -S <servidor> -d VisorDatosSIG -i <lote-generado.sql>`. No guardes credenciales
   en el lote. La salida tras el commit incluye `IdArchivoGrafo`, `IdInstantanea`, el total
   `Lugares`, `Insertados` y los tres conteos:
   - `Cargado`: se insertaron los puntos. Verificá los conteos contra el sidecar.
   - `Vacio`: se registró una extracción con los tres conteos en cero; no se insertaron puntos.
     No equivale a un sidecar ausente (sin lote) ni a una instantánea sin registro de carga.
   - `SinCambios`: misma extracción ya registrada; no se escribe nada.
   - `Reasociado`: para otro archivo vigente del mismo PBF, si el recorte y todos los puntos son
     idénticos solo se actualiza la suma del grafo en el registro de carga.
   - Error: no hay una carga parcial. Un recorte o contenido distinto para la misma instantánea se
     rechaza; no se mezclan conjuntos, no se borran filas y no se modifican otras instantáneas.
     Revisá los artefactos y el grafo vigente antes de cualquier reintento.

Para la integración posterior, el registro de `dbo.BarriosOsmCarga` debe concordar con el
`IdInstantanea` y la suma del archivo **vigente**. Solo entonces se leen los puntos de
`dbo.BarriosOsm` por `IdInstantanea`; no se unen por nombre ni se usan puntos históricos como
respaldo si falta la carga vigente.

### Contrato de integración SQL Server (pendiente de ejecución)

Las pruebas locales de T64 (`cd analysis && .venv/bin/python -m pytest -q tests/test_barrios_osm.py`)
preparan el lote, validan archivos y revisan el texto del 26 y de la plantilla (sin datos precargados,
sin `DELETE` y escrituras solo en la instantánea vigente); **no ejecutan T-SQL, sqlcmd,
transacciones, bloqueos ni geometrías almacenadas**. Antes de integrar el 26 y usar el lote, probá
en una instancia **de prueba** con una base aislada `VisorDatosSIG` y el esquema 11:

- Aplicá el 26 dos veces: ambas deben terminar correctamente, sin filas precargadas ni cambios
  a la red vial.
- Publicá un grafo de prueba y prepará sus artefactos. Cargá el lote, repetilo y comprobá
  `Cargado` seguido de `SinCambios` con 0 inserciones. Compará cada `OsmId` como `BIGINT`,
  categoría, bytes UTF-16 del nombre (incluidos acentos y espacios) y punto `geometry` SRID 4326
  (`STX` longitud, `STY` latitud). Conservá dos instantáneas que compartan un mismo ID de nodo
  y comprobá que solo se lee o escribe el conjunto de la instantánea confirmada.
- En una **instantánea de prueba sin carga**, repetí con un sidecar válido de cero lugares:
  esperá `Vacio` y luego `SinCambios`, un registro de carga y ninguna fila de puntos.
- Hacé que el grafo no esté vigente o que difiera su SHA, el PBF o la fecha; probá también
  un recorte/contenido distinto para una instantánea ya cargada y un lote de prueba cuyo conteo no
  coincida. Cada intento debe dar salida no cero con `sqlcmd -b` y dejar intactas ambas tablas.
- Volvé a publicar el mismo PBF con otro archivo de grafo pero idéntico recorte y lugares:
  esperá `Reasociado` y 0 inserciones. En dos sesiones de prueba, verificá que una publicación
  concurrente no pueda cambiar la vigencia entre la comprobación y el commit del lote.

## Corregir el umbral de lluvia no calibrado

En Administración, quitar **solo** el umbral observado de 3 mm cuya fuente figura como «3.5», si ambos valores siguen coincidiendo. Si cambiaron, revisar su procedencia en vez de sobreescribirlos. Dejar intactos los demás umbrales. Tras el próximo sondeo, comprobar que el nivel queda `SinUmbralCalibrado` si no queda ningún umbral calibrado. No reemplazarlo por una estimación. Ver [contrato de lluvia](../../../backend/docs/alerta-lluvia.md#umbrales-calibrados).
