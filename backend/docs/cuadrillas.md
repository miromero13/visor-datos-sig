# Cuadrillas de drenaje de Alerta Cruceña (Etapa 7, T22)

Órdenes de cuadrilla a partir de incidentes validados de drenaje, la lista del equipo, las
órdenes propias de cada cuadrilla y la ejecución en la calle con foto, GPS y clave de
idempotencia. Plan: Etapa 7, secciones 7.4, 8 y 14.2 de
`docs/fair/PLAN_IMPLEMENTACION_FERIA.md`. El módulo de agua (cortes y reconexiones,
`/api/mobile/*`) no cambia.

## Tablas (`ScriptDatabase/17_Cuadrillas.sql`)

Idempotente; `--migrate-database` lo ejecuta después de `16_Idempotencia_Incidentes.sql`.
Depende de `13_cuentas.sql` (`Cuentas`) y `14_Incidentes.sql` (`Incidentes`,
`RestriccionesTramo`). Los números 18 (análisis) y 19 (alerta de lluvia) quedan reservados.

| Tabla u objeto | Contenido |
|---|---|
| `OrdenesCuadrilla` | `IdOrden` (GUID), `IdIncidente` (NULL solo en `Preventiva`), `IdCuenta` (la cuadrilla; NULL al eliminar la cuenta), `Tipo` (`Correctiva`, `Preventiva`), `Estado` (`Asignada`, `Observada`, `Completada`, `Cancelada`), `Prioridad` (`Alta`, `Media`, `Baja`), `Indicaciones` (hasta 500), `IdAsignadoPor`, `FechaAsignacion`, `FechaCierre` (solo en estados finales), `UltimoResultado`, `CuentaDesvinculadaEn`. |
| `UX_OrdenesCuadrilla_IncidenteAbierta` | Único filtrado: un incidente tiene a lo sumo una orden abierta (`Asignada` u `Observada`). |
| `EjecucionesCuadrilla` | `IdEjecucion` (GUID), `IdOrden`, `IdCuenta` (quien ejecutó; NULL al eliminar la cuenta), `ClaveIdempotencia` (`VARCHAR(100)`, `Latin1_General_BIN2`), `HashSolicitud` (SHA-256), `Resultado` (`Resuelto`, `NoResuelto`, `Observado`), `Observacion` (hasta 500), `FotoClave`, `FotoEliminadaEn`, `Geom` (POINT SRID 4326, opcional), `FechaDispositivo` (`DATETIMEOFFSET`, con la zona del teléfono), `FechaRecepcion` (UTC del servidor), `CuentaDesvinculadaEn`. |
| `UX_EjecucionesCuadrilla_CuentaClave` | Único filtrado `(IdCuenta, ClaveIdempotencia) WHERE IdCuenta IS NOT NULL`: la clave es única por cuenta de cuadrilla. |
| `IX_EjecucionesCuadrilla_FotosPendientes` | Filtrado: la retención encuentra las fotos vencidas sin recorrer la tabla. |

## Estados de una orden

- `Asignada`: creada o reasignada, espera a la cuadrilla.
- `Observada`: la última ejecución fue `NoResuelto` u `Observado`. La orden **sigue
  abierta**: la cuadrilla puede volver y ejecutar otra vez, o el equipo la reasigna o la
  cancela.
- `Completada` (final): una ejecución `Resuelto`.
- `Cancelada` (final): la canceló el equipo o se eliminó la cuenta de la cuadrilla.

## Qué incidentes generan órdenes

Solo un incidente **Validado** de un tipo con el interruptor «Genera orden de cuadrilla»
encendido (`dbo.TiposIncidente.GeneraOrdenCuadrilla`, T74, S34). El interruptor reemplaza la
lista fija `CuadrillaOptions.CodigosTiposConOrden`, que ya no existe.

- `ScriptDatabase/29_Tipos_Generan_Orden.sql` agrega la columna (`BIT NOT NULL`, por defecto 0)
  y, solo al agregarla, la enciende en `SumideroTapado` (Sumidero tapado), `CanalDesbordado`
  (Canal desbordado), `CalleAnegada` (Calle anegada) y `CalleBloqueada` (Calle bloqueada).
  Repetir el script conserva lo que cambió Administración.
