# Incidentes de Alerta Cruceña (Etapa 5: PT-18 a PT-20, PT-41, PT-42, PT-51)

Reporte ciudadano, validación humana, derivación, restricciones de ruteo, tiempo real
y mapa público. Plan: secciones 3.1, 5.1 (principios 7 y 8), Etapa 5, 7.3, 8 y 14 de
`docs/fair/PLAN_IMPLEMENTACION_FERIA.md`.

## Tablas (`ScriptDatabase/14_Incidentes.sql`)

Idempotente; `--migrate-database` lo ejecuta después de `13_cuentas.sql` y antes de `15_Notificaciones.sql` (ver `notificaciones.md`).

| Tabla | Notas |
|---|---|
| `TiposIncidente` | Los 15 tipos de la sección 3.1, sembrados solo si faltan (por `IdTipo`): una nueva ejecución nunca pisa lo que ajustó una administradora. `VigenciaPorDefectoHoras` = las propuestas de la sección 3.1 (D31, D41). "Hasta resolver o 24 h" = `VigenciaHastaResolver = 1` y 24 h. `FactorPenalizacion` (milésimas, ≥ 1000) y `RadioPenalizacionM` solo valen para `Penalizacion` y **quedan NULL**: el plan no fija cifras y no se inventan. `MuestraAvisoSeguridad = 1` en la categoría Riesgo. |
| `EntidadesResponsables` | **Vacía**. `Verificado = 0` hasta confirmar con una fuente oficial (P12); `CK_EntidadesResponsables_Verificado` exige `FuenteVerificacion` para marcarla verificada. |
| `Incidentes` | Sin datos de demostración. `Geom` POINT SRID 4326; `CeldaH3` resolución 9 (`BIGINT`); `FotoClave` = nombre del archivo privado; `CodigoSeguimiento` único (`AC-XXXXX-XXXXX`, base 32 de Crockford). Restricciones: un `Fusionado` siempre tiene `IdIncidenteFusion`, un `Derivado` siempre tiene `IdEntidadDerivada`. Además de las columnas de §7.3 guarda `FechaCierre` (resuelto, expirado, rechazado o fusionado). |
| `AnegamientosHistoricos` | Vacía; la llenan fuentes verificadas (E9.3). |

También agrega `FK_RestriccionesTramo_Incidente` (pendiente desde `12_Ruteo.sql`) y
`FK_NotificacionesEnviadas_Incidente` (pendiente desde `13_cuentas.sql`).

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
- **Derivar** (`idEntidad`, entidad existente y activa): estado Derivado, sin correo ni
  integración (D27, D28). No cambia las restricciones.
- **Fusionar** (`idIncidenteDestino`): el reporte pendiente pasa a Fusionado. El destino
  (Pendiente, Validado o Derivado) registra `UltimaEvidenciaEn`; si está Validado o
  Derivado su vigencia vuelve a empezar desde ahora con la del tipo y sus restricciones
  se renuevan hasta la nueva fecha (V24). Sin evidencia nueva, vence.
- **Resolver** (Validado o Derivado) y **expirar** levantan todas las restricciones del
  incidente (`Activa = 0`).
- **Expiración automática** (`IncidenteExpiracionHostedService`): cada
  `Incidentes__IntervaloExpiracionSegundos` (60) pasa a Expirado todo Validado o
  Derivado con `VigenteHasta ≤ ahora` y levanta sus restricciones (V3, V4). Mientras
  tanto el ruteo ya ignora la restricción vencida (`Hasta`).
- **Fotos** (PT-19): JPEG, PNG o WebP reconocidos por su estructura, máximo 20 MB,
  reescritos sin EXIF/GPS, XMP ni comentarios (`EvidenceImage`, S2). Se guardan en
  `Incidentes__FotosPath` (por defecto `{ContentRoot}/uploads/incidentes`, dentro del
  volumen de `/app/uploads`), modo 0640, nunca servidas como estáticos. El trabajo de
  retención (PT-29, Etapa 8, ver `notificaciones.md`) borra el archivo a los 90 días y
  marca `FotoEliminadaEn`; el incidente y su cuenta se conservan (D19, V16).
- **Eliminación de cuenta** (D19, V21): el paso `IncidentesDeCuenta`
  (`ICuentaDatosEliminables`) pone `IdCuentaReportante = NULL` y `CuentaDesvinculadaEn`;
  los incidentes se conservan, anónimos.
- **Privacidad** (§14.1): ninguna respuesta del equipo ni del mapa público incluye la
  cuenta que reportó. El mapa público tampoco muestra foto, descripción ni código de
  seguimiento.

## Endpoints

