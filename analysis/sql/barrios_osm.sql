-- Plantilla T64: no ejecutar directamente. Generar con python -m alerta_analysis.barrios_osm.
-- Ejecutar el lote generado con sqlcmd -b -I -x -d VisorDatosSIG -i <archivo>.
:on error exit
SET NOCOUNT ON;
SET XACT_ABORT ON;

IF DB_NAME() <> N'VisorDatosSIG'
    THROW 50260, N'La carga requiere la base confirmada VisorDatosSIG.', 1;
IF OBJECT_ID(N'dbo.BarriosOsmCarga', N'U') IS NULL OR OBJECT_ID(N'dbo.BarriosOsm', N'U') IS NULL
    THROW 50261, N'Falta el esquema: aplicar primero ScriptDatabase/26_Barrios_Osm.sql.', 1;
GO

CREATE TABLE #BarriosCarga (
    OsmId BIGINT NOT NULL PRIMARY KEY,
    Place VARCHAR(13) COLLATE Latin1_General_100_BIN2 NOT NULL
        CHECK (Place IN ('suburb', 'neighbourhood', 'quarter') AND DATALENGTH(Place) = LEN(Place)),
    Nombre NVARCHAR(MAX) NOT NULL CHECK (DATALENGTH(Nombre) > 0),
    LonE7 INT NOT NULL,
    LatE7 INT NOT NULL
);

/* BARRIOS_OSM_DATOS */

IF EXISTS (SELECT 1 FROM #BarriosCarga WHERE LonE7 NOT BETWEEN @Oeste AND @Este
                                            OR LatE7 NOT BETWEEN @Sur AND @Norte)
    THROW 50262, N'Hay lugares fuera del recorte esperado.', 1;
IF EXISTS (
    SELECT 1 FROM #BarriosCarga
    HAVING COUNT_BIG(CASE WHEN Place = 'suburb' THEN 1 END) <> @Suburb
        OR COUNT_BIG(CASE WHEN Place = 'neighbourhood' THEN 1 END) <> @Neighbourhood
        OR COUNT_BIG(CASE WHEN Place = 'quarter' THEN 1 END) <> @Quarter)
    THROW 50263, N'El lote no coincide con el conteo declarado por categoría.', 1;

DECLARE @Total BIGINT = @Suburb + @Neighbourhood + @Quarter;
DECLARE @IdArchivoGrafo INT, @IdInstantanea INT, @Activos BIGINT, @SumaActiva CHAR(64);
DECLARE @SumaCargada CHAR(64), @Resultado VARCHAR(12), @Insertados BIGINT = 0;

BEGIN TRY
    BEGIN TRANSACTION;

    -- Tomar la instantánea del único archivo vigente, no la última fila con ese PBF.
    -- Mantener la vigencia bloqueada hasta el commit, incluso durante otra publicación.
    SELECT @Activos = COUNT_BIG(*), @IdArchivoGrafo = MAX(IdArchivoGrafo),
           @IdInstantanea = MAX(IdInstantanea), @SumaActiva = MAX(Suma)
    FROM dbo.ArchivosGrafo WITH (UPDLOCK, HOLDLOCK)
    WHERE Vigente = 1;

    IF @Activos <> 1 OR @SumaActiva <> @GrafoEsperado
        THROW 50264, N'El archivo de grafo vigente no es único o su SHA-256 no coincide.', 1;

    IF NOT EXISTS (
        SELECT 1 FROM dbo.InstantaneasOsm WITH (HOLDLOCK)
        WHERE IdInstantanea = @IdInstantanea AND UsadoPor = 'Grafo'
          AND Suma = @PbfEsperado AND FechaExtracto = @FechaEsperada)
        THROW 50265, N'La instantánea vigente no corresponde al SHA-256 y fecha del PBF.', 1;

    SELECT @SumaCargada = SumaGrafo
    FROM dbo.BarriosOsmCarga WITH (UPDLOCK, HOLDLOCK)
    WHERE IdInstantanea = @IdInstantanea;

    IF @SumaCargada IS NULL
    BEGIN
        INSERT dbo.BarriosOsmCarga (IdInstantanea, SumaGrafo, OesteE7, SurE7, EsteE7, NorteE7)
        VALUES (@IdInstantanea, @GrafoEsperado, @Oeste, @Sur, @Este, @Norte);

        INSERT dbo.BarriosOsm (IdInstantanea, OsmId, Place, Nombre, Geom)
        SELECT @IdInstantanea, OsmId, Place, Nombre, geometry::Point(LonE7 / 1.0E7, LatE7 / 1.0E7, 4326)
        FROM #BarriosCarga;
        SET @Insertados = ROWCOUNT_BIG();
        SET @Resultado = CASE WHEN @Total = 0 THEN 'Vacio' ELSE 'Cargado' END;
    END
    ELSE
    BEGIN
        -- Comparar el conjunto completo, incluso espacios finales, sin agregar ni quitar lugares.
        IF NOT EXISTS (
            SELECT 1 FROM dbo.BarriosOsmCarga
            WHERE IdInstantanea = @IdInstantanea
              AND OesteE7 = @Oeste AND SurE7 = @Sur AND EsteE7 = @Este AND NorteE7 = @Norte)
            OR (SELECT COUNT_BIG(*) FROM dbo.BarriosOsm WITH (HOLDLOCK)
                WHERE IdInstantanea = @IdInstantanea) <> @Total
            OR EXISTS (
                SELECT 1 FROM #BarriosCarga c
                LEFT JOIN dbo.BarriosOsm b WITH (HOLDLOCK)
                    ON b.IdInstantanea = @IdInstantanea AND b.OsmId = c.OsmId
                WHERE b.OsmId IS NULL OR b.Place <> c.Place
                   OR DATALENGTH(b.Nombre) <> DATALENGTH(c.Nombre)
                   OR CONVERT(VARBINARY(MAX), b.Nombre) <> CONVERT(VARBINARY(MAX), c.Nombre)
                   OR b.Geom.STX <> c.LonE7 / 1.0E7 OR b.Geom.STY <> c.LatE7 / 1.0E7)
            THROW 50266, N'La instantánea ya tiene un recorte o contenido distinto; no se modificó.', 1;

        SET @Resultado = 'SinCambios';
        IF @SumaCargada <> @GrafoEsperado
        BEGIN
            -- Un grafo reconstruido puede compartir PBF, recorte y lugares.
            UPDATE dbo.BarriosOsmCarga SET SumaGrafo = @GrafoEsperado WHERE IdInstantanea = @IdInstantanea;
            SET @Resultado = 'Reasociado';
        END;
    END;

    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;

SELECT @Resultado AS Resultado, @IdArchivoGrafo AS IdArchivoGrafo, @IdInstantanea AS IdInstantanea,
       @Total AS Lugares, @Insertados AS Insertados, @Suburb AS Suburb,
       @Neighbourhood AS Neighbourhood, @Quarter AS Quarter;
GO