- Una persona administradora lo cambia por tipo en «Tipos de incidente» de `/panel/admin`
  (`PUT /api/admin/tipos-incidente/{id}` con `generaOrdenCuadrilla`; ver
  `backend/docs/incidentes.md`). El cambio vale desde el siguiente pedido: el tipo se lee de la
  base en cada `POST /api/cuadrillas/ordenes`.
- Un tipo apagado responde 422 con los tipos encendidos, por `idTipo`: «Solo los incidentes de
  tipo Calle anegada, Sumidero tapado, Canal desbordado o Calle bloqueada generan órdenes de
  cuadrilla.» (con la siembra). Sin ninguno encendido: «Ningún tipo de incidente genera órdenes
  de cuadrilla. Pedile a un administrador que lo habilite en «Tipos de incidente».».
- La orden sigue asignada a una cuenta de cuadrilla (como antes).

Un incidente `Pendiente`, `Derivado` (ya es de otra entidad) o cerrado no genera órdenes.
Las órdenes `Preventiva` quedan reservadas para la alerta de lluvia (T26): el modelo las
admite, pero `POST /api/cuadrillas/ordenes` las rechaza con 422. La lista priorizada de la
alerta de lluvia (`GET /api/clima/alerta/prioridades`) sigue tomando solo incidentes abiertos
de drenaje (`AlertaLluviaService.CodigosTiposDrenaje`: `SumideroTapado`, `CanalDesbordado`),
sin importar el interruptor.

## Ejecución (`POST /api/cuadrillas/ordenes/{id}/ejecutar`)

- Solo la cuenta de cuadrilla dueña de la orden. Para cualquier otra cuadrilla la orden
  «no existe» (404), igual que una orden inexistente. Validador, Administrador y Ciudadano
  reciben 403.
- `multipart/form-data` con `resultado` (`Resuelto`, `NoResuelto`, `Observado`),
  `observacion?` (hasta 500), `foto?` (JPEG, PNG o WebP de hasta 20 MB; se reescribe sin
  EXIF/GPS, XMP ni comentarios, igual que la foto de un reporte), `lat?` y `lon?` (las dos
  o ninguna) y `fechaDispositivo` (ISO 8601 **con zona**, por ejemplo
  `2026-12-09T10:15:00-04:00`).
- Cabecera **obligatoria** `Idempotency-Key` (de 1 a 100 caracteres ASCII visibles, sin
  espacios), con la misma semántica que `POST /api/incidentes`:
  - la primera vez: 201 con `{ ejecucion, orden }`;
  - un reintento de la misma cuenta con la misma clave y la misma ejecución (resultado,
    observación, GPS, fecha del dispositivo, orden y bytes de la foto): 200 con la ejecución
    guardada, la orden en su estado actual y `Idempotent-Replayed: true`. No se guarda,
    audita ni anuncia nada otra vez, aunque la orden ya esté cerrada;
  - la misma clave con otra ejecución (incluida otra orden): 422;
  - sin clave o con una clave inválida: 400.
  La clave no vence: queda en la fila de la ejecución. Es única por cuenta (otra cuadrilla
  puede usar la misma clave).
- Todo pasa en **una transacción** con `UPDLOCK, HOLDLOCK` sobre la clave de la cuenta y
  la fila de la orden: dos reintentos simultáneos guardan una sola ejecución (el otro
  recibe 200 con la misma). Dentro de la misma transacción se guarda la ejecución, se
  actualiza la orden y, con `Resuelto`, se resuelve el incidente y se levantan sus
  restricciones.
- **`Resuelto`**: la orden pasa a `Completada`; si el incidente está `Validado` o
  `Derivado` (los estados desde los que `MaquinaEstadosIncidente` permite Resolver), pasa
  a `Resuelto` con `FechaCierre` y todas sus restricciones activas quedan `Activa = 0`
  (`FechaBaja`). Después de confirmar: se refrescan las restricciones en memoria del ruteo,
  se audita `AlertaIncidenteResuelto` (`incidente`, `restricciones`, `orden`, cuenta de la
  cuadrilla), se emiten `IncidenteEstadoCambiado` y `RestriccionLevantada` y corre el
  `IIncidenteObservador` de siempre (el gancho de notificaciones del cambio de estado). Si
  el incidente ya estaba cerrado (resuelto a mano o vencido) la orden se completa igual y
  el incidente no cambia.
