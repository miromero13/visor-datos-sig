USE VisorDatosSIG;
GO

-- ============================================================================
-- 22_Catalogo_Servicios_Y_Hexagonos.sql
-- Catálogo extensible de servicios e infraestructura crítica de Santa Cruz de la
-- Sierra (2026–2027), dirección actualizada, protección de registros manuales y
-- expansión de hexágonos H3 desde el panel.
-- Idempotente: seguro de ejecutar en bases nuevas o ya pobladas.
-- ============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

-- 1. Catálogo administrable de tipos de servicio
IF OBJECT_ID(N'dbo.TiposServicio', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.TiposServicio (
        Codigo          VARCHAR(32)   NOT NULL CONSTRAINT PK_TiposServicio PRIMARY KEY,
        Nombre          NVARCHAR(80)  NOT NULL,
        Descripcion     NVARCHAR(250) NULL,
        Icono           VARCHAR(40)   NOT NULL CONSTRAINT DF_TiposServicio_Icono DEFAULT ('map-pin'),
        ColorHex        CHAR(7)       NOT NULL CONSTRAINT DF_TiposServicio_ColorHex DEFAULT ('#0ea5e9'),
        EnAccesibilidad BIT           NOT NULL CONSTRAINT DF_TiposServicio_EnAccesibilidad DEFAULT (0),
        TagOsmQuery     NVARCHAR(300) NULL,
        Orden           INT           NOT NULL CONSTRAINT DF_TiposServicio_Orden DEFAULT (100),
        Activo          BIT           NOT NULL CONSTRAINT DF_TiposServicio_Activo DEFAULT (1),
        EsSistema       BIT           NOT NULL CONSTRAINT DF_TiposServicio_EsSistema DEFAULT (0),
        ActualizadoEn   DATETIME2(0)  NOT NULL CONSTRAINT DF_TiposServicio_ActualizadoEn DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT CK_TiposServicio_ColorHex CHECK (ColorHex LIKE '#[0-9A-Fa-f][0-9A-Fa-f][0-9A-Fa-f][0-9A-Fa-f][0-9A-Fa-f][0-9A-Fa-f]')
    );
END;
GO

-- Seed idempotente de las 10 categorías base para Santa Cruz de la Sierra (2026–2027)
MERGE dbo.TiposServicio AS target
USING (VALUES
    ('Hospital',   N'Hospitales y centros de salud', N'Hospitales de 1.er, 2.do y 3.er nivel y centros de salud.',               'hospital',     '#e11d48', CAST(1 AS BIT), N'["amenity"="hospital"];["healthcare"="hospital"]',                                           10, CAST(1 AS BIT)),
    ('Clinica',    N'Clínicas',                      N'Clínicas privadas y centros médicos de atención continua.',                'stethoscope',  '#db2777', CAST(1 AS BIT), N'["amenity"="clinic"];["healthcare"="clinic"]',                                               20, CAST(1 AS BIT)),
    ('Bomberos',   N'Estaciones de bomberos',        N'Estaciones de bomberos policiales, voluntarios y UUBR.',                  'flame',        '#ea580c', CAST(1 AS BIT), N'["amenity"="fire_station"]',                                                                 30, CAST(1 AS BIT)),
    ('Policia',    N'Policía y EPIs',                N'Estaciones Policiales Integrales, módulos y comisarías.',                 'shield',       '#2563eb', CAST(1 AS BIT), N'["amenity"="police"]',                                                                       40, CAST(1 AS BIT)),
    ('Hidrante',   N'Hidrantes de agua',             N'Bocas de incendio e hidrantes para abastecimiento de bomberos.',          'droplet',      '#0284c7', CAST(0 AS BIT), N'["emergency"="fire_hydrant"]',                                                               50, CAST(1 AS BIT)),
    ('Colegio',    N'Colegios y unidades educativas',N'Unidades educativas, población vulnerable y posibles albergues.',         'school',       '#7c3aed', CAST(0 AS BIT), N'["amenity"="school"]',                                                                       60, CAST(1 AS BIT)),
    ('Albergue',   N'Defensa Civil y albergues',     N'Refugios temporales, COEM y centros de acopio ante emergencias.',         'home',         '#0d9488', CAST(0 AS BIT), N'["amenity"="shelter"];["social_facility"="shelter"]',                                        70, CAST(1 AS BIT)),
    ('PuntoAgua',  N'Puntos de agua y SAGUAPAC',     N'Plantas, cisternas, tanques elevados y recarga hídrica para bomberos.',   'waves',        '#0891b2', CAST(0 AS BIT), N'["amenity"="water_point"];["man_made"="water_works"];["man_made"="water_tower"]',            80, CAST(1 AS BIT)),
    ('Farmacia',   N'Farmacias',                     N'Farmacias de turno y soporte sanitario cercano.',                         'pill',         '#16a34a', CAST(0 AS BIT), N'["amenity"="pharmacy"]',                                                                     90, CAST(1 AS BIT)),
    ('Surtidor',   N'Surtidores y combustibles',     N'Estaciones de servicio: riesgo de incendio y abastecimiento operativo.',  'fuel',         '#d97706', CAST(0 AS BIT), N'["amenity"="fuel"]',                                                                        100, CAST(1 AS BIT))
) AS src (Codigo, Nombre, Descripcion, Icono, ColorHex, EnAccesibilidad, TagOsmQuery, Orden, EsSistema)
ON target.Codigo = src.Codigo
WHEN NOT MATCHED THEN
    INSERT (Codigo, Nombre, Descripcion, Icono, ColorHex, EnAccesibilidad, TagOsmQuery, Orden, Activo, EsSistema)
    VALUES (src.Codigo, src.Nombre, src.Descripcion, src.Icono, src.ColorHex, src.EnAccesibilidad, src.TagOsmQuery, src.Orden, 1, src.EsSistema);
GO

-- 2. Evolución no destructiva de dbo.Servicios
-- 2a. Permitir OsmId y OsmTipo nulos para puntos cargados manualmente
IF EXISTS (
    SELECT 1 FROM sys.key_constraints
    WHERE name = N'UQ_Servicios_Osm' AND parent_object_id = OBJECT_ID(N'dbo.Servicios')
)
    ALTER TABLE dbo.Servicios DROP CONSTRAINT UQ_Servicios_Osm;
GO

IF EXISTS (
    SELECT 1 FROM sys.check_constraints
    WHERE name = N'CK_Servicios_OsmTipo' AND parent_object_id = OBJECT_ID(N'dbo.Servicios')
)
    ALTER TABLE dbo.Servicios DROP CONSTRAINT CK_Servicios_OsmTipo;
GO

IF EXISTS (
    SELECT 1 FROM sys.columns
    WHERE object_id = OBJECT_ID(N'dbo.Servicios') AND name = N'OsmId' AND is_nullable = 0
)
    ALTER TABLE dbo.Servicios ALTER COLUMN OsmId BIGINT NULL;
GO

IF EXISTS (
    SELECT 1 FROM sys.columns
    WHERE object_id = OBJECT_ID(N'dbo.Servicios') AND name = N'OsmTipo' AND is_nullable = 0
)
    ALTER TABLE dbo.Servicios ALTER COLUMN OsmTipo CHAR(1) NULL;
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.check_constraints
    WHERE name = N'CK_Servicios_OsmTipo' AND parent_object_id = OBJECT_ID(N'dbo.Servicios')
)
    ALTER TABLE dbo.Servicios ADD CONSTRAINT CK_Servicios_OsmTipo
        CHECK (OsmTipo IS NULL OR OsmTipo IN ('N', 'W', 'R'));
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE name = N'UX_Servicios_Osm' AND object_id = OBJECT_ID(N'dbo.Servicios')
)
    CREATE UNIQUE INDEX UX_Servicios_Osm
        ON dbo.Servicios (OsmTipo, OsmId)
        WHERE OsmTipo IS NOT NULL AND OsmId IS NOT NULL;
