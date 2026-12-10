# Cargar población y susceptibilidad en la Sala

Este procedimiento lo ejecuta el operador del servidor. La población agrega datos a los hexágonos de accesibilidad; la susceptibilidad agrega un índice AHP por tramo, **no una predicción**. No se modifica el grafo, el servidor de mapas ni el módulo de agua.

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

## Corregir el umbral de lluvia no calibrado

En Administración, quitar **solo** el umbral observado de 3 mm cuya fuente figura como «3.5», si ambos valores siguen coincidiendo. Si cambiaron, revisar su procedencia en vez de sobreescribirlos. Dejar intactos los demás umbrales. Tras el próximo sondeo, comprobar que el nivel queda `SinUmbralCalibrado` si no queda ningún umbral calibrado. No reemplazarlo por una estimación. Ver [contrato de lluvia](../../../backend/docs/alerta-lluvia.md#umbrales-calibrados).
