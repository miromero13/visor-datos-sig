# Incidentes de Alerta Cruceña (Etapa 5: PT-18 a PT-20, PT-41, PT-42, PT-51)

Reporte ciudadano, validación humana, derivación, restricciones de ruteo, tiempo real
y mapa público. Plan: secciones 3.1, 5.1 (principios 7 y 8), Etapa 5, 7.3, 8 y 14 de
`docs/fair/PLAN_IMPLEMENTACION_FERIA.md`.

## Tablas (`ScriptDatabase/14_Incidentes.sql`)

Idempotente; `--migrate-database` lo ejecuta después de `13_cuentas.sql` y antes de `15_Notificaciones.sql` (ver `notificaciones.md`) y `16_Idempotencia_Incidentes.sql`.

| Tabla | Notas |
|---|---|
| `TiposIncidente` | Los 15 tipos de la sección 3.1, sembrados solo si faltan (por `IdTipo`): una nueva ejecución nunca pisa lo que ajustó una administradora. `VigenciaPorDefectoHoras` = las propuestas de la sección 3.1 (D31, D41). "Hasta resolver o 24 h" = `VigenciaHastaResolver = 1` y 24 h. `FactorPenalizacion` (milésimas, ≥ 1000) y `RadioPenalizacionM` solo valen para `Penalizacion` y **quedan NULL**: el plan no fija cifras y no se inventan. `MuestraAvisoSeguridad = 1` en la categoría Riesgo. |
| `EntidadesResponsables` | **Vacía**. `Verificado = 0` hasta confirmar con una fuente oficial (P12); `CK_EntidadesResponsables_Verificado` exige `FuenteVerificacion` para marcarla verificada. |
| `Incidentes` | Sin datos de demostración. `Geom` POINT SRID 4326; `CeldaH3` resolución 9 (`BIGINT`); `FotoClave` = nombre del archivo privado; `CodigoSeguimiento` único (`AC-XXXXX-XXXXX`, base 32 de Crockford). Restricciones: un `Fusionado` siempre tiene `IdIncidenteFusion`, un `Derivado` siempre tiene `IdEntidadDerivada`. Además de las columnas de §7.3 guarda `FechaCierre` (resuelto, expirado, rechazado o fusionado). |
| `AnegamientosHistoricos` | Vacía; la llenan fuentes verificadas (E9.3). |
| `IncidentesIdempotencia` (`ScriptDatabase/16_Idempotencia_Incidentes.sql`) | La `Idempotency-Key` de cada reporte: PK `(IdCuenta, Clave)` (única por cuenta, comparación exacta `Latin1_General_BIN2`), `HashSolicitud` (SHA-256 del reporte), `IdIncidente`, `FechaRegistro`. Se borra al eliminar la cuenta y al vencer (ver abajo). |

También agrega `FK_RestriccionesTramo_Incidente` (pendiente desde `12_Ruteo.sql`) y
`FK_NotificacionesEnviadas_Incidente` (pendiente desde `13_cuentas.sql`).

`ScriptDatabase/25_Prioridad_Tipos_Incidente.sql` agrega `TiposIncidente.Prioridad` (`INT NULL`, ≥ 1).
La primera ejecución deja `CalleBloqueada` y `CanalDesbordado` en 1 y los demás tipos en `NULL` (Sala, D8–D9).
No crea tipos ni reportes; repetir el script conserva las prioridades cambiadas o borradas en Administración.

`ScriptDatabase/29_Tipos_Generan_Orden.sql` (T74, S34) agrega `TiposIncidente.GeneraOrdenCuadrilla` (`BIT NOT NULL`,
por defecto 0): el interruptor «Genera orden de cuadrilla». La primera ejecución lo enciende en `SumideroTapado`,
`CanalDesbordado`, `CalleAnegada` y `CalleBloqueada`; repetir el script conserva los cambios de Administración. Ver
`backend/docs/cuadrillas.md`.

## Máquina de estados