GO

-- 2b. Ampliar Tipo a VARCHAR(32) y reemplazar CHECK cerrado por FK a dbo.TiposServicio
IF EXISTS (
    SELECT 1 FROM sys.check_constraints
    WHERE name = N'CK_Servicios_Tipo' AND parent_object_id = OBJECT_ID(N'dbo.Servicios')
)
    ALTER TABLE dbo.Servicios DROP CONSTRAINT CK_Servicios_Tipo;
GO

IF EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE name = N'IX_Servicios_Tipo' AND object_id = OBJECT_ID(N'dbo.Servicios')
) AND EXISTS (
    SELECT 1 FROM sys.columns
    WHERE object_id = OBJECT_ID(N'dbo.Servicios') AND name = N'Tipo' AND max_length < 32
)
    DROP INDEX IX_Servicios_Tipo ON dbo.Servicios;
GO

IF EXISTS (
    SELECT 1 FROM sys.columns
    WHERE object_id = OBJECT_ID(N'dbo.Servicios') AND name = N'Tipo' AND max_length < 32
)
    ALTER TABLE dbo.Servicios ALTER COLUMN Tipo VARCHAR(32) NOT NULL;
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE name = N'IX_Servicios_Tipo' AND object_id = OBJECT_ID(N'dbo.Servicios')
)
    CREATE INDEX IX_Servicios_Tipo ON dbo.Servicios (Tipo);
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.foreign_keys
    WHERE name = N'FK_Servicios_TiposServicio' AND parent_object_id = OBJECT_ID(N'dbo.Servicios')
)
    ALTER TABLE dbo.Servicios ADD CONSTRAINT FK_Servicios_TiposServicio
        FOREIGN KEY (Tipo) REFERENCES dbo.TiposServicio (Codigo);
