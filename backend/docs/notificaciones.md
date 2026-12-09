# Notificaciones y retención de Alerta Cruceña (Etapa 8: PT-28, PT-29, PT-47)

Lugares guardados, dispositivos push, avisos por zona al validar un incidente, push a
validadores por cada reporte pendiente, push a la cuadrilla por cada orden asignada
(Etapa 7, ver `cuadrillas.md`) y el trabajo de retención de fotos a los 90 días.
Plan: Etapa 8, secciones 7.2, 8 y 14 de `docs/fair/PLAN_IMPLEMENTACION_FERIA.md`
(D18, D19, D21, D25; V16, V17, V21, V27).

## Tablas

Las tablas son de `ScriptDatabase/13_cuentas.sql` (ver `cuentas.md`).
`ScriptDatabase/15_Notificaciones.sql` (idempotente; `--migrate-database` lo ejecuta
después de `14_Incidentes.sql` y antes de `16_Idempotencia_Incidentes.sql` y
`17_Cuadrillas.sql`) solo agrega:

| Objeto | Para qué |
|---|---|
| `DispositivosPush.AvisosPendientes` (`BIT`, por defecto 0) | Aviso opcional de la persona validadora por cada reporte pendiente nuevo (PT-47). |
| `UX_NotificacionesEnviadas_TipoCuentaIncidente` (único, filtrado) | Una sola notificación por tipo, cuenta e incidente. |
| `IX_Incidentes_FotoVigente` (filtrado) | El trabajo de retención encuentra las fotos vencidas sin recorrer la tabla. |

`ScriptDatabase/20_Notificaciones_Outbox.sql` (T30, idempotente, después de
`19_Alerta_Lluvia.sql`) crea la bandeja durable `NotificacionesPendientes`; ver «Bandeja
durable de notificaciones» más abajo.

`SuscripcionesZona` no se usa para los avisos de incidentes: la zona se calcula con
`LugaresGuardados.CeldaH3`. Queda para las alertas de lluvia (Etapa 9). Al borrar un lugar
también se borran sus suscripciones.

## Lugares guardados (`/api/lugares`)

- `Geom` es `geometry` POINT en SRID 4326 (X = longitud, Y = latitud). `CeldaH3` es la
  celda H3 de resolución 9 del punto, calculada con `NativeH3Indexer` (h3o de
  `alerta-ffi`, las mismas celdas que el motor). La API nunca devuelve la celda.
- `recibirAvisos` es `true` si no se indica.
- Límite por cuenta: `Lugares__MaxPorCuenta` (10). Se verifica dentro de una transacción
  (`UPDLOCK, HOLDLOCK`), así dos altas a la vez no lo pasan.
- `PATCH /api/lugares/{id}` (T22) cambia `nombre` y/o `recibirAvisos` sin cambiar el id,
  el punto ni la celda. El nombre sigue las mismas reglas que en el alta. La ubicación no
  se cambia (para eso se borra el lugar y se guarda otro). Un lugar de otra cuenta
  responde 404, igual que uno que no existe. Con `recibirAvisos = false` el lugar deja de
  contar para los avisos por zona desde ese momento.

## Dispositivos push (`/api/push/dispositivos`)

- `TokenFcm` es único. Si el token ya existe, aunque sea de otra cuenta, pasa a la
  cuenta actual: queda activo, conserva su `id` y responde `200` (el alta nueva responde
  `201`). Así un teléfono que cambia de persona deja de recibir los avisos de la anterior.
- La API nunca devuelve el token.
- **Al cerrar sesión** el dispositivo deja de recibir avisos (aceptación de la Etapa 8),
  de una de dos formas:
  - `POST /api/auth/alerta/logout` con `{ "idDispositivo": "<id>" }` (ver `cuentas.md`):
    el dispositivo queda `Activo = 0` si es de la cuenta de la sesión que se cierra. Un id
    de otra cuenta se ignora sin decir nada (siempre 204);
  - o `DELETE /api/push/dispositivos/{id}` antes del logout: la fila se borra.
