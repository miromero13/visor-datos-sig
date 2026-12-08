USE VisorDatosSIG;
GO

/* =========================================================================
   Script 13: Cuentas de Alerta Cruceña, roles, lugares guardados,
              dispositivos push, suscripciones por zona y notificaciones
   Sistema: VisorDatosSIG / Alerta Cruceña (plan de la feria, sección 7.2)
   Idempotente: cada objeto se crea solo si no existe.

   - Cuentas propias de Alerta Cruceña (Google). Las cuentas locales del
     módulo de agua (dbo.Usuarios) no cambian; IdUsuarioLocal es el vínculo
     opcional de una persona del equipo (D30).
   - CeldaH3: índice H3 como BIGINT (64 bits, el bit alto siempre es 0).
   - Geom: geography POINT en WGS 84 (SRID 4326).
   - Eliminar una cuenta borra sus lugares, dispositivos, suscripciones y
     notificaciones, quita sus roles y su vínculo local, y limpia sus datos
     personales; la fila queda con Estado = 'Eliminada' (sección 14).
   ========================================================================= */

-- 1. Cuentas
IF OBJECT_ID(N'dbo.Cuentas', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Cuentas (
        IdCuenta UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_Cuentas PRIMARY KEY,
        GoogleSub NVARCHAR(255) NULL,
        IdUsuarioLocal INT NULL,
        Email NVARCHAR(320) NULL,
        EmailVerificado BIT NOT NULL CONSTRAINT DF_Cuentas_EmailVerificado DEFAULT (0),
        Nombre NVARCHAR(200) NULL,
        Estado VARCHAR(20) NOT NULL CONSTRAINT DF_Cuentas_Estado DEFAULT ('Activa'),
        FechaAlta DATETIME2 NOT NULL CONSTRAINT DF_Cuentas_FechaAlta DEFAULT (SYSUTCDATETIME()),
        UltimoAcceso DATETIME2 NULL,
        FechaEliminacion DATETIME2 NULL,
        CONSTRAINT FK_Cuentas_Usuarios FOREIGN KEY (IdUsuarioLocal) REFERENCES dbo.Usuarios(IdUsuario),
        CONSTRAINT CK_Cuentas_Estado CHECK (Estado IN ('Activa', 'Suspendida', 'Eliminada')),
        CONSTRAINT CK_Cuentas_Eliminada CHECK (Estado <> 'Eliminada' OR (GoogleSub IS NULL AND IdUsuarioLocal IS NULL AND Email IS NULL AND Nombre IS NULL AND FechaEliminacion IS NOT NULL))
    );
END;
GO

-- GoogleSub y el vínculo local son únicos solo cuando existen (varias cuentas pueden tener NULL).
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_Cuentas_GoogleSub' AND object_id = OBJECT_ID(N'dbo.Cuentas'))
BEGIN
    CREATE UNIQUE INDEX UX_Cuentas_GoogleSub ON dbo.Cuentas(GoogleSub) WHERE GoogleSub IS NOT NULL;
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_Cuentas_IdUsuarioLocal' AND object_id = OBJECT_ID(N'dbo.Cuentas'))
BEGIN
    CREATE UNIQUE INDEX UX_Cuentas_IdUsuarioLocal ON dbo.Cuentas(IdUsuarioLocal) WHERE IdUsuarioLocal IS NOT NULL;
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Cuentas_Estado' AND object_id = OBJECT_ID(N'dbo.Cuentas'))
BEGIN
    CREATE INDEX IX_Cuentas_Estado ON dbo.Cuentas(Estado, FechaAlta DESC);
END;
GO

-- 2. Roles por cuenta. AsignadoPor es la cuenta administradora que asignó el rol (NULL: rol inicial Ciudadano).
IF OBJECT_ID(N'dbo.CuentaRoles', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.CuentaRoles (
        IdCuenta UNIQUEIDENTIFIER NOT NULL,
        Rol VARCHAR(20) NOT NULL,
        AsignadoPor UNIQUEIDENTIFIER NULL,
        FechaAsignacion DATETIME2 NOT NULL CONSTRAINT DF_CuentaRoles_Fecha DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT PK_CuentaRoles PRIMARY KEY (IdCuenta, Rol),
        CONSTRAINT FK_CuentaRoles_Cuentas FOREIGN KEY (IdCuenta) REFERENCES dbo.Cuentas(IdCuenta),
        CONSTRAINT FK_CuentaRoles_AsignadoPor FOREIGN KEY (AsignadoPor) REFERENCES dbo.Cuentas(IdCuenta),
        CONSTRAINT CK_CuentaRoles_Rol CHECK (Rol IN ('Ciudadano', 'Validador', 'Cuadrilla', 'Administrador'))
    );
END;
GO

-- 3. Lugares guardados para avisos
IF OBJECT_ID(N'dbo.LugaresGuardados', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.LugaresGuardados (
        IdLugar UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_LugaresGuardados PRIMARY KEY,
        IdCuenta UNIQUEIDENTIFIER NOT NULL,
        Nombre NVARCHAR(100) NOT NULL,
        Geom geography NOT NULL,
        CeldaH3 BIGINT NOT NULL,
        RecibirAvisos BIT NOT NULL CONSTRAINT DF_LugaresGuardados_RecibirAvisos DEFAULT (1),
        FechaAlta DATETIME2 NOT NULL CONSTRAINT DF_LugaresGuardados_FechaAlta DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT FK_LugaresGuardados_Cuentas FOREIGN KEY (IdCuenta) REFERENCES dbo.Cuentas(IdCuenta)
    );
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_LugaresGuardados_Cuenta' AND object_id = OBJECT_ID(N'dbo.LugaresGuardados'))
BEGIN
    CREATE INDEX IX_LugaresGuardados_Cuenta ON dbo.LugaresGuardados(IdCuenta);
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_LugaresGuardados_Celda' AND object_id = OBJECT_ID(N'dbo.LugaresGuardados'))
BEGIN
    CREATE INDEX IX_LugaresGuardados_Celda ON dbo.LugaresGuardados(CeldaH3) INCLUDE (IdCuenta, RecibirAvisos);
END;
GO

-- 4. Dispositivos para notificaciones push (FCM)
IF OBJECT_ID(N'dbo.DispositivosPush', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.DispositivosPush (
        IdDispositivo UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_DispositivosPush PRIMARY KEY,
        IdCuenta UNIQUEIDENTIFIER NOT NULL,
        TokenFcm NVARCHAR(512) NOT NULL,
        Plataforma VARCHAR(20) NOT NULL CONSTRAINT DF_DispositivosPush_Plataforma DEFAULT ('Android'),
        FechaRegistro DATETIME2 NOT NULL CONSTRAINT DF_DispositivosPush_FechaRegistro DEFAULT (SYSUTCDATETIME()),
        UltimoUso DATETIME2 NULL,
        Activo BIT NOT NULL CONSTRAINT DF_DispositivosPush_Activo DEFAULT (1),
        CONSTRAINT FK_DispositivosPush_Cuentas FOREIGN KEY (IdCuenta) REFERENCES dbo.Cuentas(IdCuenta),
        CONSTRAINT UQ_DispositivosPush_TokenFcm UNIQUE (TokenFcm),
        CONSTRAINT CK_DispositivosPush_Plataforma CHECK (Plataforma IN ('Android', 'Web'))
    );
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_DispositivosPush_Cuenta' AND object_id = OBJECT_ID(N'dbo.DispositivosPush'))
BEGIN
    CREATE INDEX IX_DispositivosPush_Cuenta ON dbo.DispositivosPush(IdCuenta, Activo);
END;
GO

-- 5. Suscripciones por zona (celda H3, opcionalmente ligada a un lugar guardado)
IF OBJECT_ID(N'dbo.SuscripcionesZona', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.SuscripcionesZona (
        IdSuscripcion UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_SuscripcionesZona PRIMARY KEY,
        IdCuenta UNIQUEIDENTIFIER NOT NULL,
        CeldaH3 BIGINT NOT NULL,
        IdLugar UNIQUEIDENTIFIER NULL,
        Tipo VARCHAR(20) NOT NULL,
        CONSTRAINT FK_SuscripcionesZona_Cuentas FOREIGN KEY (IdCuenta) REFERENCES dbo.Cuentas(IdCuenta),
        CONSTRAINT FK_SuscripcionesZona_Lugares FOREIGN KEY (IdLugar) REFERENCES dbo.LugaresGuardados(IdLugar),
        CONSTRAINT CK_SuscripcionesZona_Tipo CHECK (Tipo IN ('Lluvia', 'Incidentes')),
        CONSTRAINT UQ_SuscripcionesZona UNIQUE (IdCuenta, CeldaH3, Tipo)
    );
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_SuscripcionesZona_Celda' AND object_id = OBJECT_ID(N'dbo.SuscripcionesZona'))
BEGIN
    CREATE INDEX IX_SuscripcionesZona_Celda ON dbo.SuscripcionesZona(CeldaH3, Tipo) INCLUDE (IdCuenta);
END;
GO

-- 6. Notificaciones enviadas (a una cuenta o a una celda). IdIncidente queda sin FK hasta que exista dbo.Incidentes (Etapa 5).
IF OBJECT_ID(N'dbo.NotificacionesEnviadas', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.NotificacionesEnviadas (
        IdNotificacion BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT PK_NotificacionesEnviadas PRIMARY KEY,
        Tipo VARCHAR(30) NOT NULL,
        IdCuenta UNIQUEIDENTIFIER NULL,
        CeldaH3 BIGINT NULL,
        IdIncidente UNIQUEIDENTIFIER NULL,
        FechaEnvio DATETIME2 NOT NULL CONSTRAINT DF_NotificacionesEnviadas_Fecha DEFAULT (SYSUTCDATETIME()),
        Resultado VARCHAR(30) NOT NULL,
        CONSTRAINT FK_NotificacionesEnviadas_Cuentas FOREIGN KEY (IdCuenta) REFERENCES dbo.Cuentas(IdCuenta),
        CONSTRAINT CK_NotificacionesEnviadas_Destino CHECK (IdCuenta IS NOT NULL OR CeldaH3 IS NOT NULL)
    );
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_NotificacionesEnviadas_Cuenta' AND object_id = OBJECT_ID(N'dbo.NotificacionesEnviadas'))
BEGIN
    CREATE INDEX IX_NotificacionesEnviadas_Cuenta ON dbo.NotificacionesEnviadas(IdCuenta, FechaEnvio DESC) WHERE IdCuenta IS NOT NULL;
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_NotificacionesEnviadas_Incidente' AND object_id = OBJECT_ID(N'dbo.NotificacionesEnviadas'))
BEGIN
    CREATE INDEX IX_NotificacionesEnviadas_Incidente ON dbo.NotificacionesEnviadas(IdIncidente) WHERE IdIncidente IS NOT NULL;
END;
GO

-- Diagnóstico de verificación
SELECT t.name AS Tabla,
       (SELECT COUNT(*) FROM sys.columns c WHERE c.object_id = t.object_id) AS TotalColumnas,
       (SELECT COUNT(*) FROM sys.indexes i WHERE i.object_id = t.object_id AND i.is_hypothetical = 0) AS TotalIndices
FROM sys.tables t
WHERE t.name IN (N'Cuentas', N'CuentaRoles', N'LugaresGuardados', N'DispositivosPush', N'SuscripcionesZona', N'NotificacionesEnviadas')
ORDER BY t.name;
GO
