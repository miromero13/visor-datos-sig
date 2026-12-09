USE VisorDatosSIG;
GO

/* =========================================================================
   Script 11: Red vial de Santa Cruz, instantáneas OSM, archivos de grafo,
              servicios de emergencia, red de drenaje y cobertura
   Sistema: VisorDatosSIG / Alerta Cruceña (plan de feria, sección 7.1)
   Contrato: docs/fair/etapa-0/contrato-red-vial.md
   Carga: engine/alerta-build (--load-db). Idempotente: se puede ejecutar
          varias veces; solo crea lo que falta.
   Geometrías: tipo geometry con SRID 4326 (x = longitud, y = latitud).

   Carga versionada (T11): RedVialTramos guarda los tramos de cada
   instantánea OSM (PK IdInstantanea + IdTramo) y alerta-build ya no borra
   las instantáneas anteriores: así las restricciones (12_Ruteo.sql) siguen
   apuntando a un tramo que existe. La instantánea vigente es la del único
   ArchivosGrafo con Vigente = 1 (vista dbo.RedVialTramosVigentes).
   RedVialNodos acumula los nodos de todas las instantáneas (se actualiza la
   geometría de un nodo que vuelve a aparecer). Servicios y RedDrenaje
   siguen reemplazándose en cada carga (nada los referencia).
   ========================================================================= */