```
Pendiente → Validado | Rechazado | Fusionado
Validado  → Derivado | Resuelto | Expirado
Derivado  → Derivado (evidencia nueva) | Resuelto | Expirado
Resuelto, Expirado, Rechazado, Fusionado: finales
```

`MaquinaEstadosIncidente` es la única fuente de las transiciones. Cualquier otra
responde **409** con «No se puede <acción> un incidente en estado <estado>.» y no
cambia nada. Cada transición se guarda solo si el estado sigue siendo el leído
(`UPDATE … WHERE Estado = @esperado`); si otra persona lo cambió antes: 409 «El
incidente cambió mientras lo revisabas. Actualizá la bandeja y volvé a intentar.»

## Reglas

- **Validar** confirma el tipo (`idTipo` opcional para corregirlo) y la vigencia:
  - sin indicar nada, `VigenteHasta = ahora + VigenciaPorDefectoHoras` del tipo (D31, V25);
  - `vigenciaHoras` (más de 0 y hasta 8760) o `vigenteHasta` (en el futuro) la ajustan;
  - `hastaResolver: true` (sin fin) solo en tipos con `VigenciaHastaResolver`
    (calle bloqueada, árbol caído, cable caído).
  - Solo se acepta una de las tres.
- Restricciones: **solo si `RestriccionRuteo` no es `Ninguna`** (D29, V22) y siempre por
  `RestriccionService` (desde ahora, hasta `VigenteHasta`, con `IdIncidente`):
  - `Bloqueo`: el tramo donde se ajusta el punto en el grafo vigente
    (`Incidentes__MaxAjusteMetros`, 50 m);
  - `Penalizacion`: todos los tramos a `RadioPenalizacionM` o menos del punto, medidos
    en UTM 20S, con `FactorPenalizacion` (D39). La penalización nunca produce `SinRuta`
    (V32). Sin factor o radio configurados la validación responde 409 y pide que una
    administradora los configure;
  - `tramos: [IdTramo, …]` reemplaza la sugerencia (el validador confirma la
    asociación). Un tramo que no está en el grafo cargado: 400 y no se crea nada;
  - sin grafo cargado: 503 (los tipos `Ninguna` validan igual).
- **Tipo de restricción elegido** (S30 C1, plan de la Sala 2a): `tipoRestriccion` opcional
  (`Bloqueo` o `Penalizacion`, sin distinguir mayúsculas). **Sin el campo todo sigue como
  arriba.** Con el campo la restricción es la elegida aunque el tipo diga otra cosa (también
  en un tipo `Ninguna`):
  - `Penalizacion` usa el `FactorPenalizacion` del tipo y, si el tipo no tiene, **3000**
    milésimas (×3). Sin `tramos`, cubre el `RadioPenalizacionM` del tipo o, si el tipo no
    tiene radio, el tramo donde se ajusta el punto (como un bloqueo). No responde 409 por
    falta de factor o radio;
  - `Bloqueo` (sin factor): `tramos` o el tramo donde se ajusta el punto;
  - otro valor: 400 «tipoRestriccion debe ser Bloqueo o Penalizacion.» y no cambia nada; sin
    grafo: 503.
- **Derivar** (`idEntidad`, entidad existente y activa): estado Derivado, sin correo ni
  integración (D27, D28). No cambia las restricciones.
- **Fusionar** (`idIncidenteDestino`): el reporte pendiente pasa a Fusionado. El destino
  (Pendiente, Validado o Derivado) registra `UltimaEvidenciaEn`; si está Validado o
  Derivado su vigencia vuelve a empezar desde ahora con la del tipo y sus restricciones
  se renuevan hasta la nueva fecha (V24). Sin evidencia nueva, vence.
- **Resolver** (Validado o Derivado) y **expirar** levantan todas las restricciones del
  incidente (`Activa = 0`).
- Una ejecución de cuadrilla `Resuelto` (Etapa 7) aplica la misma transición Resolver y
  levanta las restricciones en la misma transacción que guarda la ejecución; se audita
  como `AlertaIncidenteResuelto` (con `orden:<id>`) y emite los mismos eventos y el mismo
  `IIncidenteObservador` (ver `cuadrillas.md`).