- **`NoResuelto` u `Observado`**: la orden pasa a (o queda en) `Observada`; el incidente y
  sus restricciones no cambian.
- Toda ejecución nueva se audita (`AlertaEjecucionCuadrillaRegistrada`) y se avisa a
  validadores y administradores por el hub (`EjecucionCuadrillaRegistrada`).
- Orden `Completada` o `Cancelada`: 409 «La orden ya está <estado>: no admite más
  ejecuciones.».

## Cancelar y reasignar

- `POST /api/cuadrillas/ordenes/{id}/cancelar` (`{ motivo? }`): una orden abierta pasa a
  `Cancelada` con `FechaCierre`. El motivo va al log de auditoría
  (`AlertaOrdenCuadrillaCancelada`), no a la tabla. La cuadrilla recibe
  `OrdenCuadrillaRetirada` (`motivo = Cancelada`). Cancelar libera el incidente para una
  orden nueva.
- `POST /api/cuadrillas/ordenes/{id}/reasignar` (`{ idCuenta }`): una orden abierta pasa a
  otra cuenta activa con rol Cuadrilla, vuelve a `Asignada` y su `FechaAsignacion` es la
  de la reasignación. La cuadrilla anterior recibe `OrdenCuadrillaRetirada`
  (`motivo = Reasignada`); la nueva, `OrdenCuadrillaAsignada` y el push. Sus ejecuciones
  anteriores quedan en la orden (y con su cuenta). Auditoría
  `AlertaOrdenCuadrillaReasignada`.
- Si a una cuenta se le quita el rol Cuadrilla, sus órdenes abiertas siguen a su nombre
  pero ya no puede ejecutarlas: el equipo las reasigna o las cancela.

## Tiempo real y push

| Evento (`/hubs/operacion`) | Para | Contenido |
|---|---|---|
| `OrdenCuadrillaAsignada` | Solo las conexiones de la cuenta de cuadrilla asignada | La orden como en `mis-ordenes`. |
| `OrdenCuadrillaRetirada` | Solo las conexiones de la cuadrilla que la pierde | `{ idOrden, motivo }` (`Cancelada` o `Reasignada`). |
| `OrdenCuadrillaActualizada` | Validador, Administrador | La orden como en la lista del equipo (alta, cancelación, reasignación). |
| `EjecucionCuadrillaRegistrada` | Validador, Administrador | `{ orden, ejecucion }`. |

Una orden nueva o reasignada además manda un push FCM a los dispositivos activos de esa
cuenta por el servicio de notificaciones existente (`OrdenAsignada`, ver
`notificaciones.md`). Sin FCM configurado es un no-op con log.

## Fotos de ejecución

Se guardan en la misma carpeta privada que las fotos de reportes (`Incidentes__FotosPath`)
con el prefijo `ejecucion_`; nada las sirve en forma estática. Solo
`GET /api/cuadrillas/ejecuciones/{id}/foto` las entrega, a Validador, Administrador y la
cuadrilla que hizo la ejecución o que tiene la orden ahora (otra cuadrilla: 404), con
`X-Content-Type-Options: nosniff` y `Cache-Control: private, no-store`.

**Retención (§14.2):** el trabajo de 90 días (`RetencionFotosService`) borra también las
fotos de ejecuciones con `FechaRecepcion` de más de 90 días y marca `FotoEliminadaEn`; la
ejecución queda. Desde ahí la foto responde 404 «La ejecución no tiene foto.».

## Eliminación de la cuenta de una cuadrilla (D19)

`OrdenesDeCuenta` (un `ICuentaDatosEliminables`) cancela las órdenes abiertas de la cuenta
y pone `IdCuenta = NULL` y `CuentaDesvinculadaEn` en todas sus órdenes y ejecuciones.
Resultados, observaciones, puntos y fotos se conservan, anónimos (igual que los
incidentes, `IdCuentaReportante`); las fotos siguen la retención de 90 días. En la lista
del equipo esas órdenes muestran `cuadrilla: null`. Es idempotente.

## Endpoints

