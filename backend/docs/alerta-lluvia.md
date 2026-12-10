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

`ScriptDatabase/23_Sala_Eventos_Y_Lluvia_Horaria.sql` agrega `dbo.LluviaHoraria`: la serie
horaria de cada sondeo (S30 C4, ver abajo).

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

## Serie por hora y pronóstico (S30 C4)

- Cada sondeo guarda en `dbo.LluviaHoraria` todas las horas que devolvió Open-Meteo
  (`past_hours = AlertaLluvia__HorasObservadas`, `forecast_hours = AlertaLluvia__HorasPronostico`):
  una fila por hora; el sondeo siguiente reemplaza el valor y la marca `Observada` (hora ya
  pasada al leer) de esa hora. Una hora sin valor no se guarda: nunca se inventa un 0.
- Si guardar la serie falla se registra en el log; la alerta del sondeo igual se guarda y se
  evalúa.
- `GET /api/public/clima/pronostico` sirve las horas guardadas después de `ahora − 6 h` y
  hasta `ahora + 12 h` tal como están (sin rellenar huecos). Con `HorasObservadas` menor que 6
  o `HorasPronostico` menor que 12 la serie es más corta.
- **Retención**: `RetencionLluviaHorariaHostedService` (registrado por `AddAlertaLluvia`, único
  dueño del borrado) borra cada hora las filas con `Hora` anterior a
  `ahora − AlertaLluvia__RetencionHorariaDias` días (30 por defecto; de 1 a 3650, un valor fuera
  de rango usa el de por defecto). La hora justo en el corte se conserva. Corre aunque el sondeo
  automático esté desactivado; la primera pasada es una hora después del arranque y un fallo se
  registra en el log y se reintenta en la pasada siguiente. Con el mínimo de un día nunca borra
  horas de la ventana de `GET /api/public/clima/pronostico` (últimas 6 h) ni de la
  `lluviaObservada` de `GET /api/sala/linea-tiempo` en su ventana por defecto (últimas 6 h); una
  ventana de la línea de tiempo más vieja que la retención devuelve `lluviaObservada` vacía.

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
| `GET /api/public/clima/pronostico` | Anónimo; límite por IP `RateLimits__Publico__*` | `{ generadoEn, fuente: "Open-Meteo", umbralMmHora, horas: [{ hora, precipitacionMm, observada }] }`. `generadoEn` = hora del último sondeo que guardó la serie (`null` si nunca); `horas` vacía antes del primer sondeo. `umbralMmHora` = umbral calibrado (con fuente) del nivel más bajo cuya ventana es de 1 hora; `null` si no hay ninguno (un umbral de una ventana mayor nunca se divide por horas). |
| `GET /api/clima/alerta/prioridades` | `Validador`, `Administrador` | Lista priorizada de drenajes y sumideros cerca de tramos de alta susceptibilidad (solo con alerta activa). |
| `POST /api/clima/alerta/ordenes-preventivas` | `Validador`, `Administrador` | Crea una orden preventiva en `CuadrillaService` durante una alerta activa. |
| `GET /api/admin/clima/umbrales` | `Administrador` | Consulta los umbrales y si hay calibración vigente. |
| `PUT /api/admin/clima/umbrales` | `Administrador` | Configura o limpia umbrales (con fuente obligatoria y orden creciente). |
| `POST /api/admin/clima/sondear` | `Administrador` | Dispara un sondeo inmediato de Open-Meteo (útil tras calibrar o en protocolo §9.1). |