- **Expiración automática** (`IncidenteExpiracionHostedService`): cada
  `Incidentes__IntervaloExpiracionSegundos` (60) pasa a Expirado todo Validado o
  Derivado con `VigenteHasta ≤ ahora` y levanta sus restricciones (V3, V4). Mientras
  tanto el ruteo ya ignora la restricción vencida (`Hasta`).
- **Fotos** (PT-19): JPEG, PNG o WebP reconocidos por su estructura, máximo 20 MB,
  reescritos sin EXIF/GPS, XMP ni comentarios (`EvidenceImage`, S2). Se guardan en
  `Incidentes__FotosPath` (por defecto `{ContentRoot}/uploads/incidentes`, dentro del
  volumen de `/app/uploads`), modo 0640, nunca servidas como estáticos; con
  `Almacenamiento__Proveedor=S3` van a un bucket privado (ver `almacenamiento.md`). El trabajo de
  retención (PT-29, Etapa 8, ver `notificaciones.md`) borra el archivo a los 90 días y
  marca `FotoEliminadaEn`; el incidente y su cuenta se conservan (D19, V16).
- **Eliminación de cuenta** (D19, V21): el paso `IncidentesDeCuenta`
  (`ICuentaDatosEliminables`) pone `IdCuentaReportante = NULL` y `CuentaDesvinculadaEn`;
  los incidentes se conservan, anónimos.
- **Re-validar restricciones sin re-mapear** (L22, L25-7): una persona validadora pasa la
  restricción a tramos de la instantánea cargada (`remapear`) o la da de baja (`expirar`).
  La nueva conserva tipo, factor, `Hasta` e incidente y empieza ahora (o en su `Desde`, si
  todavía no empezó); la vieja queda `Activa = 0`. Desde ahí ya no aparece en
  `GET /api/restricciones/sin-remapear` ni en `restriccionesSinRemapear`. Si dos personas la
  re-validan a la vez, solo vale la primera: la otra recibe 404 y sus tramos nuevos se dan de
  baja.
- **Privacidad** (§14.1): ninguna respuesta del equipo ni del mapa público incluye la
  cuenta que reportó. El mapa público tampoco muestra foto, descripción ni código de
  seguimiento.

## Endpoints