GO

-- 2c. Columnas de ficha real, dirección actualizada, estado operativo y protección manual
IF COL_LENGTH(N'dbo.Servicios', N'Direccion') IS NULL
    ALTER TABLE dbo.Servicios ADD Direccion NVARCHAR(300) NULL;
IF COL_LENGTH(N'dbo.Servicios', N'ReferenciaZona') IS NULL
    ALTER TABLE dbo.Servicios ADD ReferenciaZona NVARCHAR(150) NULL;
IF COL_LENGTH(N'dbo.Servicios', N'Telefono') IS NULL
    ALTER TABLE dbo.Servicios ADD Telefono NVARCHAR(80) NULL;
IF COL_LENGTH(N'dbo.Servicios', N'Horario') IS NULL
    ALTER TABLE dbo.Servicios ADD Horario NVARCHAR(120) NULL;
IF COL_LENGTH(N'dbo.Servicios', N'EstadoOperativo') IS NULL
    ALTER TABLE dbo.Servicios ADD EstadoOperativo VARCHAR(24) NOT NULL
        CONSTRAINT DF_Servicios_EstadoOperativo DEFAULT ('PorVerificar');
IF COL_LENGTH(N'dbo.Servicios', N'Origen') IS NULL
    ALTER TABLE dbo.Servicios ADD Origen VARCHAR(20) NOT NULL
        CONSTRAINT DF_Servicios_Origen DEFAULT ('OsmPbf');
IF COL_LENGTH(N'dbo.Servicios', N'VerificadoManual') IS NULL
    ALTER TABLE dbo.Servicios ADD VerificadoManual BIT NOT NULL
        CONSTRAINT DF_Servicios_VerificadoManual DEFAULT (0);
IF COL_LENGTH(N'dbo.Servicios', N'Notas') IS NULL
    ALTER TABLE dbo.Servicios ADD Notas NVARCHAR(500) NULL;
IF COL_LENGTH(N'dbo.Servicios', N'MetadatosJson') IS NULL
    ALTER TABLE dbo.Servicios ADD MetadatosJson NVARCHAR(MAX) NULL;
IF COL_LENGTH(N'dbo.Servicios', N'Activo') IS NULL
    ALTER TABLE dbo.Servicios ADD Activo BIT NOT NULL
        CONSTRAINT DF_Servicios_Activo DEFAULT (1);
IF COL_LENGTH(N'dbo.Servicios', N'CreadoPor') IS NULL
    ALTER TABLE dbo.Servicios ADD CreadoPor NVARCHAR(120) NULL;
IF COL_LENGTH(N'dbo.Servicios', N'ActualizadoPor') IS NULL
    ALTER TABLE dbo.Servicios ADD ActualizadoPor NVARCHAR(120) NULL;
IF COL_LENGTH(N'dbo.Servicios', N'ActualizadoEn') IS NULL
    ALTER TABLE dbo.Servicios ADD ActualizadoEn DATETIME2(0) NULL;
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.check_constraints
    WHERE name = N'CK_Servicios_EstadoOperativo' AND parent_object_id = OBJECT_ID(N'dbo.Servicios')
)
    ALTER TABLE dbo.Servicios ADD CONSTRAINT CK_Servicios_EstadoOperativo
        CHECK (EstadoOperativo IN ('Operativo', 'Parcial', 'FueraDeServicio', 'PorVerificar'));
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.check_constraints
    WHERE name = N'CK_Servicios_Origen' AND parent_object_id = OBJECT_ID(N'dbo.Servicios')
)
    ALTER TABLE dbo.Servicios ADD CONSTRAINT CK_Servicios_Origen
        CHECK (Origen IN ('OsmPbf', 'Overpass', 'Manual'));
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE name = N'IX_Servicios_Tipo_Activo' AND object_id = OBJECT_ID(N'dbo.Servicios')
)
    CREATE INDEX IX_Servicios_Tipo_Activo ON dbo.Servicios (Tipo, Activo);
