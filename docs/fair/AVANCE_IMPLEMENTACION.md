# Avance de la implementación de Alerta Cruceña

Estado al 2026-12-10 (Sala de situación segunda etapa S31 + ruteo híbrido unificado) de la implementación del plan `docs/fair/PLAN_IMPLEMENTACION_FERIA.md` (D1–D43) y `docs/fair/PLAN_SALA_SITUACION.md` (§7 fases 9–18, D5–D15).
Todo el trabajo está integrado y verificado en la rama `main` (pendiente `git push origin main` y cargas operativas en servidor). Este documento resume qué está hecho, qué falta y qué depende de una persona.

## 1. Resumen

| Etapa | Estado | Qué hay |
|---|---|---|
| E0 Preparación | Hecha, con un pendiente | Línea base de pruebas, contrato de la red vial, CI. Falta la fecha del extracto de OSRM (P7). |
| E1 Seguridad y CI | Hecha y verificada | Los 7 hallazgos S1–S7 corregidos; verificación independiente sin defectos bloqueantes. |
| E2 Mapa base | Hecha | La web usa solo `maps.devhooh.com` (MapLibre, Photon, atribución OSM). |
| E3 Identidad y roles | Hecha y verificada | Google Sign-In, cuentas, roles, eliminación de cuenta, borrador legal, límite de intentos. |
| E4b Motor en Rust | Hecha | `alerta-core`, `alerta-build` y enlaces para .NET, WebAssembly y Android; equivalencia probada en los cuatro destinos. |
| E4 Red vial y ruteo | Hecha | API de rutas híbrida OSRM + motor propio, grafo real de Santa Cruz. |
| E5 Incidentes | Hecha y verificada | Reporte, validación, derivación, restricciones, vencimiento, tiempo real, mapa público y Sala de situación. |
| E6 App Android | Hecha en lo principal | Proyecto `alerta-crusena/`: inicio con Google, reporte con cola sin conexión, ruta segura, lugares guardados, push opcional (solo con `google-services.json`), modo validador. |
| E7 Cuadrillas | Código hecho | API de órdenes y ejecuciones (una sola vez aunque se reintente), órdenes en la Sala web, modo Cuadrilla en la app (Modo misión y Manos libres, cola de ejecuciones sin conexión) y ruteo sin conexión (V39 probado en el emulador). Commits `79a2c3f`, `d5b405a`, `f00cd31`, `63bc72e`. Los caminos de SQL Server solo se prueban en CI. |
| E8 Notificaciones y retención | Código hecho | Lugares guardados, push FCM por zona, a validadores, a cuadrillas y de cambio de estado del reporte a quien lo hizo (`114ed91`), borrado de fotos a los 90 días. Falta el proyecto de Firebase para enviar de verdad (PT-40). |
| E9 Análisis espacial | Código hecho | Población, susceptibilidad AHP, Mesa de escenarios, API de análisis (servicios de OSM, accesibilidad, escenarios, Gi*, susceptibilidad), capa de accesibilidad y escenarios guardados en la web con paridad V40 (`21ac073`) y alerta de lluvia con Open-Meteo, drenaje priorizado y órdenes preventivas (`0b0ae07`). Umbrales de lluvia y de accesibilidad sin valor hasta tener fuente. Falta cargar los datos en producción. |
| E10 Teledetección | Hecha, sin publicar | Capas Sentinel-2 y Sentinel-1 reales de Santa Cruz. Falta subirlas a `maps.devhooh.com`. |
| E11 Publicación y operación | En curso | Endurecimiento del backend detrás de Traefik (T30), `compose.yaml` con todas las variables, imágenes con Rust fijado, respaldos, monitoreo y runbook en `docs/fair/operacion/` (T31), versión de la app para Play (T32). Faltan los pasos humanos y el despliegue real. |
| E12–E13 Evidencia y feria | Pendiente | |

## 2. Estructura del repositorio