| Método y ruta | Acceso | Respuestas |
|---|---|---|
| `POST /api/incidentes` | Cuenta (`AlertaCuenta`), límite `incidentes` por cuenta | `multipart/form-data` con `idTipo`, `lat`, `lon`, `descripcion?` (hasta 500), `foto?`; o JSON sin foto. Cabecera opcional `Idempotency-Key` (ver abajo). 201 `{ id, codigoSeguimiento, estado: "Pendiente", idTipo, tipo, categoria, fechaReporte, tieneFoto }`; 200 con el mismo cuerpo y `Idempotent-Replayed: true` si es un reintento; 400 «Idempotency-Key debe tener de 1 a 100 caracteres visibles, sin espacios.»; 422 «Esta clave de idempotencia ya se usó con otro reporte. Generá una clave nueva para un reporte nuevo.»; 400 «Elegí un tipo de incidente del catálogo.», «Indicá la ubicación del incidente con lat y lon.», «La descripción puede tener hasta 500 caracteres.», «La foto debe ser una imagen JPEG, PNG o WebP.», «La foto supera el tamaño máximo de 20 MB.»; 401 sin sesión de Alerta; 429 límite. |
| `GET /api/incidentes/mios` | Cuenta | `{ items: [...] }` solo los propios, más nuevos primero. |
| `GET /api/public/incidentes?bbox=&categoria=` | Anónimo; límite por IP `RateLimits__Publico__*` (T30) | GeoJSON `FeatureCollection` con los **Validado o Derivado** vigentes (máximo `Incidentes__MaxPublicos`). `properties`: `idTipo, tipo, categoria, estado, fechaValidacion, vigenteHasta, derivadoA` (`{ nombre, etiqueta: "Derivado a <entidad>", canalOficialUrl, canalOficialTexto, verificado }` o null). `bbox` = `minLon,minLat,maxLon,maxLat`. 400 si `bbox` o `categoria` no son válidos. |
| `GET /api/public/tipos-incidente` | Anónimo; límite por IP `RateLimits__Publico__*` (T30) | `{ categorias: [{ categoria, nombre, tipos: [{ idTipo, codigo, nombre, restriccionRuteo, vigenciaPorDefectoHoras, vigenciaHastaResolver, muestraAvisoSeguridad, generaOrdenCuadrilla }] }], avisoSeguridad: { texto, numerosEmergencia: [], numerosVerificados: false } }`. Los números de emergencia se publican solo verificados (P13). `generaOrdenCuadrilla` (T74) dice si un incidente validado del tipo genera órdenes de cuadrilla; la Sala lo usa para ofrecer «Crear orden de cuadrilla». |
| `GET /api/incidentes?estado=&categoria=&idTipo=&bbox=&page=&pageSize=&orden=prioridad` | Validador, Cuadrilla o Administrador (`AlertaEquipo`) | Bandeja; `estado` separado por comas (por defecto `Pendiente`), `pageSize` hasta 200. `{ items, total, page, pageSize, restriccionesSinRemapear }`. Cada ítem agrega `barrio` (T64): el lugar OSM más cercano al punto del reporte, a 1500 m o menos, de la instantánea del grafo cargado (`null` sin grafo, sin carga de barrios para esa instantánea, fuera de rango o si la lectura falla); se lee en una sola consulta por página. Sin `orden`, más nuevos primero como antes. `orden=prioridad` solo admite `Pendiente` (explícito o por defecto): prioridad ascendente, tipos sin prioridad al final, y dentro de cada prioridad (incluido `null`), fecha de reporte ascendente e ID ascendente como desempate. El orden se aplica antes de paginar. Un `orden` distinto o combinado con otros estados devuelve 400. |
| `GET /api/incidentes/{id}` | Equipo | `{ incidente, tramosSugeridos, tramosSugeridosGeometria, sugerenciaFusion, restricciones, tipoRestriccionSugerido, factorPenalizacion, calle, barrio }`. `tramosSugeridos` = ids (como antes); `tramosSugeridosGeometria` = GeoJSON `FeatureCollection` de esos tramos en el grafo cargado (vacía sin grafo o si no hay sugerencia). Cada `Feature` mantiene `id`, `geometry` y `properties.idTramo` y agrega `nombre`, `clase`, `longitudM`, `indiceSusceptibilidad` y `nivelSusceptibilidad` en `properties` (nullable, misma instantánea que la geometría; ver `ruteo.md`). Si el grafo cambia repetidamente durante el cálculo de las sugerencias, responde 503 y se puede reintentar. `tipoRestriccionSugerido` = `"Bloqueo"` o `"Penalizacion"` según el tipo, `null` si el tipo no afecta el ruteo; `factorPenalizacion` = factor en milésimas que usaría una `Penalizacion` elegida (el del tipo o 3000) (S30 C1). `calle` (T64) = `nombre` del tramo sugerido más cercano al punto del reporte (UTM 20S; empate: menor id), `null` si ese tramo no tiene nombre (no se toma otro), si no hay sugeridos o sin metadatos. `barrio` (T64) = lugar OSM `place=suburb/neighbourhood/quarter` más cercano al punto, a 1500 m o menos, de la misma instantánea que el grafo de las sugerencias (o el cargado); `null` sin grafo, sin carga para esa instantánea, fuera de rango o si la lectura falla (ver `ruteo.md`, «Barrio de un tramo»). Los demás campos y el ítem `incidente` no cambian. |
| `GET /api/incidentes/duplicados` | Validador o Administrador (`AlertaValidador`) | S30 C3: `{ items: [{ a, b, distanciaM, minutosDiferencia }] }`. Pares de reportes **pendientes** del **mismo tipo** a 400 m o menos y con 60 min o menos de diferencia: la misma regla de `sugerenciaFusion` (`ReglaDuplicados`), con 400 m y 60 min fijos en lugar de `Incidentes__FusionDistanciaMetros` y `Incidentes__FusionVentanaMinutos`. `a` es el reporte más nuevo (el que se fusionaría) y `b` el anterior, con la forma de un ítem de la bandeja; `distanciaM` (círculo máximo, redondeada a 0,1 m) y `minutosDiferencia` (0,1 min). Ordenados por el reporte `a` más nuevo y luego por distancia. Compara los 1000 pendientes más recientes. |
| `GET /api/incidentes/{id}/foto` | Equipo (nunca un ciudadano: 403; sin sesión: 401) | La foto sin metadatos, `nosniff`, `private, no-store`; 404 «El incidente no tiene foto.» |
| `POST /api/incidentes/{id}/validar` | Validador o Administrador (`AlertaValidador`) | `{ idTipo?, vigenciaHoras? \| vigenteHasta? \| hastaResolver?, tramos?, tipoRestriccion? }` → 200 `{ incidente, restricciones }`; 400; 404; 409; 503. `tipoRestriccion` (`Bloqueo` o `Penalizacion`, S30 C1): ver «Reglas». |
| `POST /api/incidentes/{id}/derivar` | Validador o Administrador | `{ idEntidad }`; 400 «La entidad no existe o no está activa.» |
| `POST /api/incidentes/{id}/rechazar` | Validador o Administrador | `{ motivo? }` (queda en el log de auditoría). |
| `POST /api/incidentes/{id}/fusionar` | Validador o Administrador | `{ idIncidenteDestino }`. |
| `POST /api/incidentes/{id}/resolver` | Equipo (cuadrilla o validador, plan Etapa 5) | Levanta las restricciones. |
| `POST /api/restricciones/{id}/revalidar` | Validador o Administrador (`AlertaValidador`) | `{ "accion": "remapear", "tramos": [IdTramo, …] }` o `{ "accion": "expirar" }` → 200 `{ restriccion, nuevas: [...] }` (`restriccion` = la vieja, ya inactiva; `nuevas` vacía al expirar). 400 «Indicá la acción: remapear (con los tramos nuevos) o expirar.», «Indicá los tramos de la red vigente a los que pasa la restricción.», «Para expirar no indiques tramos.», «Indicá hasta N tramos.» (`Ruteo__MaxTramosPorConsulta`), «El tramo <id> no existe en el grafo vigente.»; 404 «La restricción no existe o ya no está pendiente de re-validar.» (también si es de la instantánea cargada o ya terminó); 503 sin grafo. Log `AlertaRestriccionRevalidada` (`restriccion`, `accion`, `incidente`, `tramos`, cuenta que actuó); eventos `RestriccionActivada` (si hay nuevas) y `RestriccionLevantada`. |
| `GET /api/restricciones/sin-remapear` | Equipo | Restricciones activas y no vencidas de otra instantánea que la recarga no pudo re-mapear (L22; el ruteo no las aplica), con su incidente: `{ idInstantanea, restricciones: [{ idRestriccion, idTramo, idInstantanea, tipo, factor, desde, hasta, incidente }] }`. 503 sin grafo. |
| `GET /api/entidades/activas` | Validador o Administrador (`AlertaValidador`) | `{ items: [{ idEntidad, nombre, canalOficialUrl, canalOficialTexto, verificado }] }`: solo las activas, para elegir a quién derivar. Sin `fuenteVerificacion` ni `activa`. 403 para cuadrilla y ciudadanos. |
| `GET /api/admin/entidades` · `POST /api/admin/entidades` · `PUT /api/admin/entidades/{id}` | Administrador | `{ nombre, canalOficialUrl?, canalOficialTexto?, verificado?, fuenteVerificacion?, activa? }`. URL solo `https://` o `http://`; verificada solo con fuente. Log `AlertaEntidadCreada` / `AlertaEntidadActualizada`. |
| `GET /api/admin/tipos-incidente` | Administrador | `{ items: [{ idTipo, codigo, categoria, nombre, restriccionRuteo, factorPenalizacion, radioPenalizacionM, vigenciaPorDefectoHoras, vigenciaHastaResolver, muestraAvisoSeguridad, prioridad, generaOrdenCuadrilla }] }`, los 15 tipos por `idTipo`, leídos de `dbo.TiposIncidente` en cada pedido (lo último guardado; factor y radio `null` hasta que se cargan). |
| `GET /api/admin/metricas` | Administrador | Métricas operativas (D37, D41; abajo). |
| `PUT /api/admin/tipos-incidente/{id}` | Administrador | `{ factorPenalizacion?, radioPenalizacionM?, vigenciaPorDefectoHoras?, prioridad?, generaOrdenCuadrilla? }` → 200 con el tipo actualizado, incluidos `prioridad` y `generaOrdenCuadrilla`. Omitir `generaOrdenCuadrilla` conserva el interruptor; `true` o `false` lo cambian (T74); cualquier otro valor, incluido `null`, devuelve 400 «Indicá generaOrdenCuadrilla con true o false.» sin aplicar ningún campo. Repetir el mismo valor sin cambiar otros no escribe ni registra otra actualización; un cambio agrega `;generaOrden:true` o `;generaOrden:false` al registro. Factor y radio solo en tipos `Penalizacion`; `null` conserva factor, radio o vigencia. Omitir `prioridad` la conserva; `null` la borra; un entero JSON de 1 a 2147483647 la establece (1 es la más urgente). La prioridad inválida devuelve 400 sin aplicar ningún campo. Repetir una prioridad sin cambiar otros valores no escribe ni registra otra actualización; los cambios se registran en `AlertaTipoIncidenteActualizado`. |

