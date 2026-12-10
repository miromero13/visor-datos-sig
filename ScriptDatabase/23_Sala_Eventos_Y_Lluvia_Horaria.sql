USE VisorDatosSIG;
GO

/* =========================================================================
   Script 23: Sala de situación: historial de eventos y lluvia por hora
              (Alerta Cruceña, T55; plan de la Sala, fases 2 y 3)
   Sistema: VisorDatosSIG / Alerta Cruceña (contratos C4, C5 y C6 de la Sala)
   Depende de: 14_Incidentes.sql y 19_Alerta_Lluvia.sql (mismo módulo).
   Idempotente: cada objeto se agrega solo si no existe. No siembra filas ni
   cambia datos existentes.

   - EventosOperacion: cada publicación del hub de operación (hubs/operacion),
     guardada en el mismo punto donde se publica. Tipo es el nombre del evento
     del hub, Datos el mismo JSON que recibió el hub, Roles la audiencia
     (",Validador,Administrador,") e IdCuenta la cuenta de un evento dirigido a
     una sola persona. La API la lee para llenar el feed «Eventos en vivo» (las
     últimas 6 h) y un trabajo programado borra lo que supera
     Sala__RetencionEventosHoras (48 h por defecto). Las posiciones GPS de las
     cuadrillas no se guardan acá.
   - LluviaHoraria: serie horaria de precipitación de Open-Meteo guardada en
     cada sondeo (una fila por hora; el último sondeo reemplaza el valor de esa
     hora). Observada = 1 para las horas ya pasadas al momento de la lectura.
     Solo valores que devolvió Open-Meteo: una hora sin dato no se guarda.
   ========================================================================= */

-- 1. Historial de eventos del hub de operación (contrato C5)
IF OBJECT_ID(N'dbo.EventosOperacion', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.EventosOperacion (
        IdEvento BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT PK_EventosOperacion PRIMARY KEY,
        OcurridoEn DATETIME2(3) NOT NULL,
        Tipo VARCHAR(60) NOT NULL,
        Datos NVARCHAR(MAX) NOT NULL,
        Roles VARCHAR(100) NOT NULL,
        IdCuenta UNIQUEIDENTIFIER NULL,
        CONSTRAINT CK_EventosOperacion_Datos CHECK (ISJSON(Datos) = 1),
        CONSTRAINT CK_EventosOperacion_Roles CHECK (Roles LIKE ',%,')
    );
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_EventosOperacion_OcurridoEn' AND object_id = OBJECT_ID(N'dbo.EventosOperacion'))
BEGIN
    CREATE INDEX IX_EventosOperacion_OcurridoEn ON dbo.EventosOperacion(OcurridoEn DESC, IdEvento DESC);
END;
GO

-- 2. Serie horaria de lluvia de Open-Meteo (contratos C4 y C6)
IF OBJECT_ID(N'dbo.LluviaHoraria', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.LluviaHoraria (
        Hora DATETIME2(0) NOT NULL CONSTRAINT PK_LluviaHoraria PRIMARY KEY,
        PrecipitacionMm DECIMAL(8, 2) NOT NULL,
        Observada BIT NOT NULL,
        LeidaEn DATETIME2(0) NOT NULL,
        CONSTRAINT CK_LluviaHoraria_Mm CHECK (PrecipitacionMm >= 0)
    );
END;
GO

-- Diagnóstico de verificación
SELECT N'EventosOperacion' AS Objeto,
       CASE WHEN OBJECT_ID(N'dbo.EventosOperacion', N'U') IS NULL THEN 0 ELSE 1 END AS Existe
UNION ALL
SELECT N'IX_EventosOperacion_OcurridoEn',
       CASE WHEN EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_EventosOperacion_OcurridoEn') THEN 1 ELSE 0 END
UNION ALL
SELECT N'LluviaHoraria',
       CASE WHEN OBJECT_ID(N'dbo.LluviaHoraria', N'U') IS NULL THEN 0 ELSE 1 END;
GO