-- 1. Instantáneas OSM (grafo, OSRM y mapa base) — V19, V42
IF OBJECT_ID(N'dbo.InstantaneasOsm', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.InstantaneasOsm (
        IdInstantanea INT IDENTITY(1,1) CONSTRAINT PK_InstantaneasOsm PRIMARY KEY,
        Fuente NVARCHAR(300) NOT NULL,
        FechaExtracto DATETIME2(0) NOT NULL,          -- UTC, osmosis_replication_timestamp
        Suma VARCHAR(64) NULL,                        -- MD5 (32) o SHA-256 (64) en hexadecimal
        UsadoPor VARCHAR(10) NOT NULL,
        FechaRegistro DATETIME2 NOT NULL CONSTRAINT DF_InstantaneasOsm_FechaRegistro DEFAULT (SYSDATETIME()),
        CONSTRAINT CK_InstantaneasOsm_UsadoPor CHECK (UsadoPor IN ('Grafo', 'OSRM', 'MapaBase'))
    );
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_InstantaneasOsm_UsadoPor_Fecha' AND object_id = OBJECT_ID(N'dbo.InstantaneasOsm'))
BEGIN
    CREATE INDEX IX_InstantaneasOsm_UsadoPor_Fecha ON dbo.InstantaneasOsm(UsadoPor, FechaExtracto DESC);
END;
GO

-- 2. Nodos del grafo: extremos de vía y nodos compartidos (IdNodo = ID de nodo OSM)
IF OBJECT_ID(N'dbo.RedVialNodos', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.RedVialNodos (
        IdNodo BIGINT NOT NULL CONSTRAINT PK_RedVialNodos PRIMARY KEY,
        Geom GEOMETRY NOT NULL
    );
END;
GO

-- 3. Tramos: cada vía partida en sus nodos; IdTramo = OsmWayId * 10000 + parte.
--    Un tramo de sentido único va siempre de IdNodoOrigen a IdNodoDestino.
--    IdTramo solo es estable dentro de un extracto: la clave incluye la instantánea.
IF OBJECT_ID(N'dbo.RedVialTramos', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.RedVialTramos (
        IdTramo BIGINT NOT NULL,
        OsmWayId BIGINT NOT NULL,
        IdNodoOrigen BIGINT NOT NULL,
        IdNodoDestino BIGINT NOT NULL,
        Clase VARCHAR(20) NOT NULL,
        SentidoUnico BIT NOT NULL,
        Nombre NVARCHAR(255) NULL,
        LongitudM DECIMAL(12, 2) NOT NULL,
        VelocidadKmh SMALLINT NOT NULL,
        EsPuente BIT NOT NULL CONSTRAINT DF_RedVialTramos_EsPuente DEFAULT (0),
        EsTunel BIT NOT NULL CONSTRAINT DF_RedVialTramos_EsTunel DEFAULT (0),
        Capa SMALLINT NOT NULL CONSTRAINT DF_RedVialTramos_Capa DEFAULT (0),
        IdInstantanea INT NOT NULL,
        Geom GEOMETRY NOT NULL,
        CONSTRAINT PK_RedVialTramos PRIMARY KEY CLUSTERED (IdInstantanea, IdTramo),
        CONSTRAINT FK_RedVialTramos_NodoOrigen FOREIGN KEY (IdNodoOrigen) REFERENCES dbo.RedVialNodos(IdNodo),
        CONSTRAINT FK_RedVialTramos_NodoDestino FOREIGN KEY (IdNodoDestino) REFERENCES dbo.RedVialNodos(IdNodo),
        CONSTRAINT FK_RedVialTramos_Instantanea FOREIGN KEY (IdInstantanea) REFERENCES dbo.InstantaneasOsm(IdInstantanea),
        CONSTRAINT CK_RedVialTramos_LongitudM CHECK (LongitudM >= 0),
        CONSTRAINT CK_RedVialTramos_VelocidadKmh CHECK (VelocidadKmh > 0)
    );
END;
GO

-- 3b. Bases creadas con la primera versión del script (PK solo en IdTramo): la clave
--     pasa a (IdInstantanea, IdTramo). El índice espacial se vuelve a crear en el paso 8.
IF EXISTS (
    SELECT 1
    FROM sys.key_constraints kc
    WHERE kc.name = N'PK_RedVialTramos'
      AND kc.parent_object_id = OBJECT_ID(N'dbo.RedVialTramos')
      AND (SELECT COUNT(*) FROM sys.index_columns ic
           WHERE ic.object_id = kc.parent_object_id AND ic.index_id = kc.unique_index_id) = 1)
BEGIN
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;
    IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'SIX_RedVialTramos_Geom' AND object_id = OBJECT_ID(N'dbo.RedVialTramos'))
        DROP INDEX SIX_RedVialTramos_Geom ON dbo.RedVialTramos;
    ALTER TABLE dbo.RedVialTramos DROP CONSTRAINT PK_RedVialTramos;
    ALTER TABLE dbo.RedVialTramos ADD CONSTRAINT PK_RedVialTramos PRIMARY KEY CLUSTERED (IdInstantanea, IdTramo);
    COMMIT TRANSACTION;
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_RedVialTramos_IdTramo' AND object_id = OBJECT_ID(N'dbo.RedVialTramos'))
BEGIN
    CREATE INDEX IX_RedVialTramos_IdTramo ON dbo.RedVialTramos(IdTramo);
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_RedVialTramos_OsmWayId' AND object_id = OBJECT_ID(N'dbo.RedVialTramos'))
BEGIN
    CREATE INDEX IX_RedVialTramos_OsmWayId ON dbo.RedVialTramos(OsmWayId);
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_RedVialTramos_NodoOrigen' AND object_id = OBJECT_ID(N'dbo.RedVialTramos'))
BEGIN
    CREATE INDEX IX_RedVialTramos_NodoOrigen ON dbo.RedVialTramos(IdNodoOrigen);
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_RedVialTramos_NodoDestino' AND object_id = OBJECT_ID(N'dbo.RedVialTramos'))
BEGIN
    CREATE INDEX IX_RedVialTramos_NodoDestino ON dbo.RedVialTramos(IdNodoDestino);
END;
GO

-- 4. Archivos de grafo de alerta-core (formato engine/alerta-core/FORMAT.md)
IF OBJECT_ID(N'dbo.ArchivosGrafo', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.ArchivosGrafo (
        IdArchivoGrafo INT IDENTITY(1,1) CONSTRAINT PK_ArchivosGrafo PRIMARY KEY,
        IdInstantanea INT NOT NULL,
        VersionFormato INT NOT NULL,
        VersionMotor VARCHAR(32) NOT NULL,
        Ruta NVARCHAR(500) NOT NULL,
        TamanoBytes BIGINT NOT NULL,
        Suma CHAR(64) NOT NULL,                       -- SHA-256 en hexadecimal
        CantidadNodos BIGINT NOT NULL,
        CantidadAristas BIGINT NOT NULL,
        Vigente BIT NOT NULL CONSTRAINT DF_ArchivosGrafo_Vigente DEFAULT (0),
        FechaGeneracion DATETIME2 NOT NULL CONSTRAINT DF_ArchivosGrafo_FechaGeneracion DEFAULT (SYSDATETIME()),
        CONSTRAINT FK_ArchivosGrafo_Instantanea FOREIGN KEY (IdInstantanea) REFERENCES dbo.InstantaneasOsm(IdInstantanea),
        CONSTRAINT CK_ArchivosGrafo_TamanoBytes CHECK (TamanoBytes > 0)
    );
END;
GO

-- Un solo archivo vigente a la vez.
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_ArchivosGrafo_Vigente' AND object_id = OBJECT_ID(N'dbo.ArchivosGrafo'))
BEGIN
    CREATE UNIQUE INDEX UX_ArchivosGrafo_Vigente ON dbo.ArchivosGrafo(Vigente) WHERE Vigente = 1;
END;
GO

-- 5. Servicios de emergencia (amenity=hospital|clinic|fire_station|police; polígonos → centroide)
IF OBJECT_ID(N'dbo.Servicios', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Servicios (
        IdServicio INT IDENTITY(1,1) CONSTRAINT PK_Servicios PRIMARY KEY,
        OsmId BIGINT NOT NULL,
        OsmTipo CHAR(1) NOT NULL,                     -- N nodo, W vía, R relación
        Tipo VARCHAR(20) NOT NULL,
        Nombre NVARCHAR(255) NULL,
        Geom GEOMETRY NOT NULL,
        CONSTRAINT UQ_Servicios_Osm UNIQUE (OsmTipo, OsmId),
        CONSTRAINT CK_Servicios_OsmTipo CHECK (OsmTipo IN ('N', 'W', 'R')),
        CONSTRAINT CK_Servicios_Tipo CHECK (Tipo IN ('Hospital', 'Clinica', 'Bomberos', 'Policia'))
    );
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Servicios_Tipo' AND object_id = OBJECT_ID(N'dbo.Servicios'))
BEGIN
    CREATE INDEX IX_Servicios_Tipo ON dbo.Servicios(Tipo);
END;
GO

-- 6. Red de drenaje (waterway=canal|drain|ditch); IdDrenaje = OsmWayId * 10000 + parte
IF OBJECT_ID(N'dbo.RedDrenaje', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.RedDrenaje (
        IdDrenaje BIGINT NOT NULL CONSTRAINT PK_RedDrenaje PRIMARY KEY,
        OsmWayId BIGINT NOT NULL,
        Tipo VARCHAR(10) NOT NULL,
        Nombre NVARCHAR(255) NULL,
        Geom GEOMETRY NOT NULL,
        CONSTRAINT CK_RedDrenaje_Tipo CHECK (Tipo IN ('Canal', 'Drenaje', 'Zanja'))
    );
END;
GO

-- 7. Área de cobertura y zonas de validación en campo (contrato, sección 1)
IF OBJECT_ID(N'dbo.AreaCobertura', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.AreaCobertura (
        IdArea INT IDENTITY(1,1) CONSTRAINT PK_AreaCobertura PRIMARY KEY,
        Nombre NVARCHAR(120) NOT NULL CONSTRAINT UQ_AreaCobertura_Nombre UNIQUE,
        Geom GEOMETRY NOT NULL
    );
END;
GO

IF OBJECT_ID(N'dbo.ZonasValidacionCampo', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.ZonasValidacionCampo (
        IdZona INT IDENTITY(1,1) CONSTRAINT PK_ZonasValidacionCampo PRIMARY KEY,
        Nombre NVARCHAR(120) NOT NULL CONSTRAINT UQ_ZonasValidacionCampo_Nombre UNIQUE,
        Geom GEOMETRY NOT NULL
    );
END;
GO

IF NOT EXISTS (SELECT 1 FROM dbo.AreaCobertura WHERE Nombre = N'Santa Cruz metropolitana')
BEGIN
    INSERT INTO dbo.AreaCobertura (Nombre, Geom)
    VALUES (N'Santa Cruz metropolitana',
            geometry::STGeomFromText(N'POLYGON ((-63.24 -17.86, -63.1 -17.86, -63.1 -17.72, -63.24 -17.72, -63.24 -17.86))', 4326));
END;
GO

IF NOT EXISTS (SELECT 1 FROM dbo.ZonasValidacionCampo WHERE Nombre = N'Plan 3000')
BEGIN
    INSERT INTO dbo.ZonasValidacionCampo (Nombre, Geom)
    VALUES (N'Plan 3000',
            geometry::STGeomFromText(N'POLYGON ((-63.148 -17.852, -63.103 -17.852, -63.103 -17.812, -63.148 -17.812, -63.148 -17.852))', 4326));
END;
GO

-- 8. Índices espaciales (grilla automática sobre Bolivia: oeste -70, sur -23, este -57, norte -9)
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'SIX_RedVialTramos_Geom' AND object_id = OBJECT_ID(N'dbo.RedVialTramos'))
BEGIN
    CREATE SPATIAL INDEX SIX_RedVialTramos_Geom ON dbo.RedVialTramos(Geom)
    USING GEOMETRY_AUTO_GRID WITH (BOUNDING_BOX = (-70, -23, -57, -9));
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'SIX_RedVialNodos_Geom' AND object_id = OBJECT_ID(N'dbo.RedVialNodos'))
BEGIN
    CREATE SPATIAL INDEX SIX_RedVialNodos_Geom ON dbo.RedVialNodos(Geom)
    USING GEOMETRY_AUTO_GRID WITH (BOUNDING_BOX = (-70, -23, -57, -9));
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'SIX_Servicios_Geom' AND object_id = OBJECT_ID(N'dbo.Servicios'))
BEGIN
    CREATE SPATIAL INDEX SIX_Servicios_Geom ON dbo.Servicios(Geom)
    USING GEOMETRY_AUTO_GRID WITH (BOUNDING_BOX = (-70, -23, -57, -9));
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'SIX_RedDrenaje_Geom' AND object_id = OBJECT_ID(N'dbo.RedDrenaje'))
BEGIN
    CREATE SPATIAL INDEX SIX_RedDrenaje_Geom ON dbo.RedDrenaje(Geom)
    USING GEOMETRY_AUTO_GRID WITH (BOUNDING_BOX = (-70, -23, -57, -9));
END;
GO

-- 9. Tramos de la instantánea vigente (la del único ArchivosGrafo con Vigente = 1)
CREATE OR ALTER VIEW dbo.RedVialTramosVigentes
AS
SELECT t.IdTramo, t.OsmWayId, t.IdNodoOrigen, t.IdNodoDestino, t.Clase, t.SentidoUnico, t.Nombre,
       t.LongitudM, t.VelocidadKmh, t.EsPuente, t.EsTunel, t.Capa, t.IdInstantanea, t.Geom
FROM dbo.RedVialTramos t
INNER JOIN dbo.ArchivosGrafo a ON a.IdInstantanea = t.IdInstantanea AND a.Vigente = 1;
GO
