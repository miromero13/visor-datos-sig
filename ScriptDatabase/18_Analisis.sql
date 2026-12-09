USE VisorDatosSIG;
GO

/* =========================================================================
   Script 18: Análisis espacial (Alerta Cruceña, Etapa 9, T25)
   Sistema: VisorDatosSIG / Alerta Cruceña (plan de feria, secciones 7.5 y 8;
            E9.1 accesibilidad, E9.3 susceptibilidad)
   Depende de: 11_Red_Vial.sql (Servicios, RedVialTramos, ArchivosGrafo).
   Idempotente: cada objeto se agrega solo si no existe. No toca filas.
   El número 17 es de cuadrillas y el 19 queda para AlertasLluvia (T26).

   - Servicios (la crea 11_Red_Vial.sql): se agregan Fuente y FechaFuente
     (D8: todo dato público lleva fuente y fecha). Las llena alerta-build
     (importación del grafo y subcomando `servicios`) con el extracto OSM y
     la fecha de su instantánea (osmosis_replication_timestamp). La
     accesibilidad usa solo Tipo = Hospital y Bomberos.
   - Hexagonos: población por celda H3 de resolución 9 (IdHex = índice H3
     de 64 bits como BIGINT, el mismo de h3o en el motor y en la API), con
     fuente y fecha (WorldPop R2025A, D26/P3). La carga
     analysis/sql/hexagonos.sql la llena desde el CSV de analysis/.
   - SusceptibilidadTramo: índice AHP por tramo de una instantánea (IdTramo
     solo es estable dentro de un extracto), con la versión del modelo, la
     fuente, la fecha del modelo y el valor de cada variable. Es un índice
     relativo de susceptibilidad, nunca una predicción (E9.3).
   - EscenariosAccesibilidad: escenarios guardados de la Mesa (Simulado; los
     tipos Base y Actual quedan admitidos para guardar una foto). Grafo y
     conjunto de servicios con que se calculó (SHA-256), instante evaluado,
     tramos involucrados como JSON ([{idTramo, tipo, factor, desde, hasta}])
     y un resumen JSON por tipo de servicio. Sin cuenta: quién lo guardó va
     solo a la auditoría.
   - ResultadosAccesibilidad: costo en ms y minutos (redondeados hacia
     arriba) al servicio más cercano por escenario, tipo de servicio y
     celda; NULL = sin ruta. Se borran con su escenario.
   ========================================================================= */

-- 1. Servicios: fuente y fecha (D8)
IF OBJECT_ID(N'dbo.Servicios', N'U') IS NULL
    THROW 50180, N'18_Analisis.sql necesita dbo.Servicios: ejecutar antes 11_Red_Vial.sql.', 1;
GO

IF COL_LENGTH(N'dbo.Servicios', N'Fuente') IS NULL
BEGIN
    ALTER TABLE dbo.Servicios ADD Fuente NVARCHAR(300) NULL;
END;
GO

IF COL_LENGTH(N'dbo.Servicios', N'FechaFuente') IS NULL
BEGIN
    ALTER TABLE dbo.Servicios ADD FechaFuente DATETIME2(0) NULL;
END;
GO

-- 2. Población por hexágono H3 de resolución 9 (sección 7.5, E9.1)
IF OBJECT_ID(N'dbo.Hexagonos', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Hexagonos (
        IdHex BIGINT NOT NULL CONSTRAINT PK_Hexagonos PRIMARY KEY,
        Resolucion TINYINT NOT NULL,
        Poblacion DECIMAL(12, 2) NOT NULL,
        FuentePoblacion NVARCHAR(300) NOT NULL,
        FechaFuente DATE NOT NULL,
        Geom GEOMETRY NOT NULL,
        FechaCarga DATETIME2(0) NOT NULL CONSTRAINT DF_Hexagonos_FechaCarga DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT CK_Hexagonos_Resolucion CHECK (Resolucion BETWEEN 0 AND 15),
        CONSTRAINT CK_Hexagonos_Poblacion CHECK (Poblacion >= 0),
        CONSTRAINT CK_Hexagonos_Srid CHECK (Geom.STSrid = 4326)
    );
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'SIX_Hexagonos_Geom' AND object_id = OBJECT_ID(N'dbo.Hexagonos'))
BEGIN
    CREATE SPATIAL INDEX SIX_Hexagonos_Geom ON dbo.Hexagonos(Geom)
    USING GEOMETRY_AUTO_GRID WITH (BOUNDING_BOX = (-70, -23, -57, -9));
END;
GO

