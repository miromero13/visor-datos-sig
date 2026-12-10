USE VisorDatosSIG;
GO

/* =========================================================================
   Script 24: Posición GPS de las cuadrillas durante el turno (Alerta Cruceña,
              Sala de situación fase 5, contrato C7, decisión D1)
   Sistema: VisorDatosSIG / Alerta Cruceña (backend/docs/cuadrillas-posicion.md)
   Depende de: 13_cuentas.sql (Cuentas).
   Idempotente: cada objeto se crea solo si no existe. No toca filas.
   El módulo de agua (cortes y reconexiones) no se toca.

   - PosicionesCuadrilla: un punto por envío de la app de la cuadrilla con el
     turno iniciado (a lo sumo uno cada 5 s por cuenta): lat/lon WGS 84,
     precisión, rumbo y velocidad opcionales, hora del dispositivo con su
     zona, hora de recepción del servidor, ejecuciones en cola sin enviar y
     el turno (activo o fin). Es un dato personal: retención corta
     (Cuadrillas__RetencionPosicionesHoras, 24 h por defecto) con borrado
     por un proceso de la API; al eliminar la cuenta se borran sus puntos.
   - IX_PosicionesCuadrilla_CuentaFecha: último punto de cada cuenta y control
     de los 5 s.
   - IX_PosicionesCuadrilla_FechaRecepcion: borrado por retención.
   ========================================================================= */

SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

-- 1. Posiciones de cuadrilla (contrato C7)
IF OBJECT_ID(N'dbo.PosicionesCuadrilla', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.PosicionesCuadrilla (
        IdPosicion BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT PK_PosicionesCuadrilla PRIMARY KEY CLUSTERED,
        IdCuenta UNIQUEIDENTIFIER NOT NULL,
        Lat FLOAT NOT NULL,
        Lon FLOAT NOT NULL,
        PrecisionM FLOAT NULL,
        RumboGrados FLOAT NULL,
        VelocidadMs FLOAT NULL,
        FechaDispositivo DATETIMEOFFSET NOT NULL,
        FechaRecepcion DATETIME2 NOT NULL,
        EjecucionesEnCola INT NOT NULL,
        Turno VARCHAR(6) NOT NULL,
        CONSTRAINT FK_PosicionesCuadrilla_Cuenta FOREIGN KEY (IdCuenta) REFERENCES dbo.Cuentas(IdCuenta),
        CONSTRAINT CK_PosicionesCuadrilla_Coordenadas CHECK (Lat BETWEEN -90 AND 90 AND Lon BETWEEN -180 AND 180),
        CONSTRAINT CK_PosicionesCuadrilla_Medidas CHECK ((PrecisionM IS NULL OR PrecisionM >= 0) AND (VelocidadMs IS NULL OR VelocidadMs >= 0) AND (RumboGrados IS NULL OR (RumboGrados >= 0 AND RumboGrados < 360))),
        CONSTRAINT CK_PosicionesCuadrilla_Cola CHECK (EjecucionesEnCola >= 0),
        CONSTRAINT CK_PosicionesCuadrilla_Turno CHECK (Turno IN ('activo', 'fin'))
    );
END;
GO

-- 2. Último punto de cada cuenta y control de un punto cada 5 s
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_PosicionesCuadrilla_CuentaFecha' AND object_id = OBJECT_ID(N'dbo.PosicionesCuadrilla'))
BEGIN
    CREATE INDEX IX_PosicionesCuadrilla_CuentaFecha ON dbo.PosicionesCuadrilla(IdCuenta, FechaRecepcion DESC, IdPosicion DESC);
END;
GO

-- 3. Borrado por retención
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_PosicionesCuadrilla_FechaRecepcion' AND object_id = OBJECT_ID(N'dbo.PosicionesCuadrilla'))
BEGIN
    CREATE INDEX IX_PosicionesCuadrilla_FechaRecepcion ON dbo.PosicionesCuadrilla(FechaRecepcion);
END;
GO

-- Diagnóstico de verificación
SELECT N'PosicionesCuadrilla' AS Objeto,
       CASE WHEN OBJECT_ID(N'dbo.PosicionesCuadrilla', N'U') IS NULL THEN 0 ELSE 1 END AS Existe
UNION ALL
SELECT N'IX_PosicionesCuadrilla_CuentaFecha',
       CASE WHEN EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_PosicionesCuadrilla_CuentaFecha') THEN 1 ELSE 0 END
UNION ALL
SELECT N'IX_PosicionesCuadrilla_FechaRecepcion',
       CASE WHEN EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_PosicionesCuadrilla_FechaRecepcion') THEN 1 ELSE 0 END;
GO
