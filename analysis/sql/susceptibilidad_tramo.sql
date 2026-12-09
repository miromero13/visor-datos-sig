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
       -i analysis/sql/susceptibilidad_tramo.sql

   Falla sin cargar nada si esa instantánea no existe o si algún IdTramo del
   CSV no está en RedVialTramos de esa instantánea.

   PROPUESTA: el bloque 1 (CREATE TABLE) debe pasar a un script numerado de
   ScriptDatabase/; vive aquí hasta que el equipo lo apruebe.
   ========================================================================= */
SET NOCOUNT ON;
SET XACT_ABORT ON;
GO

IF OBJECT_ID(N'dbo.SusceptibilidadTramo', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.SusceptibilidadTramo (
        IdInstantanea INT NOT NULL,
        IdTramo BIGINT NOT NULL,
        VersionModelo VARCHAR(20) NOT NULL,
        Indice DECIMAL(6, 4) NOT NULL,
        Clase NVARCHAR(10) NOT NULL,
        FraccionImpermeable DECIMAL(6, 4) NULL,
        DistanciaDrenajeM DECIMAL(9, 1) NULL,
        TpiM DECIMAL(7, 2) NULL,
        CotaDsmM DECIMAL(7, 1) NULL,
        PuntajeImpermeabilidad DECIMAL(6, 4) NULL,
        PuntajeDrenaje DECIMAL(6, 4) NULL,
        PuntajeTopografia DECIMAL(6, 4) NULL,
        CriteriosFaltantes TINYINT NOT NULL,
        LongitudM DECIMAL(12, 2) NOT NULL,
        FechaCarga DATETIME2(0) NOT NULL CONSTRAINT DF_SusceptibilidadTramo_FechaCarga DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT PK_SusceptibilidadTramo PRIMARY KEY (IdInstantanea, IdTramo, VersionModelo),
        CONSTRAINT FK_SusceptibilidadTramo_Tramo FOREIGN KEY (IdInstantanea, IdTramo)
            REFERENCES dbo.RedVialTramos(IdInstantanea, IdTramo),
        CONSTRAINT CK_SusceptibilidadTramo_Indice CHECK (Indice BETWEEN 0 AND 1),
        CONSTRAINT CK_SusceptibilidadTramo_Clase CHECK (Clase IN (N'Muy baja', N'Baja', N'Media', N'Alta', N'Muy alta'))
    );
END;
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
    CriteriosFaltantes, LongitudM)
SELECT @IdInstantanea, IdTramo, VersionModelo, Indice, Clase, FraccionImpermeable, DistanciaDrenajeM, TpiM,
       CotaDsmM, PuntajeImpermeabilidad, PuntajeDrenaje, PuntajeTopografia, CriteriosFaltantes, LongitudM
FROM #SusceptibilidadCarga;

COMMIT TRANSACTION;

SELECT @IdInstantanea AS IdInstantanea, COUNT(*) AS TramosCargados FROM #SusceptibilidadCarga;
DROP TABLE #SusceptibilidadCarga;
GO
