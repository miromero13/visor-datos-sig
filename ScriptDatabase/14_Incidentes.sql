USE VisorDatosSIG;
GO

/* =========================================================================
   Script 14: Incidentes, tipos de incidente, entidades responsables y
              anegamientos históricos
   Sistema: VisorDatosSIG / Alerta Cruceña (plan de feria, secciones 3.1,
            7.3 y Etapa 5)
   Depende de: 12_Ruteo.sql (RestriccionesTramo) y 13_cuentas.sql (Cuentas,
               NotificacionesEnviadas).
   Idempotente: cada objeto se crea solo si no existe.

   - TiposIncidente: el catálogo de la sección 3.1 (15 tipos, D23, D29, D39).
     Se siembra solo lo que falta (por IdTipo), así una nueva ejecución nunca
     pisa lo que ajustó una persona administradora. Vigencias en horas: las
     propuestas configurables de la sección 3.1 (D31, D41). "Hasta resolver o
     24 h": VigenciaHastaResolver = 1 y 24 horas por defecto.
     FactorPenalizacion (milésimas, >= 1000) y RadioPenalizacionM solo valen
     para Penalizacion y quedan NULL: el plan no fija cifras ("radio y factor
     configurables") y no se inventan; los configura una persona
     administradora (PUT /api/admin/tipos-incidente/{id}).
   - EntidadesResponsables: vacía. Ninguna entidad, enlace ni teléfono se
     inventa (P12); Verificado = 0 hasta confirmar con una fuente oficial.
   - Incidentes: sin datos de demostración ("todo es real"). Geom es geometry
     POINT en SRID 4326 (X = longitud, Y = latitud). IdCuentaReportante se
     conserva mientras la cuenta exista; al eliminarla queda NULL con
     CuentaDesvinculadaEn (D19, sección 14.2). FotoClave es el nombre del
     archivo en el almacenamiento privado.
   - AnegamientosHistoricos: vacía; la llenan fuentes verificadas (E9.3).
   - Agrega FK_RestriccionesTramo_Incidente (pendiente desde 12_Ruteo.sql) y
     FK_NotificacionesEnviadas_Incidente (pendiente desde 13_cuentas.sql).
   ========================================================================= */