### `Idempotency-Key` en `POST /api/incidentes`

La app Android guarda los reportes sin conexión y los reintenta con la misma clave.

- **Clave:** de 1 a 100 caracteres ASCII visibles, sin espacios (la app manda un UUID). Una
  clave inválida: 400 y no se crea nada. Sin cabecera, todo sigue como antes: cada `POST`
  crea un incidente.
- **Alcance:** única por cuenta. La misma clave de otra cuenta es independiente.
- **Contenido del reporte:** SHA-256 de `idTipo`, `lat`, `lon`, `descripcion` y el SHA-256
  de los bytes de la foto subida (o ninguna). Da igual si llega como multipart o JSON.
- **Reintento** (misma cuenta, clave y contenido, dentro de `Incidentes__IdempotenciaDias`):
  - responde **200** con `Idempotent-Replayed: true`;
  - el cuerpo tiene la misma forma que el 201: `{ data: { id, codigoSeguimiento, estado,
    idTipo, tipo, categoria, fechaReporte, tieneFoto }, meta: {} }`, del incidente
    **original** y con su estado **actual** (por ejemplo `Validado` si ya lo validaron);
  - no crea incidente, no guarda la foto, no escribe en el log de auditoría, no avisa al
    hub ni a los validadores.
- **Misma clave con otro contenido:** 422 y no se crea nada.
- **Validación y límites:** el reintento se valida igual que un reporte nuevo (400) y cuenta
  para el límite `incidentes` (429).
