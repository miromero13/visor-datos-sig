USE VisorDatosSIG;
GO

/* =========================================================================
   Script 25: Prioridad del tipo de incidente (Sala de situación, D8–D9).
   Depende de: 14_Incidentes.sql (TiposIncidente).
   Al agregar la columna, CalleBloqueada y CanalDesbordado arrancan en 1
   (el más antiguo desempata). Los demás quedan NULL. La columna y esa
   configuración inicial se aplican juntas: al repetir el script, se
   conservan las prioridades numéricas y las borradas por Administración.
   ========================================================================= */

SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;

BEGIN TRY
    BEGIN TRANSACTION;

    IF COL_LENGTH(N'dbo.TiposIncidente', N'Prioridad') IS NULL
    BEGIN
        ALTER TABLE dbo.TiposIncidente ADD Prioridad INT NULL
            CONSTRAINT CK_TiposIncidente_Prioridad CHECK (Prioridad >= 1);

        -- Compilar la actualización después de crear la columna.
        EXEC sys.sp_executesql N'
            UPDATE dbo.TiposIncidente
            SET Prioridad = 1
            WHERE Codigo IN (''CalleBloqueada'', ''CanalDesbordado'');';
    END;

    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
GO