- Cuando FCM responde `UNREGISTERED` (o 404) a un envío, el dispositivo queda con
  `Activo = 0` (§14.2). Si la app lo registra otra vez, vuelve a quedar activo.
- **Decisión: el aviso de reportes pendientes es por dispositivo**
  (`avisosPendientes`), no por cuenta. Una persona validadora puede activarlo en el
  teléfono de guardia y no en el personal, y el dato desaparece con el dispositivo al
  cerrar sesión. Solo cuenta mientras la cuenta esté activa y tenga el rol `Validador`.
  Quitarle el rol corta los avisos sin tocar el dispositivo.

## Avisos por zona (PT-28, V17)

- **Disparador:** un incidente pasa a `Validado` o a `Derivado`.
- **Destinatarios:** las cuentas activas con al menos un lugar con `RecibirAvisos` cuya
  celda esté a `Notificaciones__AnillosH3` (k, 1; de 0 a 5) anillos H3 o menos de la
  celda del incidente.
- Nadie fuera de esa zona recibe el aviso de zona. Las transiciones a `Rechazado`,
  `Fusionado`, `Resuelto` o `Expirado` no envían aviso de zona (`IncidenteCerca`).
- **Deduplicación:** antes de enviar se reserva la fila (`Tipo`, `IdCuenta`,
  `IdIncidente`) en `NotificacionesEnviadas` con `Resultado = Pendiente`. Si ya existe,
  no se envía, aunque la cuenta tenga dos lugares en la zona o el incidente pase de
  `Validado` a `Derivado`. Una cuenta que guarda su lugar después de la validación recibe
  el aviso al derivarse el incidente.
- `Resultado` final: `Enviado` (al menos un dispositivo), `SinDispositivos`, `Fallido`
  o `NoConfigurado` (FCM sin configurar).
- **Copia** (voseo, D21):
  - título: «Aviso cerca de tu lugar guardado»;
  - cuerpo: «<Tipo> confirmado cerca de un lugar que guardaste. Mirá el mapa y, si podés,
    evitá la zona.»
- **Datos del mensaje:** `tipo = IncidenteCerca`, `idIncidente`, `idTipo`, `categoria`.
  No lleva coordenadas: junto con quien lo recibe, revelarían a FCM dónde queda su lugar
  guardado. Tampoco lleva descripción, cuenta ni código de seguimiento. La app ubica el
  incidente en el mapa público por su `id`.

### Vecindad H3 (`NativeH3Vecindad`)

`IH3Vecindad.Disk(cell, k)` es el disco de k anillos (`gridDisk`). La implementación
registrada es `NativeH3Vecindad`, que llama a `AlertaH3.GridDisk` (`alerta_h3_grid_disk` de
`alerta-ffi`, h3o): el mismo H3 que calcula las celdas de incidentes y lugares, así que
`k = 1` es exactamente la celda del incidente y sus 6 vecinas (7 celdas; 6 en un
pentágono). Un incidente guardado sin `CeldaH3` la toma de su punto (`NativeH3Indexer`). Una
celda inválida o un `k` fuera de 0..10 dan una zona vacía: no se avisa a nadie y no falla.

## Push a la cuenta reportante por cambio de estado (Etapa 8, T29)

- **Disparador:** un incidente cambia a `Validado`, `Rechazado`, `Fusionado`, `Derivado`
  o `Resuelto` (incluyendo la resolución desde una ejecución de cuadrilla `Resuelto` y la
  fusión del reporte absorbido). `Expirado` no envía aviso.
- **Destinatarios:** los dispositivos activos de la cuenta reportante
  (`Incidentes.IdCuentaReportante`), solo si la cuenta sigue activa y tiene al menos un
  dispositivo activo. Si la cuenta fue eliminada/anonimizada, está suspendida o no tiene
  dispositivos activos, no se envía nada ni se inserta fila en `NotificacionesEnviadas`.
- **Copia** (voseo, D21):
  - título: «Cambio de estado de tu reporte»;
  - cuerpo según el estado destino (sin coordenadas, descripción, cuenta ni código de
    seguimiento).
