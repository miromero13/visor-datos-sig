USE VisorDatosSIG;
GO

/* =========================================================================
   Script 12: Restricciones de ruteo por tramo y rutas solicitadas
   Sistema: VisorDatosSIG / Alerta Cruceña (plan de feria, secciones 7.3 y 7.5)
   Depende de: 11_Red_Vial.sql (RedVialTramos versionado por instantánea).
   Idempotente: cada objeto se crea solo si no existe.

   - RestriccionesTramo: Bloqueo o Penalizacion de un tramo con vigencia
     Desde <= t < Hasta (UTC; Hasta NULL = hasta que se dé de baja). Cada
     restricción apunta al tramo de una instantánea concreta
     (IdInstantanea, IdTramo), porque IdTramo = OsmWayId * 10000 + parte solo
     es estable dentro de un mismo extracto. Al cargar una instantánea nueva,
     alerta-build re-mapea las restricciones activas cuyo tramo sigue igual
     (mismo IdTramo, mismos nodos de origen y destino); las demás quedan en la
     instantánea vieja y la API no las aplica (hay que volver a validarlas).
     Factor: milésimas (1000 = sin cambio, >= 1000), solo para Penalizacion,
     igual que el contrato de la red vial (sección 4).
   - IdIncidente: el incidente que creó la restricción (Etapa 5). La FK
     FK_RestriccionesTramo_Incidente la agrega 14_Incidentes.sql, que crea
     dbo.Incidentes (IdIncidente UNIQUEIDENTIFIER).
   - RutasSolicitadas: una fila por cada POST /api/rutas, solo para métricas
     operativas (D37): sin IdCuenta ni coordenadas exactas; el origen se
     guarda solo como celda H3 de resolución 7 (BIGINT, contrato sección 7).
   ========================================================================= */

-- 1. Restricciones de ruteo por tramo (sección 7.3)
IF OBJECT_ID(N'dbo.RestriccionesTramo', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.RestriccionesTramo (
        IdRestriccion BIGINT IDENTITY(1,1) CONSTRAINT PK_RestriccionesTramo PRIMARY KEY,
        IdInstantanea INT NOT NULL,
        IdTramo BIGINT NOT NULL,
        IdIncidente UNIQUEIDENTIFIER NULL,
        Tipo VARCHAR(12) NOT NULL,
        Factor INT NULL,
        Desde DATETIME2(0) NOT NULL,
        Hasta DATETIME2(0) NULL,
        Activa BIT NOT NULL CONSTRAINT DF_RestriccionesTramo_Activa DEFAULT (1),
        FechaRegistro DATETIME2 NOT NULL CONSTRAINT DF_RestriccionesTramo_FechaRegistro DEFAULT (SYSUTCDATETIME()),
        FechaBaja DATETIME2 NULL,
        CONSTRAINT FK_RestriccionesTramo_Tramo FOREIGN KEY (IdInstantanea, IdTramo) REFERENCES dbo.RedVialTramos(IdInstantanea, IdTramo),
        CONSTRAINT CK_RestriccionesTramo_Tipo CHECK (Tipo IN ('Bloqueo', 'Penalizacion')),
        CONSTRAINT CK_RestriccionesTramo_Factor CHECK ((Tipo = 'Bloqueo' AND Factor IS NULL) OR (Tipo = 'Penalizacion' AND Factor >= 1000)),
        CONSTRAINT CK_RestriccionesTramo_Vigencia CHECK (Hasta IS NULL OR Hasta > Desde)
    );
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_RestriccionesTramo_Activas' AND object_id = OBJECT_ID(N'dbo.RestriccionesTramo'))
BEGIN
    CREATE INDEX IX_RestriccionesTramo_Activas ON dbo.RestriccionesTramo(IdInstantanea, Activa, Hasta)
        INCLUDE (IdTramo, Tipo, Factor, Desde, IdIncidente);
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_RestriccionesTramo_IdIncidente' AND object_id = OBJECT_ID(N'dbo.RestriccionesTramo'))
BEGIN
    CREATE INDEX IX_RestriccionesTramo_IdIncidente ON dbo.RestriccionesTramo(IdIncidente) WHERE IdIncidente IS NOT NULL;
END;
GO

-- 2. Rutas solicitadas (sección 7.5, D37): sin cuenta ni coordenadas exactas
IF OBJECT_ID(N'dbo.RutasSolicitadas', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.RutasSolicitadas (
        IdRuta BIGINT IDENTITY(1,1) CONSTRAINT PK_RutasSolicitadas PRIMARY KEY,
        Fecha DATETIME2(0) NOT NULL CONSTRAINT DF_RutasSolicitadas_Fecha DEFAULT (SYSUTCDATETIME()),
        Canal VARCHAR(3) NOT NULL,
        Motor VARCHAR(5) NOT NULL,
        Resultado VARCHAR(10) NOT NULL,
        CeldaH3Origen BIGINT NULL,
        CONSTRAINT CK_RutasSolicitadas_Canal CHECK (Canal IN ('App', 'Web')),
        CONSTRAINT CK_RutasSolicitadas_Motor CHECK (Motor IN ('osrm', 'grafo')),
        CONSTRAINT CK_RutasSolicitadas_Resultado CHECK (Resultado IN ('Ruta', 'SinRuta', 'FueraDeRed'))
    );
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_RutasSolicitadas_Fecha' AND object_id = OBJECT_ID(N'dbo.RutasSolicitadas'))
BEGIN
    CREATE INDEX IX_RutasSolicitadas_Fecha ON dbo.RutasSolicitadas(Fecha) INCLUDE (Canal, Motor, Resultado);
END;
GO
