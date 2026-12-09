USE VisorDatosSIG;
GO

/* =========================================================================
   Script 19: Alertas por pronóstico de lluvia (Alerta Cruceña, Etapa 9.4, T26)
   Sistema: VisorDatosSIG / Alerta Cruceña (plan de feria, secciones 6 E9.4,
            7.5 y 8; D8, D23, D35, P9, V35)
   Depende de: 11_Red_Vial.sql (RedDrenaje), 13_cuentas.sql (Cuentas,
               NotificacionesEnviadas), 15_Notificaciones.sql, 18_Analisis.sql.
   Idempotente: cada objeto se agrega solo si no existe; los umbrales se
   siembran una sola vez en NULL (sin valores inventados).

   - UmbralesAlertaLluvia: umbrales calibrados con eventos históricos por nivel
     (Amarilla, Naranja, Roja). Nacen en NULL con Fuente = NULL: ninguna alerta
     puede activarse hasta que una persona administradora cargue al menos un
     umbral con su fuente (CK_UmbralesAlertaLluvia_Fuente).
   - AlertasLluvia: lecturas de precipitación horaria observada y pronosticada
     de Open-Meteo (D35), nivel evaluado (SinUmbralCalibrado, Normal, Amarilla,
     Naranja, Roja), umbral aplicado y su fuente, vigencia. Solo aplica a
     anegamiento / Agua y drenaje (D23).
   - UX_NotificacionesEnviadas_TipoCuentaSinIncidente: deduplicación atómica de
     notificaciones de alerta de lluvia por (Tipo = 'AlertaLluvia:<id>', cuenta)
     en dbo.NotificacionesEnviadas, reutilizando la limpieza al eliminar cuenta.
   ========================================================================= */

