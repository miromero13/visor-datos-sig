/* =========================================================================
   Carga de dbo.Hexagonos (PT-30, plan §7.5) desde analysis/out/hexagonos_poblacion.csv
   -------------------------------------------------------------------------
   Uso (sqlcmd; la ruta es la del SERVIDOR de SQL Server, BULK INSERT lee
   el archivo desde la máquina o el contenedor donde corre el motor):

     sqlcmd -S tcp:host,1433 -d VisorDatosSIG -U usuario -P ... -C ^
       -v RutaCsv="/var/opt/mssql/carga/hexagonos_poblacion.csv" ^
       -i analysis/sql/hexagonos.sql

   Requisitos: SQL Server 2017 o más nuevo (BULK INSERT con FORMAT = 'CSV'),
   permiso ADMINISTER BULK OPERATIONS (o ADMINISTER DATABASE BULK OPERATIONS)
   e INSERT/UPDATE sobre dbo.Hexagonos.

   Idempotente: la tabla se crea si no existe y la carga es un MERGE por
   IdHex (reemplaza población, fuente, fecha y geometría de cada celda).
   Las celdas que ya no están en el CSV no se borran (ResultadosAccesibilidad
   puede referenciarlas).

   PROPUESTA: el bloque 1 (CREATE TABLE) debe pasar a un script numerado de
   ScriptDatabase/ registrado en DatabaseScriptRunner; vive aquí hasta que el
   equipo lo apruebe (fuera del alcance de analysis/).
   ========================================================================= */
SET NOCOUNT ON;
SET XACT_ABORT ON;
GO

-- 1. Tabla (plan §7.5). IdHex = índice H3 de 64 bits como BIGINT (L12), el mismo
--    valor que devuelven h3o (motor, API) y h3-py (este análisis).
IF OBJECT_ID(N'dbo.Hexagonos', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Hexagonos (
        IdHex BIGINT NOT NULL CONSTRAINT PK_Hexagonos PRIMARY KEY,
        Resolucion TINYINT NOT NULL,
        Poblacion DECIMAL(12, 2) NOT NULL,
        FuentePoblacion NVARCHAR(300) NOT NULL,
        FechaFuente DATE NOT NULL,
        Geom GEOMETRY NOT NULL,
        CONSTRAINT CK_Hexagonos_Resolucion CHECK (Resolucion BETWEEN 0 AND 15),
        CONSTRAINT CK_Hexagonos_Poblacion CHECK (Poblacion >= 0)
    );
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'SIX_Hexagonos_Geom' AND object_id = OBJECT_ID(N'dbo.Hexagonos'))
BEGIN
    CREATE SPATIAL INDEX SIX_Hexagonos_Geom ON dbo.Hexagonos(Geom)
    USING GEOMETRY_AUTO_GRID WITH (BOUNDING_BOX = (-70, -23, -57, -9));
END;
GO

-- 2. Carga: CSV UTF-8 con encabezado, campos de texto entre comillas, fin de línea CRLF.
--    Columnas: IdHex, Resolucion, Poblacion, FuentePoblacion, FechaFuente, GeomWkt (WKT lon lat, SRID 4326).
CREATE TABLE #HexagonosCarga (
    IdHex BIGINT NOT NULL,
    Resolucion TINYINT NOT NULL,
    Poblacion DECIMAL(12, 2) NOT NULL,
    FuentePoblacion NVARCHAR(300) NOT NULL,
    FechaFuente DATE NOT NULL,
    GeomWkt NVARCHAR(MAX) NOT NULL
);

BULK INSERT #HexagonosCarga
FROM '$(RutaCsv)'
WITH (FORMAT = 'CSV', FIRSTROW = 2, CODEPAGE = '65001', FIELDQUOTE = '"', ROWTERMINATOR = '0x0d0a', TABLOCK);

BEGIN TRANSACTION;

MERGE dbo.Hexagonos AS t
USING (
    SELECT IdHex, Resolucion, Poblacion, FuentePoblacion, FechaFuente,
           geometry::STGeomFromText(GeomWkt, 4326).MakeValid() AS Geom
    FROM #HexagonosCarga
) AS s
ON t.IdHex = s.IdHex
WHEN MATCHED THEN
    UPDATE SET Resolucion = s.Resolucion, Poblacion = s.Poblacion, FuentePoblacion = s.FuentePoblacion,
               FechaFuente = s.FechaFuente, Geom = s.Geom
WHEN NOT MATCHED BY TARGET THEN
    INSERT (IdHex, Resolucion, Poblacion, FuentePoblacion, FechaFuente, Geom)
    VALUES (s.IdHex, s.Resolucion, s.Poblacion, s.FuentePoblacion, s.FechaFuente, s.Geom);

COMMIT TRANSACTION;

SELECT COUNT(*) AS CeldasCargadas, SUM(Poblacion) AS PoblacionCargada FROM #HexagonosCarga;
DROP TABLE #HexagonosCarga;
GO
