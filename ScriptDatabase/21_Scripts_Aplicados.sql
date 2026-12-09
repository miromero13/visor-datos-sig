USE VisorDatosSIG;
GO

/* =========================================================================
   Script 21: Registro de scripts aplicados (Alerta Cruceña, T35)

   La inicialización del contenedor (--container-bootstrap) anota acá cada script idempotente (11 en adelante) que
   aplicó. En una base ya inicializada aplica solo los que faltan, en orden, y nunca vuelve a correr los scripts 01–10
   del módulo de agua. Ver backend/docs/sqlserver-compose.md.

   Idempotente: crea la tabla vacía solo si falta. No borra ni cambia nada existente y no carga filas.
   ========================================================================= */

IF OBJECT_ID(N'dbo.ScriptsAplicados', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.ScriptsAplicados (
        Script NVARCHAR(200) NOT NULL CONSTRAINT PK_ScriptsAplicados PRIMARY KEY,
        FechaAplicacion DATETIME2(0) NOT NULL CONSTRAINT DF_ScriptsAplicados_Fecha DEFAULT (SYSUTCDATETIME())
    );
END;
GO