| Carpeta | Contenido | Nuevo o existente |
|---|---|---|
| `backend/` | API ASP.NET Core .NET 10: módulo de agua (existente) + Alerta Cruceña | Ampliado |
| `frontend/` | Web React 19: VisorDatosSIG en `/sig`, mapa público de Alerta en `/`, panel en `/panel` | Ampliado |
| `mobile/` | App GeoIT Operaciones (módulo de agua) | Solo correcciones de seguridad |
| `alerta-crusena/` | App Android "Alerta Cruceña" (Kotlin, Compose, MapLibre Native) | Nuevo |
| `engine/` | Motor geoespacial en Rust y sus enlaces | Nuevo |
| `analysis/` | Procesamiento en Python: Sentinel, población, susceptibilidad | Nuevo |
| `ScriptDatabase/` | Scripts SQL 01–27 (11 en adelante son de Alerta Cruceña; 25 prioridad por tipo, 26 barrios OSM, 27 código de cuadrilla) | Ampliado |
| `docs/fair/` | Plan, este avance, contrato de la red vial, borradores legales, operación (`operacion/`) | Ampliado |
| `scripts/ops/` | Respaldo, prueba de restauración, restauración y carga de datos en producción | Nuevo |
| `design/` | Propuestas de diseño y diagramas de arquitectura y despliegue | Existente |

Cada componente tiene su documentación técnica: `backend/docs/` (seguridad, cuentas, ruteo, incidentes, notificaciones), `frontend/docs/`, `engine/README.md`, `alerta-crusena/README.md` y `analysis/README.md`.

## 3. Estado por paquete de trabajo (sección 10 del plan)

Estado: **Hecho** · **Parcial** (lo que falta está en la nota) · **Pendiente** · **Humano** (requiere una persona).

