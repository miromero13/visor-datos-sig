# Posición GPS de las cuadrillas durante el turno (contrato C7)

La app de Alerta Cruceña, en modo Cuadrilla y con el turno iniciado, manda su posición cada 15 s (decisión D1:
todo el turno, también con la pantalla apagada, con la notificación fija «Compartiendo ubicación del turno»). La
Sala de situación muestra la lista «Cuadrillas en turno» y los marcadores en el mapa. Plan:
`docs/fair/PLAN_SALA_SITUACION.md`, fase 5. Código: `backend/VisorDatosSig.Api/Application/Services/Cuadrillas/`
(`PosicionCuadrilla*.cs`, `SqlPosicionCuadrillaRepository.cs`). Las órdenes de cuadrilla están en `cuadrillas.md`.

## Privacidad

La ubicación de una persona es un dato personal. Reglas que aplica la API:

- **Solo durante el turno.** Solo se guarda lo que la app manda con el turno iniciado; `turno: "fin"` lo termina y
  desde ese momento la cuadrilla no aparece en `GET /api/cuadrillas/en-turno` (vuelve a aparecer con el primer punto
  de un turno nuevo).
- **Solo la propia cuadrilla escribe.** `POST /api/cuadrillas/posicion` exige el rol `Cuadrilla`; la cuenta sale del
  token, nunca del cuerpo (un `idCuenta` en el cuerpo se ignora). Validador y Administrador no pueden mandar puntos.
- **Solo el equipo revisor lee.** `GET /api/cuadrillas/en-turno` y los eventos del hub son solo para `Validador` y
  `Administrador`; ni otras cuadrillas ni ciudadanos los reciben. La lista solo muestra la **última** posición; no
  hay endpoint de recorrido ni historial.
- **Retención corta.** Un proceso de la API borra cada 10 min los puntos con más de
  `Cuadrillas__RetencionPosicionesHoras` horas (24 por defecto). El punto que cumple justo el límite se borra en la
  pasada siguiente.
- **Eliminación de la cuenta.** Al eliminar la cuenta (D19) se **borran** todos sus puntos (no quedan anónimos).
- **No se copian a otro lado.** Los eventos de posición van directo por el hub (`IHubContext<OperacionHub>`), no por
  `IOperacionEventos`, así que no se guardan en el registro de eventos de la sala (C5, retención más larga).

## Tabla (`ScriptDatabase/24_Cuadrillas_Posiciones.sql`)

Idempotente; `--migrate-database` y la inicialización del contenedor lo ejecutan después de
`22_Catalogo_Servicios_Y_Hexagonos.sql` (y del 23, cuando exista) y lo anotan en `dbo.ScriptsAplicados`. Depende de
`13_cuentas.sql` (`Cuentas`).

| Tabla u objeto | Contenido |
|---|---|
| `PosicionesCuadrilla` | `IdPosicion` (`BIGINT IDENTITY`), `IdCuenta` (FK a `Cuentas`), `Lat`, `Lon` (WGS 84, con CHECK de rango), `PrecisionM`, `RumboGrados`, `VelocidadMs` (opcionales; precisión y velocidad desde 0, rumbo de 0 a menos de 360), `FechaDispositivo` (`DATETIMEOFFSET`, con la zona del teléfono), `FechaRecepcion` (UTC del servidor), `EjecucionesEnCola` (desde 0), `Turno` (`activo`, `fin`). |
| `IX_PosicionesCuadrilla_CuentaFecha` | `(IdCuenta, FechaRecepcion DESC, IdPosicion DESC)`: último punto de cada cuenta y control de los 5 s. |
| `IX_PosicionesCuadrilla_FechaRecepcion` | Borrado por retención. |

## `POST /api/cuadrillas/posicion` (rol `Cuadrilla`)

```json
{ "lat": -17.7801, "lon": -63.179, "precisionM": 8.5, "rumboGrados": 90, "velocidadMs": 4.2,
  "fechaDispositivo": "2026-12-10T10:15:00-04:00", "ejecucionesEnCola": 0, "turno": "activo" }
```

Responde **204** sin cuerpo. A lo sumo se guarda **un punto cada 5 s por cuenta**: uno que llega antes de que pasen
5 s desde el último guardado (según la hora del servidor) también responde 204, pero no se guarda ni se publica.
`turno: "fin"` se guarda siempre, aunque llegue dentro de los 5 s. Sin límite de solicitudes por minuto: el control de
los 5 s es el freno.