- **Datos del mensaje:** `tipo = CambioEstadoReporte`, `idIncidente` y `estado`.
- **Deduplicación y registro:** se registra en `NotificacionesEnviadas` con `Tipo` por
  estado destino (`ReporteValidado`, `ReporteRechazado`, `ReporteFusionado`,
  `ReporteDerivado`, `ReporteResuelto`), de modo que un mismo incidente puede avisar
  `Validado` → `Derivado` → `Resuelto` sin chocar con `UX_NotificacionesEnviadas_TipoCuentaIncidente`,
  mientras evita duplicados para el mismo estado. Los tokens inválidos se desactivan y la
  eliminación de cuenta borra estas filas igual que las demás.

## Push a validadores (PT-47, V27)

- **Disparador:** llega un reporte nuevo (`Pendiente`).
- **Destinatarios:** los dispositivos activos con `AvisosPendientes = 1` de cuentas
  activas con el rol `Validador`.
- El reporte no se publica hasta que alguien lo valida (D25).
- **Copia:**
  - título: «Nuevo reporte para revisar»;
  - cuerpo: «<Tipo>: revisalo en la bandeja de Alerta Cruceña.»;
  - prioridad Android `HIGH`.
- **Datos del mensaje:** `tipo = ReportePendiente` y `idIncidente`. Sin ubicación,
  descripción ni cuenta.
- Se deduplica igual que los avisos por zona (`Tipo = ReportePendiente`).

## Push a la cuadrilla por una orden asignada (Etapa 7)

- **Disparador:** se crea una orden de cuadrilla o se reasigna a otra cuenta
  (`POST /api/cuadrillas/ordenes`, `POST /api/cuadrillas/ordenes/{id}/reasignar`).
- **Destinatarios:** los dispositivos activos de la cuenta de cuadrilla asignada.
- **Copia:**
  - título: «Nueva orden de cuadrilla»;
  - cuerpo: «<Tipo>, prioridad <alta|media|baja>. Abrí Alerta Cruceña para ver el detalle y la ruta.»;
  - prioridad Android `HIGH`.
- **Datos del mensaje:** `tipo = OrdenAsignada`, `idOrden`, `idIncidente` y `prioridad`.
  Sin coordenadas ni descripción: la app lee la orden de `GET /api/cuadrillas/mis-ordenes`.
- Se deduplica igual que los demás avisos (`Tipo = OrdenAsignada`, cuenta e incidente):
  si una orden del mismo incidente vuelve a la misma cuenta, no se repite el push (el
  evento en tiempo real sí llega).
- Sin FCM configurado es un no-op con log (`NoConfigurado`), como los demás avisos.

## Cómo se engancha con los incidentes

`IncidenteService` llama a cada `IIncidenteObservador` registrado después de guardar un
reporte (`ReportadoAsync`) y después de cada transición guardada (`EstadoCambiadoAsync`).
Un observador que falla queda en el log y nunca hace fallar el reporte ni la transición.

`CuadrillaService` llama a cada `IOrdenCuadrillaObservador` después de crear o reasignar
una orden; `NotificacionObservador` implementa los dos ganchos.

`NotificacionObservador` solo guarda el aviso en la bandeja durable (`ColaNotificaciones`
→ `IBandejaNotificaciones`) y despierta al despachador, así FCM nunca demora una validación.
La alerta de lluvia (`AlertaLluviaService`) usa la misma bandeja.

## Bandeja durable de notificaciones (T30)

Cada aviso (reporte pendiente, aviso por zona, cambio de estado del reporte, orden de
cuadrilla y alerta de lluvia) se guarda en `dbo.NotificacionesPendientes`
(`ScriptDatabase/20_Notificaciones_Outbox.sql`) **antes** de enviarse, así sobrevive a un
reinicio de la API.

