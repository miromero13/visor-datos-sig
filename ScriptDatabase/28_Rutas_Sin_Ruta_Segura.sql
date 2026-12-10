USE VisorDatosSIG;
GO

-- T70 / S32, contrato C8. Depende de 12_Ruteo.sql. Sin datos precargados.
-- dbo.RutasSolicitadas admite el resultado 'SinRutaSegura' (409 de POST /api/rutas: no hay ruta que evite
-- los bloqueos vigentes). Solo amplía la columna y la lista permitida; no toca filas.
SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF EXISTS (
    SELECT 1 FROM sys.check_constraints
    WHERE name = N'CK_RutasSolicitadas_Resultado'
      AND parent_object_id = OBJECT_ID(N'dbo.RutasSolicitadas')
      AND definition NOT LIKE N'%SinRutaSegura%')
    ALTER TABLE dbo.RutasSolicitadas DROP CONSTRAINT CK_RutasSolicitadas_Resultado;

IF EXISTS (
    SELECT 1 FROM sys.columns
    WHERE object_id = OBJECT_ID(N'dbo.RutasSolicitadas')
      AND name = N'Resultado'
      AND max_length < 16)
    ALTER TABLE dbo.RutasSolicitadas ALTER COLUMN Resultado VARCHAR(16) NOT NULL;

COMMIT TRANSACTION;
GO

SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
SET XACT_ABORT ON;

IF OBJECT_ID(N'dbo.RutasSolicitadas', N'U') IS NOT NULL
   AND NOT EXISTS (
    SELECT 1 FROM sys.check_constraints
    WHERE name = N'CK_RutasSolicitadas_Resultado'
      AND parent_object_id = OBJECT_ID(N'dbo.RutasSolicitadas'))
    ALTER TABLE dbo.RutasSolicitadas ADD CONSTRAINT CK_RutasSolicitadas_Resultado
        CHECK (Resultado IN ('Ruta', 'SinRuta', 'FueraDeRed', 'SinRutaSegura'));
GO