| Método y ruta | Acceso | Respuestas |
|---|---|---|
| `POST /api/cuadrillas/ordenes` | Validador o Administrador (`AlertaValidador`); límite `por-cuenta` | `{ idIncidente, idCuenta, prioridad, tipo?, indicaciones? }` → 201 la orden (`Location: /api/cuadrillas/ordenes/{id}`); 400 «Indicá el incidente (idIncidente).», «Indicá la cuenta de la cuadrilla (idCuenta).», «Indicá la prioridad: Alta, Media o Baja.», «Tipo de orden no válido: Correctiva o Preventiva.», «Las indicaciones pueden tener hasta 500 caracteres.»; 404 «El incidente no existe.»; 409 «Solo un incidente Validado genera una orden de cuadrilla; este está en estado <estado>.», «El incidente ya tiene una orden abierta. Reasignala o cancelala antes de crear otra.»; 422 «Solo los incidentes de tipo <tipos con el interruptor encendido, «A, B o C»> generan órdenes de cuadrilla.» (o «Ningún tipo de incidente genera órdenes de cuadrilla. Pedile a un administrador que lo habilite en «Tipos de incidente».»), «La cuenta elegida no es una cuadrilla activa.», «Las órdenes preventivas se crean con la alerta de lluvia, que todavía no está disponible. Creá una orden correctiva desde un incidente validado.» |
| `GET /api/cuadrillas/cuentas` | Validador o Administrador (`AlertaValidador`); Ciudadano y Cuadrilla: 403 | `{ items: [{ idCuenta, nombre, ordenesAbiertas }] }`: las cuentas **activas** con rol Cuadrilla, ordenadas por nombre, para elegir a quién asignar una orden (T23). `ordenesAbiertas` cuenta las `Asignada` y `Observada`. Una cuenta suspendida o eliminada, o a la que se le quitó el rol, no aparece. Sin correo ni otro dato personal: solo el nombre que el equipo ya ve en la orden (`nombre` puede ser `null`). |
| `GET /api/cuadrillas/ordenes?estado=&cuenta=&desde=&hasta=&page=&pageSize=` | Validador o Administrador | `{ items, total, page, pageSize }`, la asignación más nueva primero. `estado` admite varios separados por coma (sin filtro: todos); `cuenta` es el `IdCuenta` de la cuadrilla; `desde` (incluido) y `hasta` (excluido) filtran `FechaAsignacion` en ISO 8601; `pageSize` de 1 a 200 (50). 400 «Estado no válido: <x>. Estados: Asignada, Observada, Completada, Cancelada.», «desde y hasta van en formato ISO 8601 (por ejemplo 2026-12-09T00:00:00Z).» |
| `GET /api/cuadrillas/ordenes/{id}` | Equipo; una cuadrilla solo la propia | La orden con `ejecuciones` (de la más antigua a la más nueva); 404 «La orden no existe.» |
| `POST /api/cuadrillas/ordenes/{id}/cancelar` | Validador o Administrador | `{ motivo? }` → 200; 404; 409 «La orden ya está <estado>.» |
| `POST /api/cuadrillas/ordenes/{id}/reasignar` | Validador o Administrador | `{ idCuenta }` → 200; 400 «Indicá la cuenta de la cuadrilla (idCuenta).», «La orden ya está asignada a esa cuenta.»; 404; 409; 422 «La cuenta elegida no es una cuadrilla activa.» |
| `GET /api/cuadrillas/mis-ordenes?estado=` | Cuadrilla (`AlertaCuadrilla`) | `{ items }`: solo las órdenes de la cuenta; sin `estado`, las abiertas (`Asignada`, `Observada`). |
| `POST /api/cuadrillas/ordenes/{id}/ejecutar` | Cuadrilla dueña; límite `por-cuenta` | Ver «Ejecución». 400 «Falta la cabecera Idempotency-Key: generá una clave por ejecución y repetila en cada reintento.», «Idempotency-Key debe tener de 1 a 100 caracteres visibles, sin espacios.», «Mandá la ejecución como multipart/form-data.», «Indicá el resultado: Resuelto, NoResuelto u Observado.», «La observación puede tener hasta 500 caracteres.», «Indicá la ubicación GPS con lat y lon (las dos o ninguna).», «Indicá fechaDispositivo en formato ISO 8601 con zona horaria (por ejemplo 2026-12-09T10:15:00-04:00).», «La foto debe ser una imagen JPEG, PNG o WebP.», «La foto supera el tamaño máximo de 20 MB.»; 404 «La orden no existe.»; 409; 422 «Esta clave de idempotencia ya se usó con otra ejecución. Generá una clave nueva para una ejecución nueva.» |
| `GET /api/cuadrillas/ejecuciones/{id}/foto` | Validador, Administrador o la cuadrilla de la ejecución/orden | La foto sin metadatos; 404 «La ejecución no existe.», «La ejecución no tiene foto.» |