-- 3. Susceptibilidad a anegamiento por tramo (sección 7.5, E9.3)
IF OBJECT_ID(N'dbo.SusceptibilidadTramo', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.SusceptibilidadTramo (
        IdInstantanea INT NOT NULL,
        IdTramo BIGINT NOT NULL,
        VersionModelo VARCHAR(20) NOT NULL,
        Indice DECIMAL(6, 4) NOT NULL,
        Clase NVARCHAR(10) NOT NULL,
        FraccionImpermeable DECIMAL(6, 4) NULL,
        DistanciaDrenajeM DECIMAL(9, 1) NULL,
        TpiM DECIMAL(7, 2) NULL,
        CotaDsmM DECIMAL(7, 1) NULL,
        PuntajeImpermeabilidad DECIMAL(6, 4) NULL,
        PuntajeDrenaje DECIMAL(6, 4) NULL,
        PuntajeTopografia DECIMAL(6, 4) NULL,
        CriteriosFaltantes TINYINT NOT NULL,
        LongitudM DECIMAL(12, 2) NOT NULL,
        Fuente NVARCHAR(400) NOT NULL,
        FechaModelo DATE NOT NULL,
        FechaCarga DATETIME2(0) NOT NULL CONSTRAINT DF_SusceptibilidadTramo_FechaCarga DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT PK_SusceptibilidadTramo PRIMARY KEY (IdInstantanea, IdTramo, VersionModelo),
        CONSTRAINT FK_SusceptibilidadTramo_Tramo FOREIGN KEY (IdInstantanea, IdTramo)
            REFERENCES dbo.RedVialTramos(IdInstantanea, IdTramo),
        CONSTRAINT CK_SusceptibilidadTramo_Indice CHECK (Indice BETWEEN 0 AND 1),
        CONSTRAINT CK_SusceptibilidadTramo_Clase CHECK (Clase IN (N'Muy baja', N'Baja', N'Media', N'Alta', N'Muy alta'))
    );
END;
GO

-- 4. Escenarios de accesibilidad guardados (sección 7.5, Mesa de escenarios)
IF OBJECT_ID(N'dbo.EscenariosAccesibilidad', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.EscenariosAccesibilidad (
        IdEscenario INT IDENTITY(1,1) CONSTRAINT PK_EscenariosAccesibilidad PRIMARY KEY,
        Tipo VARCHAR(10) NOT NULL,
        Nombre NVARCHAR(120) NULL,
        Fecha DATETIME2(0) NOT NULL,
        Instante DATETIME2(0) NOT NULL,
        IdArchivoGrafo INT NOT NULL,
        IdInstantanea INT NOT NULL,
        SumaGrafo CHAR(64) NOT NULL,
        SumaServicios CHAR(64) NOT NULL,
        MaxAjusteM DECIMAL(9, 2) NOT NULL,
        Tramos NVARCHAR(MAX) NOT NULL,
        Resumen NVARCHAR(MAX) NOT NULL,
        DuracionCalculoMs INT NOT NULL,
        CONSTRAINT FK_EscenariosAccesibilidad_ArchivoGrafo FOREIGN KEY (IdArchivoGrafo) REFERENCES dbo.ArchivosGrafo(IdArchivoGrafo),
        CONSTRAINT CK_EscenariosAccesibilidad_Tipo CHECK (Tipo IN ('Base', 'Actual', 'Simulado')),
        CONSTRAINT CK_EscenariosAccesibilidad_Tramos CHECK (ISJSON(Tramos) = 1),
        CONSTRAINT CK_EscenariosAccesibilidad_Resumen CHECK (ISJSON(Resumen) = 1),
        CONSTRAINT CK_EscenariosAccesibilidad_Duracion CHECK (DuracionCalculoMs >= 0)
    );
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_EscenariosAccesibilidad_Fecha' AND object_id = OBJECT_ID(N'dbo.EscenariosAccesibilidad'))
BEGIN
    CREATE INDEX IX_EscenariosAccesibilidad_Fecha ON dbo.EscenariosAccesibilidad(Fecha DESC);
END;
GO

-- 5. Resultados por escenario, tipo de servicio y celda H3 (sección 7.5)
IF OBJECT_ID(N'dbo.ResultadosAccesibilidad', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.ResultadosAccesibilidad (
        IdEscenario INT NOT NULL,
        TipoServicio VARCHAR(20) NOT NULL,
        IdHex BIGINT NOT NULL,
        CostoMs BIGINT NULL,
        Minutos INT NULL,
        CONSTRAINT PK_ResultadosAccesibilidad PRIMARY KEY (IdEscenario, TipoServicio, IdHex),
        CONSTRAINT FK_ResultadosAccesibilidad_Escenario FOREIGN KEY (IdEscenario)
            REFERENCES dbo.EscenariosAccesibilidad(IdEscenario) ON DELETE CASCADE,
        CONSTRAINT CK_ResultadosAccesibilidad_TipoServicio CHECK (TipoServicio IN ('Hospital', 'Bomberos')),
        CONSTRAINT CK_ResultadosAccesibilidad_Costo CHECK ((CostoMs IS NULL AND Minutos IS NULL) OR (CostoMs >= 0 AND Minutos >= 0))
    );
END;
GO
