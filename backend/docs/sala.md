# Sala de situación: historial de eventos y línea de tiempo (T55)

Datos del panel `/panel` que no estaban en la API: el historial del feed «Eventos en vivo»
y la línea de tiempo de 6 h con «Repetir 6 h». Plan: `docs/fair/PLAN_SALA_SITUACION.md`,
fases 2 (2e) y 3; contratos S30 C5 y C6 de `odd/tasks/alerta-crucena.md`. Los otros
contratos de esas fases están en `incidentes.md` (C1, C3), `ruteo.md` (C2) y
`alerta-lluvia.md` (C4).

## Tablas (`ScriptDatabase/23_Sala_Eventos_Y_Lluvia_Horaria.sql`)

Registrado en `DatabaseScriptRunner` después de `22_Catalogo_Servicios_Y_Hexagonos.sql`,
idempotente; la inicialización del contenedor lo aplica a una base ya creada
(`dbo.ScriptsAplicados`). No siembra filas.

| Objeto | Para qué |
|---|---|
| `dbo.EventosOperacion` | Cada publicación del hub `/hubs/operacion`: `OcurridoEn`, `Tipo` (nombre del evento), `Datos` (el mismo JSON que recibió el hub; `ISJSON`), `Roles` (audiencia, `,Validador,Administrador,`) e `IdCuenta` (solo en eventos para una persona, por ejemplo `OrdenCuadrillaAsignada`). Índice `IX_EventosOperacion_OcurridoEn`. |
| `dbo.LluviaHoraria` | Serie horaria de Open-Meteo de cada sondeo; la borra el módulo de lluvia según `AlertaLluvia__RetencionHorariaDias` (ver `alerta-lluvia.md`). |

## Historial de eventos (C5)

- Se guarda en el único punto de publicación, `SignalROperacionEventos`, antes de enviar al
  hub: todas las publicaciones (incidentes, restricciones, órdenes y ejecuciones de
  cuadrilla, alerta de lluvia), aunque no haya nadie conectado.
- Si guardar falla, se registra en el log (`AlertaOperacion: no se pudo guardar …`) y ni la
  acción ni el envío al hub fallan. Se guarda sin la cancelación del pedido (la acción ya
  ocurrió).
- No se guardan las posiciones GPS de cuadrillas (`PosicionCuadrillaActualizada`, C7): son
  datos personales con su propia retención.
- Sin cadena de conexión (`ConnectionStrings__MigrationDb`) no se guarda ni se lee nada.
- **Retención**: `RetencionEventosHostedService` borra cada hora los eventos con
  `OcurridoEn` anterior a `ahora − Sala__RetencionEventosHoras` (48 h por defecto; de 6 a
  8760; un valor fuera de rango usa 48). `IdCuenta` no tiene clave foránea: al eliminar una
  cuenta sus eventos se van con la retención.

## Endpoints

Validador o Administrador (`AlertaValidador`); la cuadrilla y los ciudadanos reciben 403 y
sin sesión 401. Fechas ISO 8601 con zona (UTC en las respuestas).

| Método y ruta | Respuestas |
|---|---|
| `GET /api/sala/eventos?desde=` | `{ items: [{ id, ocurridoEn, tipo, datos }] }`: hasta 200 eventos, el más nuevo primero, desde `desde` (por defecto y como máximo las últimas 6 h: una fecha anterior se toma como `ahora − 6 h`). `tipo` = nombre del evento del hub y `datos` = el mismo JSON que mandó el hub. Solo los eventos que la persona podía recibir por el hub: con uno de sus roles en la audiencia y, si el evento era para una cuenta, solo si es la suya. 400 «desde debe ser una fecha ISO 8601 con zona, por ejemplo 2026-12-10T12:00:00-04:00.»; 503 si la base falla. |
| `GET /api/sala/linea-tiempo?desde=&hasta=` | `{ desde, hasta, cubetas: [{ inicio, reportes }], incidentes: [{ id, codigo, idTipo, categoria, lat, lon, reportadoEn, validadoEn, cerradoEn, estado }], restricciones: [{ id, idIncidente, tipo, desde, hasta, geometria }], lluviaObservada: [{ hora, mm }] }`. Detalle abajo. 400 «desde y hasta deben ser fechas ISO 8601 con zona, por ejemplo 2026-12-10T12:00:00-04:00.», «desde debe ser anterior a hasta.», «La ventana puede ser de hasta 6 horas.»; 503 si la base falla. |

### Línea de tiempo (C6)

- Ventana: `hasta` por defecto ahora; `desde` por defecto `hasta − 6 h`; como máximo 6 h.
- `cubetas`: cubetas de 10 min alineadas al reloj (00, 10, 20…) desde la que contiene
  `desde` hasta la que contiene `hasta` (36 en una ventana alineada de 6 h, 37 si no está
  alineada); `reportes` = incidentes reportados en esa cubeta y dentro de `[desde, hasta]`.
- `incidentes`: los reportados hasta `hasta` que no se cerraron antes de `desde` (también los
  abiertos desde antes), del más viejo al más nuevo, hasta 5000. `estado` es el actual;
  `validadoEn` = `FechaValidacion`; `cerradoEn` = `FechaCierre` (resuelto, vencido,
  rechazado o fusionado). Sin cuenta, foto ni descripción.
- `restricciones`: las de `dbo.RestriccionesTramo` cuyo intervalo toca la ventana. `hasta` es
  el fin real: el `Hasta` previsto o, si se dio de baja antes, `FechaBaja`; `null` = sigue
  hasta resolver. `geometria` = LineString GeoJSON del tramo en el grafo cargado (como
  `GET /api/tramos`); `null` si la restricción es de otra instantánea o no hay grafo.
- `lluviaObservada`: horas de `dbo.LluviaHoraria` marcadas como observadas dentro de la
  ventana (`hora` es la marca horaria de Open-Meteo; `mm` la precipitación de esa hora). Sin
  sondeos, vacía: nunca se inventa una curva.

## Configuración en producción (solo nombres)

`Sala__RetencionEventosHoras` (pasada por `compose.yaml`; documentada en `backend/README.md`
y en el `README.md` de la raíz).

## Pruebas

- Sin SQL Server: `SalaEventosTests`, `SalaLineaTiempoTests`, `SalaScriptTests`,
  `ClimaPronosticoTests`, `TramosBuscarTests`, `IncidentesDuplicadosTests`,
  `ValidarTipoRestriccionTests`.
- Con SQL Server (solo CI): `SqlSalaRepositoryTests` (script 23 dos veces, eventos, serie de
  lluvia, línea de tiempo y búsqueda de calles).
