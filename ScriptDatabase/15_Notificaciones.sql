USE VisorDatosSIG;
GO

/* =========================================================================
   Script 15: Notificaciones y retención (Alerta Cruceña, Etapa 8)
   Sistema: VisorDatosSIG / Alerta Cruceña (plan de feria, secciones 7.2,
            8, 14.2 y Etapa 8; PT-28, PT-29, PT-47)
   Depende de: 13_cuentas.sql (DispositivosPush, NotificacionesEnviadas) y
               14_Incidentes.sql (Incidentes).
   Idempotente: cada objeto se agrega solo si no existe. No crea tablas ni
   toca filas.

   - DispositivosPush.AvisosPendientes: aviso opcional por dispositivo para
     las personas validadoras (push por cada reporte pendiente nuevo, D25,
     PT-47). Solo cuenta mientras la cuenta tenga el rol Validador.
   - UX_NotificacionesEnviadas_TipoCuentaIncidente: una sola notificación por
     tipo, cuenta e incidente (deduplicación de los avisos por zona, V17).
   - IX_Incidentes_FotoVigente: el trabajo de retención busca las fotos de
     más de 90 días sin recorrer toda la tabla (D19, sección 14.2).
   ========================================================================= */

-- 1. Aviso de reportes pendientes por dispositivo (validadores)
IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID(N'dbo.DispositivosPush') AND name = N'AvisosPendientes')
BEGIN
    ALTER TABLE dbo.DispositivosPush ADD AvisosPendientes BIT NOT NULL CONSTRAINT DF_DispositivosPush_AvisosPendientes DEFAULT (0);
END;
GO

-- 2. Una notificación por tipo, cuenta e incidente
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_NotificacionesEnviadas_TipoCuentaIncidente' AND object_id = OBJECT_ID(N'dbo.NotificacionesEnviadas'))
BEGIN
    CREATE UNIQUE INDEX UX_NotificacionesEnviadas_TipoCuentaIncidente ON dbo.NotificacionesEnviadas(Tipo, IdCuenta, IdIncidente) WHERE IdCuenta IS NOT NULL AND IdIncidente IS NOT NULL;
END;
GO

-- 3. Fotos todavía guardadas, por fecha de reporte (retención de 90 días)
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Incidentes_FotoVigente' AND object_id = OBJECT_ID(N'dbo.Incidentes'))
BEGIN
    CREATE INDEX IX_Incidentes_FotoVigente ON dbo.Incidentes(FechaReporte) INCLUDE (FotoClave) WHERE FotoClave IS NOT NULL AND FotoEliminadaEn IS NULL;
END;
GO

-- Diagnóstico de verificación
SELECT N'DispositivosPush.AvisosPendientes' AS Objeto,
       CASE WHEN COL_LENGTH(N'dbo.DispositivosPush', N'AvisosPendientes') IS NULL THEN 0 ELSE 1 END AS Existe
UNION ALL
SELECT N'UX_NotificacionesEnviadas_TipoCuentaIncidente',
       CASE WHEN EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_NotificacionesEnviadas_TipoCuentaIncidente') THEN 1 ELSE 0 END
UNION ALL
SELECT N'IX_Incidentes_FotoVigente',
       CASE WHEN EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Incidentes_FotoVigente') THEN 1 ELSE 0 END;
GO