- **Qué guarda (`Datos`, JSON):** solo referencias: el id del incidente y, para el aviso a
  la cuenta reportante, el estado al que llegó; el id de la orden; el nivel, los milímetros
  y las celdas H3 de la alerta. Nunca una cuenta, un token, una descripción ni coordenadas
  (§14.1). Al enviar, el despachador lee el incidente, su tipo y la orden como están en ese
  momento: una cuenta eliminada entre medio no recibe nada. Si el incidente o la orden ya no
  existen, la fila queda `Descartado`.
- **Despachador (`NotificacionHostedService`):** se despierta al guardar un aviso o cada
  `Notificaciones__Outbox__IntervaloSegundos` (15). Toma las filas vencidas de a 20 con un
  bloqueo de 10 minutos (`ProximoIntento`, `UPDLOCK, READPAST`): dos instancias nunca toman
  la misma, y si la API se detiene mientras envía, la fila se retoma al vencer el bloqueo.
- **Resultado de la fila (`Estado`):**
  - `Completado`: enviado, o nadie a quien avisar;
  - `NoConfigurado`: FCM sin configurar; se procesa una vez (las filas de
    `NotificacionesEnviadas` quedan `NoConfigurado`) y no se reintenta;
  - reintento: si alguna cuenta quedó `Fallido` por un error transitorio de un dispositivo
    (no por un token inválido) o si falla el almacenamiento, la fila vuelve a `Pendiente`
    con `ProximoIntento` = ahora + `Notificaciones__Outbox__RetrasoBaseSegundos` (30) ×
    2^(intento − 1), como mucho 1 h, y `UltimoError` con el tipo del error (nunca su texto);
  - `Fallido`: después de `Notificaciones__Outbox__MaxIntentos` (8) intentos; no se toma más;
  - las filas terminadas se borran a los `Notificaciones__Outbox__DiasConservacion` (7) días.
- **Deduplicación:** se mantiene la de `NotificacionesEnviadas`. Un reintento solo vuelve a
  reclamar las filas de esa clave con `Resultado = Fallido` (vuelven a `Pendiente`, con el
  mismo id); `Enviado`, `SinDispositivos`, `NoConfigurado` y `Pendiente` nunca se envían de
  nuevo. Una fila `Pendiente` es un envío que pudo haber salido antes de un corte: no se
  repite (a lo sumo una vez por cuenta).
- **Tokens inválidos:** se siguen desactivando en el momento (`UNREGISTERED`); no provocan
  reintento.
- **Límite conocido:** el aviso se guarda después de guardar el cambio del incidente, no en
  la misma transacción. Si SQL Server falla justo entre las dos escrituras, el cambio queda y
  ese aviso se pierde (queda en el log `Notificaciones: no se pudo guardar el aviso …`).

## FCM HTTP v1 (`FcmHttpV1Sender`, detrás de `IPushSender`)

- Hace un `POST https://fcm.googleapis.com/v1/projects/{Fcm__ProjectId}/messages:send`
  por token (la v1 no tiene multicast).
- **Credencial:** el JSON de la cuenta de servicio se lee de un **archivo**
  (`Fcm__CredentialsFile`, montado como secreto), nunca de una variable con el contenido.
  - Se firma un JWT RS256 (`iss = client_email`, `scope =
    https://www.googleapis.com/auth/firebase.messaging`, `aud = token_uri` https, 1 h) y
    se canjea por un token de acceso.
  - El token se guarda en memoria hasta 5 minutos antes de vencer. Un `401` de FCM lo
    renueva y reintenta.
- **Lotes:** de `Fcm__TamanoLote` (500) tokens, con hasta `Fcm__MaxParalelo` (10)
  solicitudes a la vez, cada una con `Fcm__TimeoutSegundos` (10).
- **Reintentos:**
  - `429`, `5xx`, tiempo agotado y errores de red se reintentan `Fcm__Reintentos` (2)
    veces con espera exponencial desde `Fcm__RetrasoBaseMilisegundos` (1000), o el
    `Retry-After` (máximo 30 s);
  - otro `4xx` falla sin reintentar;
  - `UNREGISTERED` da de baja el dispositivo.
