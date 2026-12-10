USE VisorDatosSIG;
GO

/* =========================================================================
   Script 29: tipos de incidente que generan órdenes de cuadrilla (T74, S34).
   Depende de: 14_Incidentes.sql (TiposIncidente).
   Interruptor por tipo «Genera orden de cuadrilla», que se cambia desde
   Administración. Al agregar la columna arrancan encendidos SumideroTapado,
   CanalDesbordado, CalleAnegada y CalleBloqueada; los demás quedan en 0.
   La columna y esa configuración inicial se aplican juntas: al repetir el
   script se conservan los cambios hechos por Administración.
   ========================================================================= */

SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;

BEGIN TRY
    BEGIN TRANSACTION;

    IF COL_LENGTH(N'dbo.TiposIncidente', N'GeneraOrdenCuadrilla') IS NULL
    BEGIN
        ALTER TABLE dbo.TiposIncidente ADD GeneraOrdenCuadrilla BIT NOT NULL
            CONSTRAINT DF_TiposIncidente_GeneraOrdenCuadrilla DEFAULT (0);

        -- Compilar la actualización después de crear la columna.
        EXEC sys.sp_executesql N'
            UPDATE dbo.TiposIncidente
            SET GeneraOrdenCuadrilla = 1
            WHERE Codigo IN (''SumideroTapado'', ''CanalDesbordado'', ''CalleAnegada'', ''CalleBloqueada'');';
    END;

    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
GO
