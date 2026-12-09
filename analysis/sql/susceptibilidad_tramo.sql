/* =========================================================================
   Carga de dbo.SusceptibilidadTramo (PT-33, plan §7.5) desde
   analysis/out/susceptibilidad_tramo.csv
   -------------------------------------------------------------------------
   IdTramo = OsmWayId × 10 000 + parte solo es estable dentro del mismo
   extracto OSM (contrato de red vial, sección 3). Por eso la fila se guarda
   con el IdInstantanea del extracto con que se calculó: el que tiene
   InstantaneasOsm.Suma = red_vial.pbf_sha256 del sidecar
   analysis/out/susceptibilidad_tramo.json.

     sqlcmd -S tcp:host,1433 -d VisorDatosSIG -U usuario -P ... -C ^
       -v RutaCsv="/var/opt/mssql/carga/susceptibilidad_tramo.csv" ^
          SumaPbf="<red_vial.pbf_sha256 del sidecar>" ^
          FechaModelo="<fecha_modelo del sidecar>" ^
          Fuente="<fuente del modelo>" ^
       -i analysis/sql/susceptibilidad_tramo.sql

   El comando completo, armado desde el JSON de la salida (suma, fecha y
   fuente), lo imprime:

     python -m alerta_analysis carga-sql susceptibilidad --ruta-csv <ruta en el servidor>

   Falla sin cargar nada si falta la tabla (ScriptDatabase/18_Analisis.sql),
   si esa instantánea no existe o si algún IdTramo del CSV no está en
   RedVialTramos de esa instantánea. Recargar la misma versión del modelo
   reemplaza sus filas.
   ========================================================================= */
:on error exit
SET NOCOUNT ON;
SET XACT_ABORT ON;
GO

-- La tabla (plan §7.5) es de ScriptDatabase/18_Analisis.sql.
IF OBJECT_ID(N'dbo.SusceptibilidadTramo', N'U') IS NULL
    THROW 50003, 'Falta dbo.SusceptibilidadTramo: ejecutar antes ScriptDatabase/18_Analisis.sql (dotnet run -- --migrate-database).', 1;
GO

DECLARE @IdInstantanea INT = (
    SELECT TOP (1) IdInstantanea FROM dbo.InstantaneasOsm
    WHERE Suma = '$(SumaPbf)' AND UsadoPor = 'Grafo' ORDER BY IdInstantanea DESC);
IF @IdInstantanea IS NULL
    THROW 50001, 'No hay InstantaneasOsm (Grafo) con esa Suma: cargar primero la red vial con alerta-build --load-db.', 1;

CREATE TABLE #SusceptibilidadCarga (
    IdTramo BIGINT NOT NULL,
    Indice DECIMAL(6, 4) NOT NULL,
    Clase NVARCHAR(10) NOT NULL,
    VersionModelo VARCHAR(20) NOT NULL,
    FraccionImpermeable DECIMAL(6, 4) NULL,
    DistanciaDrenajeM DECIMAL(9, 1) NULL,
    TpiM DECIMAL(7, 2) NULL,
    CotaDsmM DECIMAL(7, 1) NULL,
    PuntajeImpermeabilidad DECIMAL(6, 4) NULL,
    PuntajeDrenaje DECIMAL(6, 4) NULL,
    PuntajeTopografia DECIMAL(6, 4) NULL,
    CriteriosFaltantes TINYINT NOT NULL,
    LongitudM DECIMAL(12, 2) NOT NULL
);

BULK INSERT #SusceptibilidadCarga
FROM '$(RutaCsv)'
WITH (FORMAT = 'CSV', FIRSTROW = 2, CODEPAGE = '65001', ROWTERMINATOR = '0x0d0a', TABLOCK);

IF EXISTS (
    SELECT 1 FROM #SusceptibilidadCarga c
    WHERE NOT EXISTS (SELECT 1 FROM dbo.RedVialTramos t WHERE t.IdInstantanea = @IdInstantanea AND t.IdTramo = c.IdTramo))
    THROW 50002, 'Hay IdTramo del CSV que no existen en RedVialTramos de esa instantánea.', 1;

BEGIN TRANSACTION;

DELETE s FROM dbo.SusceptibilidadTramo s
WHERE s.IdInstantanea = @IdInstantanea
  AND s.VersionModelo IN (SELECT DISTINCT VersionModelo FROM #SusceptibilidadCarga);

INSERT dbo.SusceptibilidadTramo (IdInstantanea, IdTramo, VersionModelo, Indice, Clase, FraccionImpermeable,
    DistanciaDrenajeM, TpiM, CotaDsmM, PuntajeImpermeabilidad, PuntajeDrenaje, PuntajeTopografia,
    CriteriosFaltantes, LongitudM, Fuente, FechaModelo)
SELECT @IdInstantanea, IdTramo, VersionModelo, Indice, Clase, FraccionImpermeable, DistanciaDrenajeM, TpiM,
       CotaDsmM, PuntajeImpermeabilidad, PuntajeDrenaje, PuntajeTopografia, CriteriosFaltantes, LongitudM,
       N'$(Fuente)', CONVERT(DATE, '$(FechaModelo)', 23)
FROM #SusceptibilidadCarga;

COMMIT TRANSACTION;

SELECT @IdInstantanea AS IdInstantanea, COUNT(*) AS TramosCargados FROM #SusceptibilidadCarga;
DROP TABLE #SusceptibilidadCarga;
GO