- **Sin configuración** (falta `Fcm__CredentialsFile` o `Fcm__ProjectId`): no envía
  nada, lo avisa una vez en el log y registra `NoConfigurado`. El proyecto de Firebase
  todavía no existe (T3, a cargo de una persona). Si falta el archivo o es inválido, los
  envíos quedan `Fallido` y el log dice el tipo de error (nunca el contenido).
- Nunca registra en el log tokens, la credencial ni el texto de los mensajes.

## Retención de fotos (PT-29, V16)

`RetencionFotosHostedService` ejecuta `RetencionFotosService` cada
`Retencion__IntervaloSegundos` (3600). La primera pasada corre un intervalo después del
arranque. Cada pasada:

- busca las fotos con `FechaReporte` de **más de 90 días** (`RetencionOptions.DiasFotos`,
  fijo por D19), de a `Retencion__LoteMaximo` (200), hasta terminar;
- borra el archivo del almacenamiento privado (`Incidentes__FotosPath`). Un archivo que
  ya no existe no es error;
- después marca `FotoEliminadaEn` (solo si sigue NULL) y no toca ninguna otra columna:
  el incidente se conserva y sigue vinculado a su cuenta (D19). Desde ahí
  `GET /api/incidentes/{id}/foto` responde 404 «El incidente no tiene foto.» y
  `tieneFoto` es `false`;
- si una foto falla (por ejemplo, sin permiso para borrarla), queda en el log y se
  reintenta en la próxima pasada. Las demás siguen.

El trabajo es idempotente y registra en el log cuántas fotos borró. Cada tipo de foto es
una `IFuenteFotosVencidas`: `FotosDeIncidentes` (por `FechaReporte`) y
`FotosDeEjecuciones` (Etapa 7, registrada por `AddAlertaCuadrillas`): las fotos de
ejecuciones de cuadrilla con `FechaRecepcion` de más de 90 días se borran del mismo
almacenamiento y se marca `EjecucionesCuadrilla.FotoEliminadaEn`; la ejecución queda.
Desde ahí `GET /api/cuadrillas/ejecuciones/{id}/foto` responde 404 «La ejecución no
tiene foto.».

## Eliminación de cuenta (D19, V21)

`SqlDatosDeCuenta` (registrado por `AddAlertaCuentas`, T10) borra, en una sola
transacción, las filas de la cuenta en `SuscripcionesZona`, `LugaresGuardados`,
`DispositivosPush` (con o sin `AvisosPendientes`) y `NotificacionesEnviadas`. Esta etapa
no agrega otro paso: las tablas son las mismas. Los incidentes quedan anónimos por el
paso `IncidentesDeCuenta` (ver `incidentes.md`). Hay una prueba de SQL en CI.

## Endpoints

| Método y ruta | Acceso | Respuestas |
|---|---|---|
| `GET /api/lugares` | Cuenta (`AlertaCuenta`) | `{ items: [{ id, nombre, lat, lon, recibirAvisos, fechaAlta }], maximo }`, del más antiguo al más nuevo. |
| `POST /api/lugares` | Cuenta; límite `por-cuenta` | `{ nombre, lat, lon, recibirAvisos? }` → 201 `{ id, nombre, lat, lon, recibirAvisos, fechaAlta }`; 400 «Poné un nombre para el lugar (hasta 100 caracteres).», «Indicá la ubicación del lugar con lat y lon.»; 409 «Ya guardaste N lugares, el máximo. Borrá uno para guardar otro.» |
| `PATCH /api/lugares/{id}` | Cuenta; límite `por-cuenta` | `{ nombre?, recibirAvisos? }` → 200 `{ id, nombre, lat, lon, recibirAvisos, fechaAlta }` (mismo id); 400 «Poné un nombre para el lugar (hasta 100 caracteres).», «Indicá el nombre o recibirAvisos para cambiar.», «La ubicación de un lugar no se cambia: borralo y guardá uno nuevo.» (si viene `lat` o `lon`); 404 «El lugar no existe.» (también si es de otra cuenta). |
| `DELETE /api/lugares/{id}` | Cuenta | 204; 404 «El lugar no existe.» (también si es de otra cuenta). |
| `POST /api/push/dispositivos` | Cuenta; límite `por-cuenta` | `{ token, plataforma? (Android \| Web; Android por defecto), avisosPendientes? }` → 201 alta o 200 token ya conocido: `{ id, plataforma, activo, avisosPendientes, fechaRegistro }`; 400 «Falta el token de notificaciones del dispositivo.», «El token de notificaciones no es válido.» (más de 512 caracteres), «Plataforma no válida. Usá Android o Web.» |
| `DELETE /api/push/dispositivos/{id}` | Cuenta | 204; 404 «El dispositivo no existe.» (también si es de otra cuenta). |

