# Alerta por pronóstico de lluvia (Etapa 9.4, T26)

Precipitación horaria observada y pronosticada para Santa Cruz de la Sierra solo desde
Open-Meteo (D35; condiciones de uso para servicio público pendientes en P9), aplicable
únicamente a anegamiento / categoría `AguaDrenaje` (D23).

Plan: `docs/fair/PLAN_IMPLEMENTACION_FERIA.md` secciones 6 (E9.4), 7.5, 8 y 9.1 (D8, D23,
D35, P9, V35).

## Tablas (`ScriptDatabase/19_Alerta_Lluvia.sql`)

Registrado en `DatabaseScriptRunner` después de `18_Analisis.sql`, idempotente:

| Objeto | Para qué |
|---|---|
| `dbo.UmbralesAlertaLluvia` | Umbrales por nivel (`Amarilla`, `Naranja`, `Roja`). Se siembran en `NULL` sin valores inventados; `CK_UmbralesAlertaLluvia_Fuente` impide cargar un umbral sin fuente histórica. |
| `dbo.AlertasLluvia` | Lecturas de Open-Meteo (`LluviaObservadaMm`, `PrecipitacionMm`, `PrecipitacionMaxHorariaMm`, `Nivel`, `Umbral`, `FuenteUmbral`, `VigenteDesde`, `VigenteHasta`). |
| `UX_NotificacionesEnviadas_TipoCuentaSinIncidente` | Deduplicación atómica de avisos `AlertaLluvia:<idAlerta>` en `dbo.NotificacionesEnviadas` (`IdIncidente IS NULL`), borrados al eliminar la cuenta (D19). |

## Umbrales calibrados

- Al iniciar, los tres niveles nacen en `NULL`. Mientras ningún umbral esté calibrado con
  fuente, toda lectura queda en nivel `SinUmbralCalibrado`, `alertaActiva = false` y nunca
  se envía push de alerta.
- Una persona administradora configura los umbrales con `PUT /api/admin/clima/umbrales`
  (requiere `fuente` no vacía y orden estricto `Amarilla < Naranja < Roja`).

## Sondeo programado y aviso por zona

- `AlertaLluviaHostedService` sondea Open-Meteo cada `AlertaLluvia__IntervaloSondeoSegundos`
  (por defecto `1800` s; `0` desactiva el sondeo automático).
- Cuando el nivel cambia y pasa a un nivel activo (`Amarilla`, `Naranja`, `Roja`):
  - publica `AlertaLluviaActualizada` en `/hubs/operacion` al equipo;
  - calcula las celdas H3 de resolución 9 de los tramos con susceptibilidad `Alta` o
    `Muy alta` (`SusceptibilidadTramo`) expandidas `Notificaciones__AnillosH3` anillos;
  - guarda el aviso en la bandeja durable de notificaciones (T30, `NotificacionesPendientes`,
    ver `notificaciones.md`) con el id de la alerta, el nivel, los milímetros y las celdas; el
    despachador avisa a las cuentas activas con lugares guardados (`RecibirAvisos = 1`) en esas
    celdas, registra cada envío en `NotificacionesEnviadas` (`Tipo = AlertaLluvia:<idAlerta>`) y
    reintenta los envíos fallidos.

## Lista priorizada y órdenes preventivas

- Con alerta activa, `GET /api/clima/alerta/prioridades` cruza `dbo.RedDrenaje` y los
  incidentes abiertos de `sumidero_tapado` / `canal_desbordado` con los tramos `Alta` /
  `Muy alta` de `SusceptibilidadTramo` dentro de `AlertaLluvia__RadioDrenajeMetros`
  (ordenados por índice de susceptibilidad descendente y distancia ascendente).
- `POST /api/clima/alerta/ordenes-preventivas` delega en `CuadrillaService.CrearPreventivaAsync`
  (mismo repositorio, auditoría y eventos que las órdenes correctivas; requiere alerta
  activa).

## Endpoints

| Método y ruta | Acceso | Propósito |
|---|---|---|
| `GET /api/public/clima/alerta` | Anónimo; límite por IP `RateLimits__Publico__*` (T30) | Nivel actual (o `SinUmbralCalibrado` / `SinDatos`), fuente Open-Meteo, fecha, atribución P9 y marca `desactualizado`. |
| `GET /api/clima/alerta/prioridades` | `Validador`, `Administrador` | Lista priorizada de drenajes y sumideros cerca de tramos de alta susceptibilidad (solo con alerta activa). |
| `POST /api/clima/alerta/ordenes-preventivas` | `Validador`, `Administrador` | Crea una orden preventiva en `CuadrillaService` durante una alerta activa. |
| `GET /api/admin/clima/umbrales` | `Administrador` | Consulta los umbrales y si hay calibración vigente. |
| `PUT /api/admin/clima/umbrales` | `Administrador` | Configura o limpia umbrales (con fuente obligatoria y orden creciente). |
| `POST /api/admin/clima/sondear` | `Administrador` | Dispara un sondeo inmediato de Open-Meteo (útil tras calibrar o en protocolo §9.1). |