-- 1. Entidades responsables (D27, D28, P12)
IF OBJECT_ID(N'dbo.EntidadesResponsables', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.EntidadesResponsables (
        IdEntidad INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_EntidadesResponsables PRIMARY KEY,
        Nombre NVARCHAR(150) NOT NULL,
        CanalOficialUrl NVARCHAR(500) NULL,
        CanalOficialTexto NVARCHAR(300) NULL,
        Verificado BIT NOT NULL CONSTRAINT DF_EntidadesResponsables_Verificado DEFAULT (0),
        FuenteVerificacion NVARCHAR(500) NULL,
        Activa BIT NOT NULL CONSTRAINT DF_EntidadesResponsables_Activa DEFAULT (1),
        FechaRegistro DATETIME2 NOT NULL CONSTRAINT DF_EntidadesResponsables_FechaRegistro DEFAULT (SYSUTCDATETIME()),
        FechaActualizacion DATETIME2 NULL,
        CONSTRAINT CK_EntidadesResponsables_Verificado CHECK (Verificado = 0 OR FuenteVerificacion IS NOT NULL)
    );
END;
GO

-- 2. Tipos de incidente (sección 3.1)
IF OBJECT_ID(N'dbo.TiposIncidente', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.TiposIncidente (
        IdTipo INT NOT NULL CONSTRAINT PK_TiposIncidente PRIMARY KEY,
        Codigo VARCHAR(40) NOT NULL,
        Categoria VARCHAR(20) NOT NULL,
        Nombre NVARCHAR(100) NOT NULL,
        RestriccionRuteo VARCHAR(12) NOT NULL,
        FactorPenalizacion INT NULL,
        RadioPenalizacionM INT NULL,
        VigenciaPorDefectoHoras INT NOT NULL,
        VigenciaHastaResolver BIT NOT NULL CONSTRAINT DF_TiposIncidente_VigenciaHastaResolver DEFAULT (0),
        IdEntidadSugerida INT NULL,
        MuestraAvisoSeguridad BIT NOT NULL CONSTRAINT DF_TiposIncidente_MuestraAvisoSeguridad DEFAULT (0),
        FechaActualizacion DATETIME2 NULL,
        CONSTRAINT UQ_TiposIncidente_Codigo UNIQUE (Codigo),
        CONSTRAINT FK_TiposIncidente_Entidad FOREIGN KEY (IdEntidadSugerida) REFERENCES dbo.EntidadesResponsables(IdEntidad),
        CONSTRAINT CK_TiposIncidente_Categoria CHECK (Categoria IN ('AguaDrenaje', 'TransitoVias', 'ServiciosLimpieza', 'Riesgo')),
        CONSTRAINT CK_TiposIncidente_RestriccionRuteo CHECK (RestriccionRuteo IN ('Ninguna', 'Bloqueo', 'Penalizacion')),
        CONSTRAINT CK_TiposIncidente_Penalizacion CHECK (
            (RestriccionRuteo = 'Penalizacion' AND (FactorPenalizacion IS NULL OR FactorPenalizacion >= 1000) AND (RadioPenalizacionM IS NULL OR RadioPenalizacionM > 0))
            OR (RestriccionRuteo <> 'Penalizacion' AND FactorPenalizacion IS NULL AND RadioPenalizacionM IS NULL)),
        CONSTRAINT CK_TiposIncidente_Vigencia CHECK (VigenciaPorDefectoHoras > 0)
    );
END;
GO

-- Catálogo de la sección 3.1: solo los tipos que faltan.
INSERT dbo.TiposIncidente (IdTipo, Codigo, Categoria, Nombre, RestriccionRuteo, VigenciaPorDefectoHoras, VigenciaHastaResolver, MuestraAvisoSeguridad)
SELECT v.IdTipo, v.Codigo, v.Categoria, v.Nombre, v.RestriccionRuteo, v.VigenciaPorDefectoHoras, v.VigenciaHastaResolver, v.MuestraAvisoSeguridad
FROM (VALUES
    (1, 'CalleAnegada', 'AguaDrenaje', N'Calle anegada', 'Bloqueo', 6, 0, 0),
    (2, 'SumideroTapado', 'AguaDrenaje', N'Sumidero tapado', 'Penalizacion', 168, 0, 0),
    (3, 'CanalDesbordado', 'AguaDrenaje', N'Canal desbordado', 'Penalizacion', 12, 0, 0),
    (4, 'FugaAgua', 'AguaDrenaje', N'Fuga de agua', 'Ninguna', 72, 0, 0),
    (5, 'CalleBloqueada', 'TransitoVias', N'Calle bloqueada', 'Bloqueo', 24, 1, 0),
    (6, 'Bache', 'TransitoVias', N'Bache', 'Ninguna', 720, 0, 0),
    (7, 'SemaforoApagado', 'TransitoVias', N'Semáforo apagado', 'Ninguna', 24, 0, 0),
    (8, 'ObraSinSenalizar', 'TransitoVias', N'Obra sin señalizar', 'Ninguna', 168, 0, 0),
    (9, 'BasuraAcumulada', 'ServiciosLimpieza', N'Basura acumulada', 'Ninguna', 168, 0, 0),
    (10, 'Microbasural', 'ServiciosLimpieza', N'Microbasural', 'Ninguna', 720, 0, 0),
    (11, 'AlumbradoApagado', 'ServiciosLimpieza', N'Alumbrado apagado', 'Ninguna', 336, 0, 0),
    (12, 'ArbolCaido', 'ServiciosLimpieza', N'Árbol caído', 'Bloqueo', 24, 1, 0),
    (13, 'CableCaido', 'Riesgo', N'Cable caído', 'Bloqueo', 24, 1, 1),
    (14, 'IncendioPastizalBasura', 'Riesgo', N'Incendio de pastizal o basura', 'Ninguna', 6, 0, 1),
    (15, 'PosteEnRiesgo', 'Riesgo', N'Poste en riesgo', 'Ninguna', 168, 0, 1)
) AS v (IdTipo, Codigo, Categoria, Nombre, RestriccionRuteo, VigenciaPorDefectoHoras, VigenciaHastaResolver, MuestraAvisoSeguridad)
WHERE NOT EXISTS (SELECT 1 FROM dbo.TiposIncidente t WHERE t.IdTipo = v.IdTipo);
GO

-- 3. Incidentes (sección 7.3)
IF OBJECT_ID(N'dbo.Incidentes', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Incidentes (
        IdIncidente UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_Incidentes PRIMARY KEY CLUSTERED,
        CodigoSeguimiento VARCHAR(20) NOT NULL,
        IdTipo INT NOT NULL,
        Estado VARCHAR(10) NOT NULL,
        Geom geometry NOT NULL,
        CeldaH3 BIGINT NULL,
        Descripcion NVARCHAR(500) NULL,
        FotoClave VARCHAR(100) NULL,
        FotoEliminadaEn DATETIME2 NULL,
        Origen VARCHAR(10) NOT NULL,
        IdCuentaReportante UNIQUEIDENTIFIER NULL,
        CuentaDesvinculadaEn DATETIME2 NULL,
        FechaReporte DATETIME2 NOT NULL,
        IdValidador UNIQUEIDENTIFIER NULL,
        FechaValidacion DATETIME2 NULL,
        VigenteHasta DATETIME2 NULL,
        IdEntidadDerivada INT NULL,
        FechaDerivacion DATETIME2 NULL,
        UltimaEvidenciaEn DATETIME2 NULL,
        IdIncidenteFusion UNIQUEIDENTIFIER NULL,
        FechaCierre DATETIME2 NULL,
        CONSTRAINT UQ_Incidentes_CodigoSeguimiento UNIQUE (CodigoSeguimiento),
        CONSTRAINT FK_Incidentes_Tipo FOREIGN KEY (IdTipo) REFERENCES dbo.TiposIncidente(IdTipo),
        CONSTRAINT FK_Incidentes_CuentaReportante FOREIGN KEY (IdCuentaReportante) REFERENCES dbo.Cuentas(IdCuenta),
        CONSTRAINT FK_Incidentes_Validador FOREIGN KEY (IdValidador) REFERENCES dbo.Cuentas(IdCuenta),
        CONSTRAINT FK_Incidentes_Entidad FOREIGN KEY (IdEntidadDerivada) REFERENCES dbo.EntidadesResponsables(IdEntidad),
        CONSTRAINT FK_Incidentes_Fusion FOREIGN KEY (IdIncidenteFusion) REFERENCES dbo.Incidentes(IdIncidente),
        CONSTRAINT CK_Incidentes_Estado CHECK (Estado IN ('Pendiente', 'Validado', 'Derivado', 'Resuelto', 'Expirado', 'Rechazado', 'Fusionado')),
        CONSTRAINT CK_Incidentes_Origen CHECK (Origen IN ('Ciudadano', 'Cuadrilla', 'Validador')),
        CONSTRAINT CK_Incidentes_Srid CHECK (Geom.STSrid = 4326),
        CONSTRAINT CK_Incidentes_Fusion CHECK ((Estado = 'Fusionado' AND IdIncidenteFusion IS NOT NULL) OR (Estado <> 'Fusionado' AND IdIncidenteFusion IS NULL)),
        CONSTRAINT CK_Incidentes_Derivado CHECK (Estado <> 'Derivado' OR IdEntidadDerivada IS NOT NULL)
    );
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Incidentes_Estado' AND object_id = OBJECT_ID(N'dbo.Incidentes'))
BEGIN
    CREATE INDEX IX_Incidentes_Estado ON dbo.Incidentes(Estado, VigenteHasta) INCLUDE (IdTipo, FechaReporte);
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Incidentes_FechaReporte' AND object_id = OBJECT_ID(N'dbo.Incidentes'))
BEGIN
    CREATE INDEX IX_Incidentes_FechaReporte ON dbo.Incidentes(FechaReporte DESC) INCLUDE (Estado, IdTipo);
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Incidentes_CuentaReportante' AND object_id = OBJECT_ID(N'dbo.Incidentes'))
BEGIN
    CREATE INDEX IX_Incidentes_CuentaReportante ON dbo.Incidentes(IdCuentaReportante, FechaReporte DESC) WHERE IdCuentaReportante IS NOT NULL;
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'SIX_Incidentes_Geom' AND object_id = OBJECT_ID(N'dbo.Incidentes'))
BEGIN
    CREATE SPATIAL INDEX SIX_Incidentes_Geom ON dbo.Incidentes(Geom) USING GEOMETRY_AUTO_GRID WITH (BOUNDING_BOX = (-70, -23, -57, -9));
END;
GO

-- 4. Anegamientos históricos (sección 7.3; fuentes verificadas, E9.3)
IF OBJECT_ID(N'dbo.AnegamientosHistoricos', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.AnegamientosHistoricos (
        IdRegistro BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT PK_AnegamientosHistoricos PRIMARY KEY,
        Geom geometry NOT NULL,
        Fecha DATETIME2(0) NOT NULL,
        Fuente NVARCHAR(300) NOT NULL,
        Url NVARCHAR(500) NULL,
        Confiabilidad NVARCHAR(20) NULL,
        FechaRegistro DATETIME2 NOT NULL CONSTRAINT DF_AnegamientosHistoricos_FechaRegistro DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT CK_AnegamientosHistoricos_Srid CHECK (Geom.STSrid = 4326)
    );
END;
GO

-- 5. Claves foráneas que esperaban a dbo.Incidentes
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_RestriccionesTramo_Incidente' AND parent_object_id = OBJECT_ID(N'dbo.RestriccionesTramo'))
BEGIN
    ALTER TABLE dbo.RestriccionesTramo WITH CHECK ADD CONSTRAINT FK_RestriccionesTramo_Incidente FOREIGN KEY (IdIncidente) REFERENCES dbo.Incidentes(IdIncidente);
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_NotificacionesEnviadas_Incidente' AND parent_object_id = OBJECT_ID(N'dbo.NotificacionesEnviadas'))
BEGIN
    ALTER TABLE dbo.NotificacionesEnviadas WITH CHECK ADD CONSTRAINT FK_NotificacionesEnviadas_Incidente FOREIGN KEY (IdIncidente) REFERENCES dbo.Incidentes(IdIncidente);
END;
GO
