USE VisorDatosSIG;
GO

/* =========================================================================
   Script 17: Cuadrillas de drenaje (Alerta Cruceña, Etapa 7, T22)
   Sistema: VisorDatosSIG / Alerta Cruceña (plan de feria, secciones 7.4 y 8;
            las rutas /api/cuadrillas/...)
   Depende de: 13_cuentas.sql (Cuentas) y 14_Incidentes.sql (Incidentes,
               RestriccionesTramo).
   Idempotente: cada objeto se crea solo si no existe. No toca filas.
   El módulo de agua (cortes y reconexiones) no se toca.

   - OrdenesCuadrilla: orden Correctiva (desde un incidente Validado de tipo
     sumidero tapado o canal desbordado) o Preventiva (reservada para la
     alerta de lluvia, sin incidente). Estados: Asignada y Observada
     (abiertas), Completada y Cancelada (finales). IdCuenta queda en NULL y
     se marca CuentaDesvinculadaEn al eliminar la cuenta de la cuadrilla.
   - UX_OrdenesCuadrilla_IncidenteAbierta: un incidente tiene a lo sumo una
     orden abierta.
   - EjecucionesCuadrilla: lo que la cuadrilla hizo en la calle (resultado,
     observación, foto privada sin EXIF, punto GPS SRID 4326, hora del
     dispositivo con su zona y hora de recepción). La foto se borra a los 90
     días (FotoEliminadaEn) y la fila queda.
   - UX_EjecucionesCuadrilla_CuentaClave: la clave Idempotency-Key es única
     por cuenta de cuadrilla (comparación exacta); un reintento de la cola
     sin conexión no crea otra ejecución.
   ========================================================================= */