- **Concurrencia:** el incidente y su clave se insertan en una sola transacción que lee la
  clave con `UPDLOCK, HOLDLOCK`. Si llegan dos solicitudes con la misma clave a la vez, se
  crea un solo incidente y la otra responde como reintento (su foto se borra).
- **Retención:** la clave se recuerda `Incidentes__IdempotenciaDias` días (7 por defecto;
  de 7 a 365). Después, la misma clave crea un incidente nuevo. El trabajo de expiración
  (`IncidenteExpiracionHostedService`) borra las vencidas en cada pasada. Al eliminar la
  cuenta se borran sus claves.

Transiciones, reportes y cambios de catálogo quedan en el log de auditoría
(`AlertaIncidenteReportado`, `AlertaIncidenteValidado`, `AlertaIncidenteDerivado`,
`AlertaIncidenteRechazado`, `AlertaIncidenteFusionado`, `AlertaIncidenteResuelto`,
`AlertaIncidenteExpirado`), con la cuenta del equipo que actuó.

## Gancho para otros módulos (`IIncidenteObservador`)

Después de guardar un reporte y después de cada transición guardada, `IncidenteService`
llama a cada `IIncidenteObservador` registrado (Etapa 8: avisos por zona y push a
validadores, ver `notificaciones.md`). Un observador que falla queda en el log y nunca hace
fallar el reporte ni la transición.

