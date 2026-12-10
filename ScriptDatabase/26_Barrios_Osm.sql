USE VisorDatosSIG;
GO

-- T64 / Sala fase 11 (D5). Depende de 11_Red_Vial.sql. Sin datos precargados.
SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF OBJECT_ID(N'dbo.BarriosOsmCarga', N'U') IS NULL
BEGIN
    -- Una extracción comprobada por instantánea, aunque no haya puntos.
    -- SumaGrafo indica con qué archivo se comprobó el recorte.
    CREATE TABLE dbo.BarriosOsmCarga (
        IdInstantanea INT NOT NULL CONSTRAINT PK_BarriosOsmCarga PRIMARY KEY,
        SumaGrafo CHAR(64) NOT NULL,
        OesteE7 INT NOT NULL,
        SurE7 INT NOT NULL,
        EsteE7 INT NOT NULL,
        NorteE7 INT NOT NULL,
        CONSTRAINT FK_BarriosOsmCarga_Instantanea
            FOREIGN KEY (IdInstantanea) REFERENCES dbo.InstantaneasOsm(IdInstantanea),
        CONSTRAINT CK_BarriosOsmCarga_Bbox CHECK (
            -1800000000 <= OesteE7 AND OesteE7 <= EsteE7 AND EsteE7 <= 1800000000
            AND -900000000 <= SurE7 AND SurE7 <= NorteE7 AND NorteE7 <= 900000000)
    );
END;

IF OBJECT_ID(N'dbo.BarriosOsm', N'U') IS NULL
BEGIN
    -- Solo nodos OSM (N); no son polígonos administrativos. © colaboradores de OpenStreetMap (ODbL).
    CREATE TABLE dbo.BarriosOsm (
        IdInstantanea INT NOT NULL,
        OsmId BIGINT NOT NULL,
        Place VARCHAR(13) COLLATE Latin1_General_100_BIN2 NOT NULL,
        Nombre NVARCHAR(MAX) NOT NULL,
        Geom GEOMETRY NOT NULL,
        CONSTRAINT PK_BarriosOsm PRIMARY KEY CLUSTERED (IdInstantanea, OsmId),
        CONSTRAINT FK_BarriosOsm_Carga
            FOREIGN KEY (IdInstantanea) REFERENCES dbo.BarriosOsmCarga(IdInstantanea),
        CONSTRAINT CK_BarriosOsm_Place CHECK (
            Place IN ('suburb', 'neighbourhood', 'quarter') AND DATALENGTH(Place) = LEN(Place)),
        CONSTRAINT CK_BarriosOsm_Nombre CHECK (DATALENGTH(Nombre) > 0),
        CONSTRAINT CK_BarriosOsm_Geom CHECK (
            Geom.STSrid = 4326 AND Geom.STGeometryType() = N'Point' AND Geom.STIsEmpty() = 0
            AND Geom.STX BETWEEN -180 AND 180 AND Geom.STY BETWEEN -90 AND 90)
    );
END;

COMMIT TRANSACTION;
GO