| Método y ruta | Acceso | Respuestas |
|---|---|---|
| `POST /api/incidentes` | Cuenta (`AlertaCuenta`), límite `incidentes` por cuenta | `multipart/form-data` con `idTipo`, `lat`, `lon`, `descripcion?` (hasta 500), `foto?`; o JSON sin foto. 201 `{ id, codigoSeguimiento, estado: "Pendiente", idTipo, tipo, categoria, fechaReporte, tieneFoto }`; 400 «Elegí un tipo de incidente del catálogo.», «Indicá la ubicación del incidente con lat y lon.», «La descripción puede tener hasta 500 caracteres.», «La foto debe ser una imagen JPEG, PNG o WebP.», «La foto supera el tamaño máximo de 20 MB.»; 401 sin sesión de Alerta; 429 límite. |
| `GET /api/incidentes/mios` | Cuenta | `{ items: [...] }` solo los propios, más nuevos primero. |
| `GET /api/public/incidentes?bbox=&categoria=` | Anónimo | GeoJSON `FeatureCollection` con los **Validado o Derivado** vigentes (máximo `Incidentes__MaxPublicos`). `properties`: `idTipo, tipo, categoria, estado, fechaValidacion, vigenteHasta, derivadoA` (`{ nombre, etiqueta: "Derivado a <entidad>", canalOficialUrl, canalOficialTexto, verificado }` o null). `bbox` = `minLon,minLat,maxLon,maxLat`. 400 si `bbox` o `categoria` no son válidos. |
| `GET /api/public/tipos-incidente` | Anónimo | `{ categorias: [{ categoria, nombre, tipos: [{ idTipo, codigo, nombre, restriccionRuteo, vigenciaPorDefectoHoras, vigenciaHastaResolver, muestraAvisoSeguridad }] }], avisoSeguridad: { texto, numerosEmergencia: [], numerosVerificados: false } }`. Los números de emergencia se publican solo verificados (P13). |
| `GET /api/incidentes?estado=&categoria=&idTipo=&bbox=&page=&pageSize=` | Validador, Cuadrilla o Administrador (`AlertaEquipo`) | Bandeja; `estado` separado por comas (por defecto `Pendiente`), más nuevos primero, `pageSize` hasta 200. `{ items, total, page, pageSize, restriccionesSinRemapear }`. |
| `GET /api/incidentes/{id}` | Equipo | `{ incidente, tramosSugeridos, sugerenciaFusion, restricciones }`. |
| `GET /api/incidentes/{id}/foto` | Equipo (nunca un ciudadano: 403; sin sesión: 401) | La foto sin metadatos, `nosniff`, `private, no-store`; 404 «El incidente no tiene foto.» |
| `POST /api/incidentes/{id}/validar` | Validador o Administrador (`AlertaValidador`) | `{ idTipo?, vigenciaHoras? \| vigenteHasta? \| hastaResolver?, tramos? }` → 200 `{ incidente, restricciones }`; 400; 404; 409; 503. |
| `POST /api/incidentes/{id}/derivar` | Validador o Administrador | `{ idEntidad }`; 400 «La entidad no existe o no está activa.» |
| `POST /api/incidentes/{id}/rechazar` | Validador o Administrador | `{ motivo? }` (queda en el log de auditoría). |
| `POST /api/incidentes/{id}/fusionar` | Validador o Administrador | `{ idIncidenteDestino }`. |
| `POST /api/incidentes/{id}/resolver` | Equipo (cuadrilla o validador, plan Etapa 5) | Levanta las restricciones. |
| `GET /api/restricciones/sin-remapear` | Equipo | Restricciones activas y no vencidas de otra instantánea que la recarga no pudo re-mapear (L22; el ruteo no las aplica), con su incidente: `{ idInstantanea, restricciones: [{ idRestriccion, idTramo, idInstantanea, tipo, factor, desde, hasta, incidente }] }`. 503 sin grafo. |
| `GET /api/admin/entidades` · `POST /api/admin/entidades` · `PUT /api/admin/entidades/{id}` | Administrador | `{ nombre, canalOficialUrl?, canalOficialTexto?, verificado?, fuenteVerificacion?, activa? }`. URL solo `https://` o `http://`; verificada solo con fuente. Log `AlertaEntidadCreada` / `AlertaEntidadActualizada`. |
| `PUT /api/admin/tipos-incidente/{id}` | Administrador | `{ factorPenalizacion?, radioPenalizacionM?, vigenciaPorDefectoHoras? }` (null = sin cambio). Factor y radio solo en tipos `Penalizacion`. Log `AlertaTipoIncidenteActualizado` con los valores nuevos (D41). |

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

- **Fusión sugerida:** si al llegar un reporte hay un Pendiente del mismo tipo a
  `Incidentes__FusionDistanciaMetros` (100) o menos, reportado en los últimos
  `Incidentes__FusionVentanaMinutos` (180), `sugerenciaFusion` trae el más cercano
  (`{ id, codigoSeguimiento, distanciaM, fechaReporte }`). Nunca se fusiona solo.

## Configuración en producción (solo nombres)

- `Incidentes__FotosPath` (opcional; por defecto `{ContentRoot}/uploads/incidentes`).
- Opcionales: `Incidentes__IntervaloExpiracionSegundos` (60),
  `Incidentes__FusionDistanciaMetros` (100), `Incidentes__FusionVentanaMinutos` (180),
  `Incidentes__MaxPublicos` (1000), `Incidentes__MaxAjusteMetros` (50),
  `RateLimits__Incidentes__PermitLimit` (5), `RateLimits__Incidentes__WindowSeconds` (300).
  Son valores de partida configurables, no cifras medidas.
- Antes de validar un canal desbordado o un sumidero tapado, una administradora debe
  fijar su factor y radio con `PUT /api/admin/tipos-incidente/{id}`.

## Pruebas

- Sin SQL Server, con la biblioteca nativa real y el grafo `dos_caminos`:
  `IncidenteEndpointTests` (V14, V15, V23, V24, V25, V27, 409, límites, fotos sin EXIF,
  administración, eliminación de cuenta), `IncidenteRuteoTests` (V2, V3/V4, V22, V32,
  renovación, L22), `OperacionHubTests` (V1, grupos, fusión sugerida),
  `IncidentesScriptTests`, `AlertaQueryTokenTests`.
- Con SQL Server en contenedor (solo CI): `SqlIncidenteRepositoryTests`.