| ID | Paquete | Estado | Nota |
|---|---|---|---|
| PT-01 | Suites actuales | Hecho | `docs/fair/etapa-0/linea-base-pruebas.md` |
| PT-02 | Contrato de la red vial | Hecho | `docs/fair/etapa-0/contrato-red-vial.md`; falta la aprobación de ambos en el PR |
| PT-03 | Fecha del extracto de OSRM | Humano | Leerla en el volumen `osrm-data` del servidor |
| PT-04 | Protocolo de evento de lluvia | Hecho | Sección 9.1 del plan |
| PT-05 | CI con GitHub Actions | Hecho | `.github/workflows/` (ci, rust, analysis; job de imágenes Docker en ci); todavía no corrió: GitHub Actions está bloqueado por facturación de GitHub |
| PT-06 a PT-10 | Seguridad S1–S7 | Hecho | `backend/docs/seguridad.md`; verificado |
| PT-11, PT-12 | Web con MapLibre y Photon | Hecho | |
| PT-13, PT-14, PT-44 | Cuentas, Google, eliminación, vínculo con cuenta local | Hecho | Borradores en `docs/fair/legal/` sin revisión legal (D36) |
| PT-15 | Importación OSM con `alerta-build` | Parcial | Grafo real generado; la carga en SQL Server de producción queda para E11 |
| PT-16, PT-17, PT-63 | Grafo en la API, restricciones, endpoints de grafo | Hecho | |
| PT-18 a PT-21 | Incidentes, fotos, SignalR, Sala de situación | Hecho | |
| PT-22 a PT-25 | App: base, reporte, ruta segura, validador | Hecho | Ver la nota de PT-24 abajo |
| PT-24 | Lugares guardados en la app | Hecho | `PATCH /api/lugares/{id}` ya existe y la app lo usa (`63bc72e`) |
| PT-26, PT-27 | Órdenes de cuadrilla y modo Cuadrilla | Hecho | API, Sala web y app (`63bc72e`); SQL solo en CI |
| PT-28, PT-47 | Push por zona, a validadores y de cambio de estado | Parcial | Backend listo (`114ed91`); el envío real necesita Firebase (PT-40) |
| PT-29 | Retención de fotos | Hecho | Las fotos van al volumen `alerta-fotos-data` (antes quedaban dentro del contenedor) |
| PT-30 | Población por hexágono | Parcial | Datos generados (WorldPop, P3 resuelto), accesibilidad en la API y la web; falta cargarlos en producción (`docs/fair/operacion/despliegue.md`) |
| PT-31, PT-64 | Mesa de escenarios | Hecho | Recálculo en el navegador, escenarios guardados y paridad V40 con fixtures (`21ac073`); V40 contra la API con SQL real solo en CI o producción |
| PT-32 | Concentración Gi* | Hecho | `GET /api/analisis/concentracion` y la web lo consulta; sin corrección por comparaciones múltiples (declarado) |
| PT-33 | Susceptibilidad AHP | Parcial | Índice por tramo generado y API lista; falta cargarlo en producción |
| PT-34 | Alerta de lluvia | Hecho | Open-Meteo, umbrales en NULL hasta calibrarlos con fuente (`0b0ae07`) |
| PT-35 | Capas Sentinel | Parcial | Generadas; falta subirlas (decisión humana) |
| PT-45, PT-46 | Respaldos y monitoreo | Parcial | Scripts en `scripts/ops/` y procedimientos en `docs/fair/operacion/`; falta programarlos en el servidor, el destino externo y la primera prueba de restauración registrada |
| PT-36, PT-37, PT-48, PT-49 | Publicación, Play Store, lanzamiento, recalibración | Pendiente | Runbook de despliegue listo; dependen de PT-40 y de pasos humanos (`docs/fair/operacion/pasos-humanos.md`) |
| PT-38, PT-39 | Matriz de validación y feria | Pendiente | |
| PT-40 | Cuentas externas | Humano | Google Cloud (OAuth), Firebase, Play Console y Copernicus a nombre de Luis Janco; Ilse como administradora |
| PT-41, PT-42 | Catálogo y estado Derivado | Hecho | Entidades responsables vacías hasta verificar (P12) |
| PT-43, PT-50 | Mapa público y rutas con Google | Hecho | |
| PT-51 | Penalización de drenaje | Hecho | Falta que un administrador cargue factor y radio (no se inventaron) |
| PT-52 a PT-61 | Motor Rust y enlaces | Hecho | Equivalencia 61/61 en .NET, WASM, JVM y Android |
| PT-62 | Ruteo sin conexión de cuadrilla | Hecho | Copia del grafo y restricciones en el teléfono; V39 igual a la API (JVM y emulador) |

## 4. Cifras medidas con datos reales

| Medición | Resultado |
|---|---|
| Grafo de Santa Cruz (Geofabrik, 2026-12-07) | 30 056 nodos, 74 871 aristas, 3632 km de calles, 2,8 MB, generado en 5,6 s |
| Ruta Plaza 24 de Septiembre → Plan 3000 | 9,86 km / 870 s; OSRM da 9,86 km / 855 s |
| Ruta por la API (.NET + Rust) | 2,7 ms de mediana |
| Recálculo en el navegador con un tramo bloqueado | 1,95 ms de mediana |
| Población (WorldPop 2026, 100 m) | 2257 hexágonos H3 res 9, unas 1,50 millones de personas |
| Pruebas | Backend 1025 (+56 solo en CI), web 751, motor Rust 112, app Alerta JVM ok, GeoIT JVM ok, análisis 149 |
| Servicios de emergencia (OSM, 2026-12-07) | 57 hospitales y 6 estaciones de bomberos en el área de cobertura |
| Accesibilidad en la API (grafo real) | 3 ms sin restricciones; 5,7 ms con un tramo bloqueado |

## 5. Lo que depende de una persona