Sin sesión de Alerta: 401. Si falla el almacenamiento: 503 «Las órdenes de cuadrilla no
están disponibles. Volvé a intentar en unos minutos.»

**Forma de una orden.** Para el equipo: `{ id, tipo, estado, prioridad, indicaciones,
fechaAsignacion, fechaCierre, ultimoResultado, incidente, cuadrilla: { id, nombre } | null }`.
Para la cuadrilla (sin `cuadrilla`): lo mismo más `tramosAfectados` (tramos con una
restricción activa del incidente en la instantánea cargada), `tramosSugeridos` (los que
sugeriría la validación: el tramo ajustado para un bloqueo o los del radio de
penalización) y `tramosGeometria` (FeatureCollection de esos tramos, la misma geometría
del grafo que `GET /api/tramos`). `incidente` = `{ id, codigoSeguimiento, idTipo, tipo,
categoria, estado, lat, lon, descripcion, tieneFoto, fotoUrl, vigenteHasta }`. Una
ejecución: `{ id, idOrden, resultado, observacion, lat, lon, fechaDispositivo,
fechaRecepcion, tieneFoto, fotoUrl }`.

## Configuración

Este módulo **no agrega variables de entorno**. Usa las existentes:

- `Incidentes__FotosPath`: carpeta privada de fotos (también las de ejecución).
- `RateLimits__PorCuenta__PermitLimit` y `RateLimits__PorCuenta__WindowSeconds`: límite
  por cuenta de crear órdenes y ejecutar.
- `Retencion__IntervaloSegundos` y `Retencion__LoteMaximo`: el trabajo de retención.
- `Fcm__CredentialsFile` y `Fcm__ProjectId`: el push de orden asignada.

Los largos máximos (500) son fijos en `CuadrillaOptions`. Los tipos que generan órdenes no
son una clave de configuración: los decide el interruptor de cada tipo (ver «Qué incidentes
generan órdenes»).

## Pruebas

- **Sin SQL Server:** `CuadrillaOrdenTests` (alta solo desde Validado de sumidero o canal,
  cuenta de cuadrilla activa, una orden abierta por incidente, lista con filtros, cada
  cuadrilla ve solo sus órdenes, cancelar, reasignar, evento solo a la cuadrilla asignada
  y push), `CuadrillaCuentasTests` (la lista de cuadrillas: solo cuentas activas con el rol,
  órdenes abiertas, sin correo, 403 para Ciudadano y Cuadrilla), `CuadrillaEjecucionTests` (solo la dueña ejecuta, reintentos idempotentes
  incluso simultáneos, 422 con otra ejecución, `Resuelto` resuelve y levanta la
  restricción y la ruta vuelve a usar el tramo, `NoResuelto`/`Observado` dejan la orden
  abierta, foto, retención y eliminación de la cuenta) y `CuadrillasScriptTests`.
- **Con SQL Server en contenedor (solo CI):** `SqlCuadrillaRepositoryTests` (script 17
  ejecutado dos veces, la transacción de la ejecución, concurrencia con la misma clave,
  retención, desvinculación y la lista de cuentas de cuadrilla).

## La Sala de situación (web, T23)

La Sala (`/panel`) crea órdenes desde el detalle de un incidente Validado de sumidero o
canal, lista las órdenes con filtros, muestra sus ejecuciones (punto GPS y foto) y cancela o
reasigna. Ver `frontend/docs/alerta-crucena.md`.
- Las pruebas del módulo de agua (cortes y reconexiones) siguen pasando sin cambios.
