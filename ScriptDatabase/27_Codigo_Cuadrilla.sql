USE VisorDatosSIG;
GO

-- T68 / Sala D10. Depende de 13_cuentas.sql. Sin datos precargados.
SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
SET XACT_ABORT ON;

IF COL_LENGTH(N'dbo.Cuentas', N'CodigoCuadrilla') IS NULL
    ALTER TABLE dbo.Cuentas ADD CodigoCuadrilla VARCHAR(8) COLLATE Latin1_General_100_BIN2 NULL;
GO

SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF NOT EXISTS (
    SELECT 1 FROM sys.check_constraints
    WHERE name = N'CK_Cuentas_CodigoCuadrilla' AND parent_object_id = OBJECT_ID(N'dbo.Cuentas'))
    ALTER TABLE dbo.Cuentas ADD CONSTRAINT CK_Cuentas_CodigoCuadrilla
        CHECK (CodigoCuadrilla IS NULL OR (DATALENGTH(CodigoCuadrilla) BETWEEN 1 AND 8 AND CodigoCuadrilla NOT LIKE '%[^A-Z0-9-]%'));

IF NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE name = N'UX_Cuentas_CodigoCuadrilla' AND object_id = OBJECT_ID(N'dbo.Cuentas'))
    CREATE UNIQUE INDEX UX_Cuentas_CodigoCuadrilla ON dbo.Cuentas(CodigoCuadrilla) WHERE CodigoCuadrilla IS NOT NULL;

COMMIT TRANSACTION;
GO