| Error | `detail` |
|---|---|
| 400 `lat` fuera de -90..90, `lon` fuera de -180..180 o alguna falta | `Indicá lat (entre -90 y 90) y lon (entre -180 y 180).` |
| 400 `precisionM` o `velocidadMs` negativos, `rumboGrados` fuera de 0..<360 | `precisionM y velocidadMs, si van, son números desde 0; rumboGrados, de 0 a menos de 360.` |
| 400 `fechaDispositivo` falta, no es ISO 8601 o no tiene zona | `Indicá fechaDispositivo en formato ISO 8601 con zona horaria (por ejemplo 2026-12-09T10:15:00-04:00).` |
| 400 `fechaDispositivo` más de 5 min adelantada respecto del servidor (5 min justos se aceptan) | `fechaDispositivo está más de 5 minutos adelantada respecto del servidor: revisá la hora del teléfono.` |
| 400 `ejecucionesEnCola` falta o es negativo | `Indicá ejecucionesEnCola: un entero desde 0.` |
| 400 `turno` falta o no es `activo` ni `fin` | `Indicá turno: activo o fin.` |
| 401 / 403 | Sin sesión / la cuenta no tiene el rol `Cuadrilla`. |
| 503 | `Las órdenes de cuadrilla no están disponibles. Volvé a intentar en unos minutos.` |

Un 400 no guarda nada.

## `GET /api/cuadrillas/en-turno` (`Validador`, `Administrador`)

```json
{ "data": { "items": [
  { "idCuenta": "…", "nombre": "Cuadrilla Norte", "codigo": "C-02", "lat": -17.78, "lon": -63.18,
    "ultimaPosicionEn": "2026-12-10T14:15:02+00:00", "ejecucionesEnCola": 2, "estado": "EnRuta",
    "ordenesAbiertas": 2, "idOrdenEnCurso": "…" } ] }, "meta": {} }
```

- Lista las cuentas **activas con el rol `Cuadrilla`** cuyo último punto tiene a lo sumo **12 h** (12 h justas
  todavía entran) y no es `turno: "fin"`. Orden: nombre, después id. `Cache-Control: private, no-store`.
- `ultimaPosicionEn`: hora de recepción del servidor (ISO 8601 con zona).
- `estado`: `SinConexion` si el último punto tiene **más de 120 s** (120 s justos todavía no); si no, `EnRuta` si la
  cuadrilla tiene alguna orden abierta (`Asignada` u `Observada`) y `EnTurno` si no tiene ninguna.
- `ordenesAbiertas`: órdenes abiertas de la cuenta. `idOrdenEnCurso`: la primera de «mis órdenes» (la asignada más
  reciente) o `null` si no tiene.

## Eventos del hub (`/hubs/operacion`)

Solo a los grupos `rol:Validador` y `rol:Administrador` (una persona con los dos roles lo recibe una vez):

| Evento | Cuándo | Contenido |
|---|---|---|
| `PosicionCuadrillaActualizada` | Se guardó un punto `activo` | El mismo ítem de `GET /api/cuadrillas/en-turno`. |
| `TurnoCuadrillaTerminado` | Se guardó un punto `fin` | `{ "idCuenta": "…" }`: la sala quita el marcador. |

Un punto ignorado por los 5 s no publica nada.

## Configuración

| Variable | Por defecto | Uso |
|---|---|---|
| `Cuadrillas__RetencionPosicionesHoras` | 24 | Horas que se conservan los puntos (entero de 1 a 720; otro valor usa 24). |

Fijos en el código: 5 s entre puntos guardados, 12 h de ventana de la lista, 120 s para `SinConexion`, 5 min de
desfase máximo del reloj del teléfono y 10 min entre pasadas del borrado.

## Pruebas

- `CuadrillaPosicionTests`: roles, cuenta del token, validación, 5 s, estados en el límite de 120 s, 12 h, fin de
  turno, eventos del hub por grupo, retención y eliminación de la cuenta (memoria, sin SQL Server).
- `PosicionesCuadrillaScriptTests`: estructura del script 24 y su lugar en el orden.
- `SqlPosicionCuadrillaRepositoryTests`: contra SQL Server real; solo en CI (en local se informan como omitidas).