## Tiempo real: `/hubs/operacion` (SignalR)

Cada publicación del hub también se guarda en `dbo.EventosOperacion` (S30 C5, script 23) en el
mismo punto donde se publica (`SignalROperacionEventos`), con el mismo JSON, su audiencia y,
si va a una sola cuenta, esa cuenta. Si guardar falla se registra en el log y ni la acción ni
el envío fallan. Las posiciones GPS de cuadrillas (`PosicionCuadrillaActualizada`) no se
guardan. Lectura y retención: `sala.md`.

- Esquema `Alerta`, política `AlertaEquipo`: un ciudadano recibe 403 y nunca se entera
  de los reportes pendientes de nadie (D25). En WebSocket la sesión va en
  `?access_token=<token>` (solo este hub lo acepta) o en la cookie `alerta-crucena.access`.
- Cada conexión entra a un grupo por rol (`rol:Validador`, `rol:Cuadrilla`,
  `rol:Administrador`); una persona con dos roles recibe cada evento una sola vez.
- Eventos (los clientes solo escuchan):

| Evento | Para | Contenido |
|---|---|---|
| `IncidenteReportado` | Validador, Administrador | `{ incidente, sugerenciaFusion }` |
| `IncidenteEstadoCambiado` | Equipo | `{ id, codigoSeguimiento, estadoAnterior, estado, idTipo, tipo, categoria, lat, lon, vigenteHasta, idIncidenteFusion, derivadoA }` |
| `IncidenteValidado` | Equipo | `{ incidente }` |
| `RestriccionActivada` | Equipo | `{ idIncidente, restricciones }` |
| `RestriccionLevantada` | Equipo | `{ idIncidente, idsRestriccion }` |
| `OrdenCuadrillaAsignada`, `OrdenCuadrillaRetirada`, `OrdenCuadrillaActualizada`, `EjecucionCuadrillaRegistrada` | Ver `cuadrillas.md` | Las dos primeras van solo a las conexiones de la cuenta de cuadrilla involucrada. |

- **Fusión sugerida:** si al llegar un reporte hay un Pendiente del mismo tipo a
  `Incidentes__FusionDistanciaMetros` (100) o menos, reportado en los últimos
  `Incidentes__FusionVentanaMinutos` (180), `sugerenciaFusion` trae el más cercano
  (`{ id, codigoSeguimiento, distanciaM, fechaReporte }`). Nunca se fusiona solo.

## Métricas operativas: `GET /api/admin/metricas` (T35, D37, D41)

Solo Administrador. `?desde=&hasta=` en ISO 8601 (`2026-11-01` o `2026-11-01T00:00:00Z`; sin zona se toma UTC);
sin ellos, los últimos 30 días hasta ahora. `desde` < `hasta` y a lo sumo 366 días; si no, `400` «Indicá desde y
hasta como fechas ISO 8601, con desde anterior a hasta y un período de hasta 366 días.» sin leer la base. Un fallo de
la base es `503` «Las métricas no están disponibles. Volvé a intentar en unos minutos.».

```text
data: {
  periodo: { desde, hasta },
  incidentes: {
    total,
    porEstado: { Pendiente, Validado, Derivado, Resuelto, Expirado, Rechazado, Fusionado },
    porCategoria: [{ categoria, nombre, cantidad }],              // las 4 categorías
    porTipo: [{ idTipo, codigo, nombre, categoria, cantidad, vigenciaPorDefectoHoras,
                horasHastaValidar, horasHastaDerivar, horasHastaResolver }]   // los 15 tipos
  },
  rutas: { total, items: [{ canal, motor, resultado, cantidad }] },          // dbo.RutasSolicitadas
  ordenesCuadrilla: { total, porEstado: { Asignada, Observada, Completada, Cancelada }, porTipo: { Correctiva, Preventiva } }
}
```