GO

-- 3. Evolución de dbo.ResultadosAccesibilidad para admitir todos los tipos con EnAccesibilidad = 1
IF OBJECT_ID(N'dbo.ResultadosAccesibilidad', N'U') IS NOT NULL
BEGIN
    IF EXISTS (
        SELECT 1 FROM sys.check_constraints
        WHERE name = N'CK_ResultadosAccesibilidad_TipoServicio'
          AND parent_object_id = OBJECT_ID(N'dbo.ResultadosAccesibilidad')
    )
        ALTER TABLE dbo.ResultadosAccesibilidad DROP CONSTRAINT CK_ResultadosAccesibilidad_TipoServicio;

    IF EXISTS (
        SELECT 1 FROM sys.columns
        WHERE object_id = OBJECT_ID(N'dbo.ResultadosAccesibilidad')
          AND name = N'TipoServicio'
          AND max_length < 32
    )
    BEGIN
        IF EXISTS (
            SELECT 1 FROM sys.key_constraints
            WHERE name = N'PK_ResultadosAccesibilidad'
              AND parent_object_id = OBJECT_ID(N'dbo.ResultadosAccesibilidad')
        )
            ALTER TABLE dbo.ResultadosAccesibilidad DROP CONSTRAINT PK_ResultadosAccesibilidad;

        ALTER TABLE dbo.ResultadosAccesibilidad ALTER COLUMN TipoServicio VARCHAR(32) NOT NULL;

        ALTER TABLE dbo.ResultadosAccesibilidad ADD CONSTRAINT PK_ResultadosAccesibilidad
            PRIMARY KEY (IdEscenario, TipoServicio, IdHex);
    END;

    IF NOT EXISTS (
        SELECT 1 FROM sys.foreign_keys
        WHERE name = N'FK_ResultadosAccesibilidad_TiposServicio'
          AND parent_object_id = OBJECT_ID(N'dbo.ResultadosAccesibilidad')
    )
        ALTER TABLE dbo.ResultadosAccesibilidad ADD CONSTRAINT FK_ResultadosAccesibilidad_TiposServicio
            FOREIGN KEY (TipoServicio) REFERENCES dbo.TiposServicio (Codigo);
END;
GO

-- 4. Evolución de dbo.Hexagonos y preset Gran Santa Cruz 2026–2027 en dbo.AreaCobertura
IF OBJECT_ID(N'dbo.Hexagonos', N'U') IS NOT NULL
BEGIN
    IF COL_LENGTH(N'dbo.Hexagonos', N'Origen') IS NULL
        ALTER TABLE dbo.Hexagonos ADD Origen VARCHAR(20) NOT NULL
            CONSTRAINT DF_Hexagonos_Origen DEFAULT ('WorldPop');
    IF COL_LENGTH(N'dbo.Hexagonos', N'Activo') IS NULL
        ALTER TABLE dbo.Hexagonos ADD Activo BIT NOT NULL
            CONSTRAINT DF_Hexagonos_Activo DEFAULT (1);
END;
GO

IF OBJECT_ID(N'dbo.Hexagonos', N'U') IS NOT NULL
   AND NOT EXISTS (
       SELECT 1 FROM sys.check_constraints
       WHERE name = N'CK_Hexagonos_Origen' AND parent_object_id = OBJECT_ID(N'dbo.Hexagonos')
   )
    ALTER TABLE dbo.Hexagonos ADD CONSTRAINT CK_Hexagonos_Origen
        CHECK (Origen IN ('WorldPop', 'ExpansionPanel'));
GO

IF OBJECT_ID(N'dbo.AreaCobertura', N'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM dbo.AreaCobertura WHERE Nombre = N'Gran Santa Cruz 2026-2027')
BEGIN
    INSERT INTO dbo.AreaCobertura (Nombre, Geom)
    VALUES (
        N'Gran Santa Cruz 2026-2027',
        geometry::STGeomFromText(
            N'POLYGON ((-63.36 -17.98, -63.00 -17.98, -63.00 -17.50, -63.36 -17.50, -63.36 -17.98))',
            4326
        )
    );
END;
GO
