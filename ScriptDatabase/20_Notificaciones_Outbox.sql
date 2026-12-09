USE VisorDatosSIG;
GO

/* =========================================================================
   Script 20: Bandeja durable de notificaciones (Alerta Cruceña, Etapa 11, T30)
   Sistema: VisorDatosSIG / Alerta Cruceña (plan de feria, Etapa 8 y 11;
            sección 14)
   Depende de: 15_Notificaciones.sql (NotificacionesEnviadas, la
               deduplicación por tipo, cuenta e incidente) y
               19_Alerta_Lluvia.sql (avisos de lluvia).
   Idempotente: crea la tabla y el índice solo si no existen. No inserta,
   cambia ni borra filas.

   - NotificacionesPendientes: cada aviso (reporte pendiente, aviso por
     zona, cambio de estado del reporte, orden de cuadrilla, alerta de
     lluvia) se guarda aquí antes de enviarse, así sobrevive a un reinicio
     de la API. Un despachador en segundo plano lo toma con un bloqueo de
     10 minutos (ProximoIntento), lo envía y lo marca Completado; si falla,
     lo reprograma con espera exponencial hasta el máximo de intentos y
     después lo marca Fallido. Sin FCM configurado queda NoConfigurado y no
     se reintenta.
   - Datos guarda solo referencias en JSON (id del incidente y estado, id
     de la orden, nivel, milímetros y celdas H3 de la alerta). Nunca una
     cuenta, un token, una descripción ni coordenadas (sección 14.1).
   - Las filas terminadas se borran a los
     Notificaciones__Outbox__DiasConservacion días (7).
   ========================================================================= */

-- 1. Bandeja de avisos por enviar
IF OBJECT_ID(N'dbo.NotificacionesPendientes', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.NotificacionesPendientes (
        IdTrabajo BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT PK_NotificacionesPendientes PRIMARY KEY,
        Tipo VARCHAR(30) NOT NULL,
        Datos NVARCHAR(MAX) NOT NULL CONSTRAINT CK_NotificacionesPendientes_Datos CHECK (ISJSON(Datos) = 1),
        Estado VARCHAR(20) NOT NULL CONSTRAINT DF_NotificacionesPendientes_Estado DEFAULT ('Pendiente')
            CONSTRAINT CK_NotificacionesPendientes_Estado CHECK (Estado IN ('Pendiente', 'Completado', 'Fallido', 'NoConfigurado', 'Descartado')),
        Intentos INT NOT NULL CONSTRAINT DF_NotificacionesPendientes_Intentos DEFAULT (0)
            CONSTRAINT CK_NotificacionesPendientes_Intentos CHECK (Intentos >= 0),
        ProximoIntento DATETIME2(3) NOT NULL,
        FechaCreacion DATETIME2(3) NOT NULL,
        FechaFin DATETIME2(3) NULL,
        UltimoError VARCHAR(200) NULL
    );
END;
GO

-- 2. El despachador busca solo las pendientes vencidas
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_NotificacionesPendientes_Proximo' AND object_id = OBJECT_ID(N'dbo.NotificacionesPendientes'))
BEGIN
    CREATE INDEX IX_NotificacionesPendientes_Proximo ON dbo.NotificacionesPendientes(ProximoIntento, IdTrabajo) WHERE Estado = 'Pendiente';
END;
GO

-- Diagnóstico de verificación
SELECT N'NotificacionesPendientes' AS Objeto,
       CASE WHEN OBJECT_ID(N'dbo.NotificacionesPendientes', N'U') IS NULL THEN 0 ELSE 1 END AS Existe
UNION ALL
SELECT N'IX_NotificacionesPendientes_Proximo',
       CASE WHEN EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_NotificacionesPendientes_Proximo') THEN 1 ELSE 0 END;
GO
