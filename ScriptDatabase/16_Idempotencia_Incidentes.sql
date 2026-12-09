USE VisorDatosSIG;
GO

/* =========================================================================
   Script 16: Idempotency-Key de los reportes (Alerta Cruceña, T12c)
   Sistema: VisorDatosSIG / Alerta Cruceña (plan de feria, sección 8;
            POST /api/incidentes)
   Depende de: 13_cuentas.sql (Cuentas) y 14_Incidentes.sql (Incidentes).
   Idempotente: cada objeto se agrega solo si no existe. No toca filas.

   - IncidentesIdempotencia: la clave Idempotency-Key que mandó una cuenta
     con su reporte, el SHA-256 del reporte y el incidente que creó. La
     clave es única por cuenta (PK IdCuenta, Clave) y se compara exacta
     (intercalación binaria). La API la recuerda al menos 7 días
     (Incidentes__IdempotenciaDias) y después la borra el trabajo de
     expiración; al eliminar la cuenta se borran sus claves.
   - IX_IncidentesIdempotencia_Fecha: el borrado de claves vencidas no
     recorre toda la tabla.
   ========================================================================= */

-- 1. Claves de idempotencia por cuenta
IF OBJECT_ID(N'dbo.IncidentesIdempotencia', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.IncidentesIdempotencia (
        IdCuenta UNIQUEIDENTIFIER NOT NULL,
        Clave VARCHAR(100) COLLATE Latin1_General_BIN2 NOT NULL,
        HashSolicitud CHAR(64) NOT NULL,
        IdIncidente UNIQUEIDENTIFIER NOT NULL,
        FechaRegistro DATETIME2 NOT NULL,
        CONSTRAINT PK_IncidentesIdempotencia PRIMARY KEY CLUSTERED (IdCuenta, Clave),
        CONSTRAINT FK_IncidentesIdempotencia_Cuenta FOREIGN KEY (IdCuenta) REFERENCES dbo.Cuentas(IdCuenta),
        CONSTRAINT FK_IncidentesIdempotencia_Incidente FOREIGN KEY (IdIncidente) REFERENCES dbo.Incidentes(IdIncidente)
    );
END;
GO

-- 2. Claves por fecha (borrado de las vencidas)
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_IncidentesIdempotencia_Fecha' AND object_id = OBJECT_ID(N'dbo.IncidentesIdempotencia'))
BEGIN
    CREATE INDEX IX_IncidentesIdempotencia_Fecha ON dbo.IncidentesIdempotencia(FechaRegistro);
END;
GO

-- Diagnóstico de verificación
SELECT N'IncidentesIdempotencia' AS Objeto,
       CASE WHEN OBJECT_ID(N'dbo.IncidentesIdempotencia', N'U') IS NULL THEN 0 ELSE 1 END AS Existe
UNION ALL
SELECT N'IX_IncidentesIdempotencia_Fecha',
       CASE WHEN EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_IncidentesIdempotencia_Fecha') THEN 1 ELSE 0 END;
GO