-- 1. Órdenes de cuadrilla (sección 7.4)
IF OBJECT_ID(N'dbo.OrdenesCuadrilla', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.OrdenesCuadrilla (
        IdOrden UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_OrdenesCuadrilla PRIMARY KEY CLUSTERED,
        IdIncidente UNIQUEIDENTIFIER NULL,
        IdCuenta UNIQUEIDENTIFIER NULL,
        Tipo VARCHAR(10) NOT NULL,
        Estado VARCHAR(10) NOT NULL,
        Prioridad VARCHAR(5) NOT NULL,
        Indicaciones NVARCHAR(500) NULL,
        IdAsignadoPor UNIQUEIDENTIFIER NULL,
        FechaAsignacion DATETIME2 NOT NULL,
        FechaCierre DATETIME2 NULL,
        UltimoResultado VARCHAR(10) NULL,
        CuentaDesvinculadaEn DATETIME2 NULL,
        CONSTRAINT FK_OrdenesCuadrilla_Incidente FOREIGN KEY (IdIncidente) REFERENCES dbo.Incidentes(IdIncidente),
        CONSTRAINT FK_OrdenesCuadrilla_Cuenta FOREIGN KEY (IdCuenta) REFERENCES dbo.Cuentas(IdCuenta),
        CONSTRAINT FK_OrdenesCuadrilla_AsignadoPor FOREIGN KEY (IdAsignadoPor) REFERENCES dbo.Cuentas(IdCuenta),
        CONSTRAINT CK_OrdenesCuadrilla_Tipo CHECK (Tipo IN ('Correctiva', 'Preventiva')),
        CONSTRAINT CK_OrdenesCuadrilla_Estado CHECK (Estado IN ('Asignada', 'Observada', 'Completada', 'Cancelada')),
        CONSTRAINT CK_OrdenesCuadrilla_Prioridad CHECK (Prioridad IN ('Alta', 'Media', 'Baja')),
        CONSTRAINT CK_OrdenesCuadrilla_Incidente CHECK (Tipo = 'Preventiva' OR IdIncidente IS NOT NULL),
        CONSTRAINT CK_OrdenesCuadrilla_UltimoResultado CHECK (UltimoResultado IS NULL OR UltimoResultado IN ('Resuelto', 'NoResuelto', 'Observado')),
        CONSTRAINT CK_OrdenesCuadrilla_Cierre CHECK ((Estado IN ('Completada', 'Cancelada') AND FechaCierre IS NOT NULL) OR (Estado IN ('Asignada', 'Observada') AND FechaCierre IS NULL))
    );
END;
GO

-- 2. A lo sumo una orden abierta por incidente
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_OrdenesCuadrilla_IncidenteAbierta' AND object_id = OBJECT_ID(N'dbo.OrdenesCuadrilla'))
BEGIN
    CREATE UNIQUE INDEX UX_OrdenesCuadrilla_IncidenteAbierta ON dbo.OrdenesCuadrilla(IdIncidente) WHERE IdIncidente IS NOT NULL AND Estado IN ('Asignada', 'Observada');
END;
GO

-- 3. Órdenes de una cuadrilla por estado (GET /api/cuadrillas/mis-ordenes) y bandeja por fecha
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_OrdenesCuadrilla_Cuenta' AND object_id = OBJECT_ID(N'dbo.OrdenesCuadrilla'))
BEGIN
    CREATE INDEX IX_OrdenesCuadrilla_Cuenta ON dbo.OrdenesCuadrilla(IdCuenta, Estado) INCLUDE (FechaAsignacion);
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_OrdenesCuadrilla_Fecha' AND object_id = OBJECT_ID(N'dbo.OrdenesCuadrilla'))
BEGIN
    CREATE INDEX IX_OrdenesCuadrilla_Fecha ON dbo.OrdenesCuadrilla(FechaAsignacion DESC) INCLUDE (Estado, IdCuenta);
END;
GO

-- 4. Ejecuciones de cuadrilla (sección 7.4)
IF OBJECT_ID(N'dbo.EjecucionesCuadrilla', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.EjecucionesCuadrilla (
        IdEjecucion UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_EjecucionesCuadrilla PRIMARY KEY CLUSTERED,
        IdOrden UNIQUEIDENTIFIER NOT NULL,
        IdCuenta UNIQUEIDENTIFIER NULL,
        ClaveIdempotencia VARCHAR(100) COLLATE Latin1_General_BIN2 NOT NULL,
        HashSolicitud CHAR(64) NOT NULL,
        Resultado VARCHAR(10) NOT NULL,
        Observacion NVARCHAR(500) NULL,
        FotoClave VARCHAR(100) NULL,
        FotoEliminadaEn DATETIME2 NULL,
        Geom geometry NULL,
        FechaDispositivo DATETIMEOFFSET NOT NULL,
        FechaRecepcion DATETIME2 NOT NULL,
        CuentaDesvinculadaEn DATETIME2 NULL,
        CONSTRAINT FK_EjecucionesCuadrilla_Orden FOREIGN KEY (IdOrden) REFERENCES dbo.OrdenesCuadrilla(IdOrden),
        CONSTRAINT FK_EjecucionesCuadrilla_Cuenta FOREIGN KEY (IdCuenta) REFERENCES dbo.Cuentas(IdCuenta),
        CONSTRAINT CK_EjecucionesCuadrilla_Resultado CHECK (Resultado IN ('Resuelto', 'NoResuelto', 'Observado')),
        CONSTRAINT CK_EjecucionesCuadrilla_Srid CHECK (Geom IS NULL OR Geom.STSrid = 4326)
    );
END;
GO

-- 5. La clave de idempotencia es única por cuenta de cuadrilla (las ejecuciones anónimas no compiten)
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_EjecucionesCuadrilla_CuentaClave' AND object_id = OBJECT_ID(N'dbo.EjecucionesCuadrilla'))
BEGIN
    CREATE UNIQUE INDEX UX_EjecucionesCuadrilla_CuentaClave ON dbo.EjecucionesCuadrilla(IdCuenta, ClaveIdempotencia) WHERE IdCuenta IS NOT NULL;
END;
GO

-- 6. Ejecuciones de una orden
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_EjecucionesCuadrilla_Orden' AND object_id = OBJECT_ID(N'dbo.EjecucionesCuadrilla'))
BEGIN
    CREATE INDEX IX_EjecucionesCuadrilla_Orden ON dbo.EjecucionesCuadrilla(IdOrden, FechaRecepcion);
END;
GO

-- 7. Retención de fotos (90 días): solo las que todavía existen
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_EjecucionesCuadrilla_FotosPendientes' AND object_id = OBJECT_ID(N'dbo.EjecucionesCuadrilla'))
BEGIN
    CREATE INDEX IX_EjecucionesCuadrilla_FotosPendientes ON dbo.EjecucionesCuadrilla(FechaRecepcion) WHERE FotoClave IS NOT NULL AND FotoEliminadaEn IS NULL;
END;
GO

-- Diagnóstico de verificación
SELECT N'OrdenesCuadrilla' AS Objeto,
       CASE WHEN OBJECT_ID(N'dbo.OrdenesCuadrilla', N'U') IS NULL THEN 0 ELSE 1 END AS Existe
UNION ALL
SELECT N'EjecucionesCuadrilla',
       CASE WHEN OBJECT_ID(N'dbo.EjecucionesCuadrilla', N'U') IS NULL THEN 0 ELSE 1 END
UNION ALL
SELECT N'UX_OrdenesCuadrilla_IncidenteAbierta',
       CASE WHEN EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_OrdenesCuadrilla_IncidenteAbierta') THEN 1 ELSE 0 END
UNION ALL
SELECT N'UX_EjecucionesCuadrilla_CuentaClave',
       CASE WHEN EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_EjecucionesCuadrilla_CuentaClave') THEN 1 ELSE 0 END;
GO