Sin sesión de Alerta: 401. Si falla el almacenamiento: 503 «Las notificaciones no están
disponibles. Volvé a intentar en unos minutos.»

## Configuración en producción (solo nombres)

- FCM (sin ellas, avisos en no-op con log):
  - `Fcm__CredentialsFile`: ruta del archivo JSON de la cuenta de servicio, montado como
    secreto;
  - `Fcm__ProjectId`.
- FCM, opcionales: `Fcm__TimeoutSegundos` (10), `Fcm__Reintentos` (2),
  `Fcm__MaxParalelo` (10), `Fcm__TamanoLote` (500), `Fcm__RetrasoBaseMilisegundos` (1000).
- Lugares y avisos, opcionales: `Lugares__MaxPorCuenta` (10), `Notificaciones__AnillosH3`
  (1), `Notificaciones__LoteCuentas` (500).
- Bandeja durable (T30), opcionales: `Notificaciones__Outbox__MaxIntentos` (8; 1 a 50),
  `Notificaciones__Outbox__RetrasoBaseSegundos` (30; 1 a 3600),
  `Notificaciones__Outbox__IntervaloSegundos` (15; 1 a 3600),
  `Notificaciones__Outbox__DiasConservacion` (7; 1 a 365).
- Retención, opcionales: `Retencion__IntervaloSegundos` (3600), `Retencion__LoteMaximo`
  (200).
- Son valores de partida configurables, no cifras medidas.

## Pruebas

- **Sin SQL Server:**
  - `LugarDispositivoEndpointTests` y `LugarPatchTests` (`PATCH /api/lugares/{id}`);
  - `NotificacionZonaTests` (V17, V27, deduplicación, tokens dados de baja, aislamiento
    de fallas, no-op sin configuración);
  - `FcmSenderTests` (OAuth con una clave generada en la prueba, lotes, tiempo agotado,
    reintentos, `UNREGISTERED`, con un `HttpMessageHandler` falso);
  - `RetencionFotosTests` (V16) y, para las fotos de ejecuciones y el push de orden
    asignada, `CuadrillaEjecucionTests` y `CuadrillaOrdenTests`;
  - `VecindadH3Tests` y `NotificacionZonaH3Tests` (`NativeH3Vecindad`: `k = 1` avisa a la
    celda del incidente y sus 6 vecinas y no a un lugar a 2 anillos);
  - `LogoutDispositivoTests` (logout con `idDispositivo`);
  - `NotificacionOutboxTests` (T30: el aviso se guarda antes de enviarse, una fila tomada por
    un proceso detenido se envía al vencer el bloqueo, reintento con espera exponencial,
    máximo de intentos, reintento solo de las cuentas fallidas, token inválido sin reintento,
    `NoConfigurado`, falla de almacenamiento y borrado de filas terminadas) con
    `InMemoryBandejaNotificaciones`;
  - `NotificacionesScriptTests` y `NotificacionesOutboxScriptTests`.
- **Con SQL Server en contenedor (solo CI):** `SqlBandejaNotificacionesTests` (bandeja:
  bloqueo, reintento, fin y borrado; JSON inválido rechazado; nuevo reclamo de una fila
  `Fallido`), `SqlNotificacionRepositoryTests`
  (repositorios, deduplicación, fotos vencidas y `SqlDatosDeCuenta`, V21) y
  `SqlCuadrillaRepositoryTests` (`SqlLugarRepository.ActualizarAsync`).