-- 1. Umbrales calibrados por nivel (sembrados NULL hasta calibración con eventos históricos)
IF OBJECT_ID(N'dbo.UmbralesAlertaLluvia', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.UmbralesAlertaLluvia (
        Nivel VARCHAR(20) NOT NULL CONSTRAINT PK_UmbralesAlertaLluvia PRIMARY KEY,
        Orden TINYINT NOT NULL CONSTRAINT UQ_UmbralesAlertaLluvia_Orden UNIQUE,
        UmbralMm DECIMAL(8, 2) NULL,
        VentanaHoras TINYINT NOT NULL CONSTRAINT DF_UmbralesAlertaLluvia_Ventana DEFAULT (24),
        Fuente NVARCHAR(400) NULL,
        FechaCalibracion DATE NULL,
        ActualizadoPor UNIQUEIDENTIFIER NULL,
        FechaActualizacion DATETIME2(0) NULL,
        CONSTRAINT FK_UmbralesAlertaLluvia_Cuenta FOREIGN KEY (ActualizadoPor) REFERENCES dbo.Cuentas(IdCuenta),
        CONSTRAINT CK_UmbralesAlertaLluvia_Nivel CHECK (Nivel IN ('Amarilla', 'Naranja', 'Roja')),
        CONSTRAINT CK_UmbralesAlertaLluvia_Umbral CHECK (UmbralMm IS NULL OR UmbralMm > 0),
        CONSTRAINT CK_UmbralesAlertaLluvia_Ventana CHECK (VentanaHoras BETWEEN 1 AND 72),
        CONSTRAINT CK_UmbralesAlertaLluvia_Fuente CHECK (UmbralMm IS NULL OR (Fuente IS NOT NULL AND LEN(LTRIM(RTRIM(Fuente))) > 0))
    );
END;
GO

IF NOT EXISTS (SELECT 1 FROM dbo.UmbralesAlertaLluvia WHERE Nivel = 'Amarilla')
    INSERT dbo.UmbralesAlertaLluvia (Nivel, Orden, UmbralMm, VentanaHoras, Fuente) VALUES ('Amarilla', 1, NULL, 24, NULL);
IF NOT EXISTS (SELECT 1 FROM dbo.UmbralesAlertaLluvia WHERE Nivel = 'Naranja')
    INSERT dbo.UmbralesAlertaLluvia (Nivel, Orden, UmbralMm, VentanaHoras, Fuente) VALUES ('Naranja', 2, NULL, 24, NULL);
IF NOT EXISTS (SELECT 1 FROM dbo.UmbralesAlertaLluvia WHERE Nivel = 'Roja')
    INSERT dbo.UmbralesAlertaLluvia (Nivel, Orden, UmbralMm, VentanaHoras, Fuente) VALUES ('Roja', 3, NULL, 24, NULL);
GO

-- 2. Lecturas y alertas de lluvia de Open-Meteo (sección 7.5, D35)
IF OBJECT_ID(N'dbo.AlertasLluvia', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.AlertasLluvia (
        IdAlerta INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_AlertasLluvia PRIMARY KEY,
        FechaPronostico DATETIME2(0) NOT NULL,
        Fuente NVARCHAR(300) NOT NULL,
        LluviaObservadaMm DECIMAL(8, 2) NOT NULL,
        PrecipitacionMm DECIMAL(8, 2) NOT NULL,
        PrecipitacionMaxHorariaMm DECIMAL(8, 2) NOT NULL CONSTRAINT DF_AlertasLluvia_MaxHoraria DEFAULT (0),
        Nivel VARCHAR(25) NOT NULL,
        Umbral DECIMAL(8, 2) NULL,
        FuenteUmbral NVARCHAR(400) NULL,
        VigenteDesde DATETIME2(0) NOT NULL,
        VigenteHasta DATETIME2(0) NOT NULL,
        FechaRegistro DATETIME2(0) NOT NULL CONSTRAINT DF_AlertasLluvia_FechaRegistro DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT CK_AlertasLluvia_Nivel CHECK (Nivel IN ('SinUmbralCalibrado', 'Normal', 'Amarilla', 'Naranja', 'Roja')),
        CONSTRAINT CK_AlertasLluvia_Mm CHECK (LluviaObservadaMm >= 0 AND PrecipitacionMm >= 0 AND PrecipitacionMaxHorariaMm >= 0),
        CONSTRAINT CK_AlertasLluvia_Vigencia CHECK (VigenteHasta >= VigenteDesde),
        CONSTRAINT CK_AlertasLluvia_UmbralFuente CHECK (Umbral IS NULL OR (FuenteUmbral IS NOT NULL AND LEN(LTRIM(RTRIM(FuenteUmbral))) > 0))
    );
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_AlertasLluvia_FechaPronostico' AND object_id = OBJECT_ID(N'dbo.AlertasLluvia'))
BEGIN
    CREATE INDEX IX_AlertasLluvia_FechaPronostico ON dbo.AlertasLluvia(FechaPronostico DESC, IdAlerta DESC);
END;
GO

-- 3. Deduplicación de notificaciones por alerta de lluvia (sin IdIncidente)
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_NotificacionesEnviadas_TipoCuentaSinIncidente' AND object_id = OBJECT_ID(N'dbo.NotificacionesEnviadas'))
BEGIN
    CREATE UNIQUE INDEX UX_NotificacionesEnviadas_TipoCuentaSinIncidente
        ON dbo.NotificacionesEnviadas(Tipo, IdCuenta)
        WHERE IdCuenta IS NOT NULL AND IdIncidente IS NULL;
END;
GO

-- Diagnóstico de verificación
SELECT N'UmbralesAlertaLluvia' AS Objeto,
       CASE WHEN OBJECT_ID(N'dbo.UmbralesAlertaLluvia', N'U') IS NULL THEN 0 ELSE 1 END AS Existe
UNION ALL
SELECT N'AlertasLluvia',
       CASE WHEN OBJECT_ID(N'dbo.AlertasLluvia', N'U') IS NULL THEN 0 ELSE 1 END
UNION ALL
SELECT N'UX_NotificacionesEnviadas_TipoCuentaSinIncidente',
       CASE WHEN EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_NotificacionesEnviadas_TipoCuentaSinIncidente') THEN 1 ELSE 0 END;
GO
