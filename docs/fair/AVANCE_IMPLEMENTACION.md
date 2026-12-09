# Avance de la implementación de Alerta Cruceña

Estado al 2026-12-09 (segunda tanda) de la implementación del plan `docs/fair/PLAN_IMPLEMENTACION_FERIA.md` (D1–D43).
Todo el trabajo está en la rama `main`. Este documento resume qué está hecho, qué falta y qué depende de una persona.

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
| E7 Cuadrillas | Parcial | API de órdenes y ejecuciones (una sola vez aunque se reintente), órdenes en la Sala web y ruteo sin conexión en la app (V39 probado en el emulador). Falta el modo Cuadrilla en la app (lista de órdenes y ejecución). |
| E8 Notificaciones y retención | Hecha en el backend | Lugares guardados, push FCM por zona y a validadores, borrado de fotos a los 90 días. Falta el proyecto de Firebase para enviar de verdad. |
| E9 Análisis espacial | Parcial | Población, susceptibilidad AHP, Mesa de escenarios en el navegador y API de análisis (servicios de emergencia de OSM, accesibilidad, escenarios, Gi*, susceptibilidad). Faltan la alerta de lluvia y conectar la web a la accesibilidad y al guardado de escenarios. |
| E10 Teledetección | Hecha, sin publicar | Capas Sentinel-2 y Sentinel-1 reales de Santa Cruz. Falta subirlas a `maps.devhooh.com`. |
| E11 Publicación y operación | Pendiente | Despliegue, Play Store, respaldos y monitoreo. |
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
| `ScriptDatabase/` | Scripts SQL 01–16 (11 en adelante son de Alerta Cruceña) | Ampliado |
| `docs/fair/` | Plan, este avance, contrato de la red vial, borradores legales | Ampliado |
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
| PT-05 | CI con GitHub Actions | Hecho | `.github/workflows/` (ci, rust, analysis); todavía no corrió en GitHub |
| PT-06 a PT-10 | Seguridad S1–S7 | Hecho | `backend/docs/seguridad.md`; verificado |
| PT-11, PT-12 | Web con MapLibre y Photon | Hecho | |
| PT-13, PT-14, PT-44 | Cuentas, Google, eliminación, vínculo con cuenta local | Hecho | Borradores en `docs/fair/legal/` sin revisión legal (D36) |
| PT-15 | Importación OSM con `alerta-build` | Parcial | Grafo real generado; la carga en SQL Server de producción queda para E11 |
| PT-16, PT-17, PT-63 | Grafo en la API, restricciones, endpoints de grafo | Hecho | |
| PT-18 a PT-21 | Incidentes, fotos, SignalR, Sala de situación | Hecho | |
| PT-22 a PT-25 | App: base, reporte, ruta segura, validador | Hecho | Ver la nota de PT-24 abajo |
| PT-24 | Lugares guardados en la app | Hecho | Cambiar "Recibir avisos" recrea el lugar porque la API no permite editarlo (falta `PATCH /api/lugares/{id}`) |
| PT-26, PT-27 | Órdenes de cuadrilla y modo Cuadrilla | Parcial | API y Sala web listas; falta el modo Cuadrilla en la app |
| PT-28, PT-47 | Push por zona y a validadores | Parcial | Backend listo; el envío real necesita Firebase (PT-40) |
| PT-29 | Retención de fotos | Hecho | |
| PT-30 | Población por hexágono | Parcial | Datos generados (WorldPop, P3 resuelto); falta cargarlos y la accesibilidad en la API |
| PT-31, PT-64 | Mesa de escenarios | Parcial | Recálculo en el navegador listo; la API ya guarda escenarios y publica servicios; falta conectarlos en la web |
| PT-32 | Concentración Gi* | Parcial | `GET /api/analisis/concentracion` listo; falta mostrarlo en la web |
| PT-33 | Susceptibilidad AHP | Parcial | Índice por tramo generado; falta cargarlo y publicarlo |
| PT-34 | Alerta de lluvia | Pendiente | |
| PT-35 | Capas Sentinel | Parcial | Generadas; falta subirlas (decisión humana) |
| PT-36, PT-37, PT-45, PT-46, PT-48, PT-49 | Publicación, Play Store, respaldos, monitoreo, lanzamiento, recalibración | Pendiente | |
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
| Pruebas | Backend 606 (+33 solo en CI), web 257, motor Rust 108, app Alerta 225 (+87 en emulador), GeoIT 8, análisis 103 |
| Servicios de emergencia (OSM, 2026-12-07) | 57 hospitales y 6 estaciones de bomberos en el área de cobertura |
| Accesibilidad en la API (grafo real) | 3 ms sin restricciones; 5,7 ms con un tramo bloqueado |

## 5. Lo que depende de una persona

| Tema | Qué hace falta |
|---|---|
| Cuentas externas (PT-40) | Crear Google Cloud con OAuth (clientes web y Android con SHA-1), Firebase, Play Console y Copernicus |
| Configuración de producción | `GoogleAuth__ClientIds`, `AlertaCrucena__AdministradoresIniciales`, `Fcm__CredentialsFile`, `Fcm__ProjectId`, `CORS_ALLOWED_ORIGINS` con `https://alerta.devhooh.com`; la lista completa está en `backend/docs/` |
| `maps.devhooh.com` | CORS ya configurado (2026-12-09): `sig`, `alerta`, `maps`, `visordatossig` (.devhooh.com) y `localhost`/`127.0.0.1:5173`. Falta subir las capas Sentinel con `upload-data.sh` sin `--delete` |
| Proxy (antes de producción) | Configurar `UseForwardedHeaders` detrás de Traefik: sin eso, el límite de intentos por IP ve a todos como la misma IP |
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
2. Cargar en SQL Server de producción los servicios de OSM, la población y la susceptibilidad (comandos en `analysis/README.md` y `engine/alerta-build/README.md`).
3. Modo Cuadrilla en la app (T24), aviso push de cambio de estado del reporte (T29), alerta de lluvia (T26) y accesibilidad y escenarios en la web (T27).
4. Etapa 11: despliegue en Coolify, CORS, proxy, respaldos y monitoreo; publicar el código y ver la CI correr en GitHub.