| Tema | Qué hace falta |
|---|---|
| Cuentas externas (PT-40) | Crear Google Cloud con OAuth (clientes web y Android con SHA-1), Firebase, Play Console y Copernicus |
| Configuración de producción | `compose.yaml` ya pasa todas las variables; falta darles valor en Coolify: `GoogleAuth__ClientIds`, `VITE_GOOGLE_CLIENT_ID`, `AlertaCrucena__AdministradoresIniciales`, `Fcm__CredentialsFile` (archivo en el volumen `alerta-fcm-data`), `Fcm__ProjectId`. Lista completa en el bloque «Variables de entorno» del `README.md` de la raíz; pasos en `docs/fair/operacion/` |
| Base existente en producción | Si la base ya fue inicializada por un despliegue anterior, `init` no corre los scripts 11–19: decidir entre aplicarlos a mano (runbook, paso 3) o un cambio del backend. Los scripts 11–19 nunca corrieron contra un SQL Server real fuera de CI, y la CI no corre |
| `maps.devhooh.com` | CORS ya configurado (2026-12-09): `sig`, `alerta`, `maps`, `visordatossig` (.devhooh.com) y `localhost`/`127.0.0.1:5173`. Falta subir las capas Sentinel con `upload-data.sh` sin `--delete` |
| Proxy (antes de producción) | `UseForwardedHeaders` detrás de Traefik en curso (T30): sin eso, el límite de intentos por IP ve a todos como la misma IP |
| Datos a verificar | Fecha de OSRM (P7), entidades y canales oficiales (P12), números de emergencia (P13), población contra el Censo 2024, umbrales satelitales, factor y radio de penalización |
| Revisión | Matriz AHP (Ilse y Luis), borradores legales, contrato de la red vial |
| Decisión D37 | FCM trae su propio transporte de métricas de entrega (no es Firebase Analytics, que está excluido y verificado en cada build). Confirmar si es aceptable |

## 6. Cómo correr las pruebas en local (sin Docker)

| Componente | Comando |
|---|---|
| Motor Rust | `cd engine && cargo test` |
| Biblioteca nativa para la API | `cd engine && cargo build --release -p alerta-ffi` (antes de las pruebas del backend) |
| Backend | `dotnet test backend/VisorDatosSig.Api.Tests` (las pruebas con SQL Server se saltan; corren en CI) |
| Web | `cd frontend && npm ci && npm run wasm && npx vitest run && npm run build` |
| App Alerta | `cd alerta-crusena && ./gradlew :app:testDebugUnitTest` (JDK 17) |
| App GeoIT | `cd mobile && ./gradlew :app:testDebugUnitTest` (JDK 17) |
| Análisis | `cd analysis && .venv/bin/python -m pytest -q` |

Docker se usa solo en CI (SQL Server real) y en producción (S7).

## 7. Próximos pasos sugeridos

1. Crear las cuentas externas (PT-40): destraban el inicio con Google, el push y Play Store.
2. Destrabar GitHub Actions (facturación) y ver la CI en verde, incluidas las pruebas con SQL Server real y la
   compilación de las imágenes Docker, que nunca se verificaron.
3. Terminar la Etapa 11 (T30–T32) y desplegar con `docs/fair/operacion/despliegue.md`: grafo, servicios,
   población y susceptibilidad en SQL Server de producción, primera administradora, respaldo diario y monitoreo.
   - Para ampliar la accesibilidad vial a **Gran Santa Cruz 2026–2027** (`-17.98,-63.36,-17.50,-63.00`, cubriendo
     anillos exteriores, Plan 3000, Villa 1.º de Mayo, Pampa de la Isla, Virgen de Luján, Cotoca, Warnes, La Guardia
     norte, Paurito y Urubó/Porongo), compilar el grafo con `alerta-build --bbox gran-santa-cruz ... --load-db` y
     regenerar población con `alerta-analysis poblacion --bbox -63.36,-17.98,-63.00,-17.50`. La migración
     `ScriptDatabase/22_Catalogo_Servicios_Y_Hexagonos.sql` protege automáticamente todos los puntos cargados o
     verificados manualmente desde `/panel/admin` y las expansiones de hexágonos H3 realizadas desde el panel.
4. Etapas 12 y 13: prueba de punta a punta, carga con k6, matriz de validación con resultados observados y feria.