- Ventana: incidentes por `FechaReporte`, rutas por `Fecha`, órdenes por `FechaAsignacion`, en `[desde, hasta)`.
- Cada `horasHasta*` es `{ muestras, p50, p90 }` en horas con dos decimales, interpolando entre rangos como
  `PERCENTILE_CONT` de SQL Server; sin muestras, `p50` y `p90` son `null` (nunca se inventa una cifra).
  Validar: `FechaValidacion − FechaReporte`; derivar: `FechaDerivacion − FechaReporte`; resolver: `FechaCierre −
  FechaReporte` **solo** de los `Resuelto` (expirar, rechazar o fusionar también cierran, pero no resuelven).
  `horasHastaResolver` frente a `vigenciaPorDefectoHoras` es el informe para recalibrar las vigencias (D41, PT-49,
  V36); el cambio se hace con `PUT /api/admin/tipos-incidente/{id}` y queda en el log.
- Sin datos personales: las consultas leen solo tipo, estado y fechas de `dbo.Incidentes`, y conteos agrupados de
  `dbo.RutasSolicitadas` y `dbo.OrdenesCuadrilla`; nunca cuenta, validador, coordenadas, celda, texto ni foto. Sin
  conteo por zona todavía (D37 lo menciona; `CeldaH3` existe pero no se agrega para no exponer ubicaciones finas).
- Pruebas: `MetricasTests` (en memoria) y, contra SQL Server en CI, `ContainerDatabaseSqlTests` (las consultas
  corren sobre el esquema real).

## Configuración en producción (solo nombres)

- `Incidentes__FotosPath` (opcional; por defecto `{ContentRoot}/uploads/incidentes`).
- `Almacenamiento__Proveedor` y `Almacenamiento__S3__*` (fotos en disco o en S3; ver `almacenamiento.md`).
- Opcionales: `Incidentes__IntervaloExpiracionSegundos` (60),
  `Incidentes__FusionDistanciaMetros` (100), `Incidentes__FusionVentanaMinutos` (180),
  `Incidentes__MaxPublicos` (1000), `Incidentes__MaxAjusteMetros` (50),
  `RateLimits__Incidentes__PermitLimit` (5), `RateLimits__Incidentes__WindowSeconds` (300),
  `Incidentes__IdempotenciaDias` (7; de 7 a 365), `Ruteo__MaxTramosPorConsulta` (200; ver `ruteo.md`).
  Son valores de partida configurables, no cifras medidas.
- Antes de validar un canal desbordado o un sumidero tapado, una administradora debe
  fijar su factor y radio con `PUT /api/admin/tipos-incidente/{id}` (los valores guardados se ven con
  `GET /api/admin/tipos-incidente` y en «Tipos de incidente» de `/panel/admin`).

## Pruebas

- Sin SQL Server, con la biblioteca nativa real y el grafo `dos_caminos`:
  `IncidenteEndpointTests` (V14, V15, V23, V24, V25, V27, 409, límites, fotos sin EXIF,
  administración, eliminación de cuenta), `IncidenteRuteoTests` (V2, V3/V4, V22, V32,
  renovación, L22), `OperacionHubTests` (V1, grupos, fusión sugerida),
  `IncidentesScriptTests`, `AlertaQueryTokenTests`, `IncidenteIdempotenciaTests`,
  `EntidadesActivasTests`, `RevalidarRestriccionTests`, `TramosGeometriaTests` (detalle),
  `IdempotenciaScriptTests`.
- Con SQL Server en contenedor (solo CI): `SqlIncidenteRepositoryTests` (incluye la clave de
  idempotencia: unicidad por cuenta, ocho inserciones simultáneas, vencimiento y borrado).
