# Plan de implementación — Alerta Cruceña sobre VisorDatosSIG

**Qué se construye:** un sistema real, en producción, para toda Santa Cruz de la Sierra que **anticipa, detecta y responde** a calles anegadas o bloqueadas y a otros problemas urbanos (tránsito, servicios, limpieza y riesgo). Reutiliza VisorDatosSIG (API, SQL Server espacial y web) y agrega una app Android nativa con roles (**Alerta Cruceña**), ruteo híbrido con restricciones temporales, cuadrillas de drenaje, notificaciones por zona, análisis espacial y teledetección. Un único motor geoespacial en Rust (`engine/`, D43) calcula rutas con restricciones, accesibilidad y análisis en la API, en el navegador (WebAssembly) y en la app Android (ruteo sin conexión para cuadrillas). El mapa base, el ruteo normal y la búsqueda vienen del servidor de mapas propio ya desplegado en `https://maps.devhooh.com`.

**Equipo:** Ilse Romero y Luis Janco. Desarrollo asistido por IA (sección 11.1).
**Plazo:** sin fecha límite. El trabajo avanza por etapas con dependencias (sección 6), no por semanas.
**Estado:** en implementación. Hechas E0–E6 y E10; E8 en el backend; E9 parcial; E7, E11, E12 y E13 pendientes. Detalle por paquete de trabajo en `docs/fair/AVANCE_IMPLEMENTACION.md`.
**Actualizado:** 2026-12-09.

---

## 1. Resumen en una página

| Pregunta | Respuesta |
|---|---|
| ¿Qué problema resuelve? | Los anegamientos recurrentes de Santa Cruz: calles intransitables, canales y sumideros tapados, barrios que pierden acceso a servicios de emergencia. |
| ¿Qué es lo novedoso? | El mapa deja de ser una ilustración: estima tramos susceptibles, recibe reportes ciudadanos, recalcula rutas y accesibilidad en vivo, avisa por zona y despacha cuadrillas con evidencia. |
| ¿Es una demo? | **No.** Todo funciona con datos reales en producción: OSM, reportes, pronóstico de lluvia y población. Los datos simulados solo existen en pruebas automatizadas y en los prototipos de diseño. |
| ¿Qué cubre? | **Toda Santa Cruz** (área metropolitana) desde el inicio. Plan 3000 se usa solo como primera zona de validación en campo del ruteo y del drenaje. |
| ¿Quién valida y quién es cuadrilla? | El equipo, por ahora. El sistema queda listo para sumar una institución después. |
| ¿Cómo entra el ciudadano? | App Android nativa **Alerta Cruceña**, con inicio de sesión de Google. Sin cuenta no se reporta. Cualquiera (iPhone incluido) puede consultar el mapa web público de solo lectura en `alerta.devhooh.com`. |
| ¿Con qué se calcula? | Un solo motor geoespacial en Rust (`engine/`: `alerta-core` y `alerta-build`, D43) usado en tres lugares: la API .NET (biblioteca nativa con `csbindgen`), el navegador (WebAssembly, recálculo en vivo de toda la ciudad en la Mesa de escenarios) y la app Android (UniFFI, ruteo **sin conexión** para cuadrillas). OSRM y Photon siguen atendiendo el ruteo normal y la búsqueda. |
| ¿Qué se reutiliza? | API ASP.NET Core, SQL Server con tipos espaciales, importador y transformación de coordenadas, la experiencia del grafo vial con Dijkstra (su lógica pasa al motor Rust, D43), despliegue en Compose y patrones de la app Android existente (cola offline, cámara, GPS). |
| ¿Qué se corrige obligatoriamente? | Las 7 fallas de seguridad siguen vigentes en `HEAD` (sección 4.3). Se corrigen antes de abrir el sistema al público. |
| ¿Qué se muestra en la feria? | El sistema real en producción: reporte → validación → ruta recalculada y barrios aislados → orden a cuadrilla → ejecución con foto → tramo rehabilitado. Respaldo en video. |

---

## 2. Decisiones

### 2.1 Decisiones resueltas

| # | Tema | Respuesta del equipo | Decisión | Estado |
|---|---|---|---|---|
| D1 | Fecha de la feria | "Es lo de menos, esto lo debemos desarrollar dure lo que dure." | Sin fecha límite. Etapas ordenadas por dependencias, sin estimaciones en semanas. | Final |
| D2 | Zona piloto | "Toda Santa Cruz" | Cobertura del área metropolitana desde el inicio. Plan 3000 solo como zona de la primera validación en campo. | Final |
| D3 | Servidor | Servidor de mapas propio en `map-server/`, desplegado en `https://maps.devhooh.com` | Se consume tal cual. El stack SIG (web, API y SQL Server) sigue en su propio recurso de Compose. | Final |
| D4 | Contacto institucional | "Nosotros, por ahora" | El equipo valida reportes y actúa como cuadrilla. El contacto institucional es opcional y no bloquea. | Final |
| D5 | Reparto | "Cualquiera hace lo que puede hasta acabar." | Sin frentes fijos: backlog de paquetes (sección 10). La otra persona revisa cada PR. | Final |
| D7 | Diseño | "Mi recomendación" | Web: las tres direcciones juntas. App: 03 Ruta segura + botón de reporte de 01 Radar de calle. Cuadrilla: 01 Modo misión + modo manos libres opcional (sección 16). | Final |
| D8 | Alerta de lluvia y accesibilidad para el ciudadano | "Sí, ambos" | Endpoints públicos de solo lectura: alerta de lluvia y accesibilidad por hexágono, con fuente y fecha. | Final |
| D9 | Demo o sistema real | "Ya no haremos demo, lo haremos todo real" | Sin datos de demostración en producción. | Final |
| D10 | Motor de ruteo | "Híbrido" | OSRM de `maps.devhooh.com` para el ruteo normal y el ajuste a la calle; grafo .NET propio para rutas con incidentes y accesibilidad (sección 5.2). **Reemplazada en parte por D43:** el grafo propio ya no se implementa en .NET; es el motor Rust `alerta-core` llamado desde .NET. El ruteo sigue siendo híbrido (OSRM + motor propio). | Final (grafo .NET reemplazado por D43) |
| D11 | Servidor de mapas | "No tocarlo" | Ningún cambio de código ni de configuración versionada en `map-server/`. Solo se agregan orígenes a `CORS_ORIGINS` como ajuste operativo. | Final |
| D12 | Capas satelitales en el servidor de mapas | "¿Eso lo podemos establecer en el servidor de mapas?" | Sí, para servirlas, sin cambiar su código: PMTiles raster subidos a `/tiles/` de `maps.devhooh.com` con `upload-data.sh`, ejecutado desde la máquina que tiene la copia del mapa base y **nunca con `--delete`** (sección 6, Etapa 10). Confirmado el 2026-12-08: "Sí (recomendado)". | Final |
| D13 | Identidad del ciudadano | "Por oauth google" | Inicio de sesión de Google; la API valida el ID token. Límites de envío por cuenta y roles por cuenta. | Final |
| D14 | Fotos ciudadanas | "Solo internas" | Visibles solo para validadores y cuadrillas. El mapa público muestra el incidente sin foto. EXIF eliminado. | Final |
| D15 | Esfuerzo del equipo | "NO interesa porque lo desarrollaremos con IA" | Sin planificación en horas. Reglas de desarrollo con IA (sección 11.1). | Final |
| D16 | Plataforma ciudadana | "Android nativa" | Kotlin + Jetpack Compose. Consecuencia: los usuarios de iPhone quedan fuera por ahora. | Final |
| D17 | Apps | "Una app con roles" | Una sola app nueva, Alerta Cruceña, con roles Ciudadano, Validador, Cuadrilla y Administrador. GeoIT Operaciones no cambia. | Final |
| D18 | Notificaciones | "Sí, por zona" | Firebase Cloud Messaging: alerta de lluvia, incidentes validados cerca de lugares guardados y cambios de estado de mis reportes. | Final |
| D19 | Retención | "Fotos 90 días, incidente siempre" | Fotos borradas a los 90 días. El incidente se conserva vinculado a la cuenta mientras la cuenta exista; al eliminar la cuenta, sus incidentes se desvinculan y quedan anónimos (sección 14.2). Sobre anonimizar a los 90 días, el equipo respondió el 2026-12-08: "No". | Final |
| D20 | Feria | "Sí, con el sistema real" | Presentación con producción y datos reales. Video como respaldo. El Modo feria de la web se retiró el 2026-12-09 (ver registro de decisiones). | Final |
| D21 | Tono | "Voseo cruceño" | Voseo en todas las interfaces: "Reportá", "Escaneá", "Elegí". | Final |
| D22 | Dominio | "Alerta Cruceña en devhooh.com" | Dominios separados (2026-12-08: "Separados (recomendado)"): `alerta.devhooh.com` para el mapa web público, el aviso de privacidad y la página de la app; `api-alerta.devhooh.com` para la API; `alerta.devhooh.com/panel` para el panel del equipo. | Final |
| D23 | Tipos de incidente | "Problemas urbanos amplios"; categorías elegidas: "Agua y drenaje", "Tránsito y vías", "Servicios y limpieza" y "Riesgo" | Cuatro categorías con tipos fijos (catálogo en la sección 3). "Riesgo" muestra un aviso de seguridad y números de emergencia (números **a verificar**). El análisis específico de anegamiento (susceptibilidad, Sentinel-1, alertas de lluvia) sigue limitado a inundaciones; las otras categorías usan concentración Gi*, agrupamiento y accesibilidad cuando aplica. | Final |
| D24 | Mapa web público | "Sí (recomendado)" | Mapa web público de solo lectura en `alerta.devhooh.com` (incidentes validados, alerta de lluvia, accesibilidad y rutas; las rutas requieren Google, D40) para cualquier navegador, iPhone incluido. Reportar solo desde la app Android. El QR de la feria apunta a este mapa. | Final |
| D25 | Validación fuera de horario | "Solo validación humana" | Nada se publica sin revisión humana, aunque tarde horas. Los validadores pueden recibir push por cada reporte pendiente nuevo. Riesgo de demora nocturna en la sección 13. | Final |
| D26 | Población | "Kontur o WorldPop" | Grilla de población modelada. Solo falta elegir entre ambas verificando licencia, fecha, resolución y atribución (P3). | Final (fuente concreta en P3) |
| D27 | Resolución de incidentes | "Derivar y seguir (recomendado)" | Estado nuevo **Derivado**: el incidente validado sigue publicado con la etiqueta "Derivado a &lt;entidad&gt;"; se actualiza con evidencia nueva o vence (Etapa 5, sección 7.3). | Final |
| D28 | Forma de derivar | "Solo etiqueta y enlace" | Se muestra la entidad y su canal oficial. Sin correo automático ni integración. | Final |
| D29 | Incidentes que afectan el ruteo | "Solo las que impiden pasar" | Calle anegada, calle bloqueada, árbol caído y cable caído crean `Bloqueo`. Ampliada por D39: canal desbordado y sumidero tapado crean `Penalizacion`. | Final |
| D30 | Acceso del equipo a la web | "Ambos" | Google o cuenta local, vinculadas a la misma persona. Las cuentas locales siguen funcionando para el módulo de agua. | Final |
| D31 | Vigencia de incidentes | "Según categoría (recomendado)" | Vigencia por defecto configurable por tipo (anegamiento: horas; bloqueo: hasta resolver o 24 h; bache o basura: días o semanas). El validador puede ajustarla. | Final |
| D32 | Operación | "Completo (recomendado)" | Respaldos diarios de SQL Server con prueba de restauración, monitoreo de disponibilidad con alertas, registro de errores y métricas de uso (Etapa 11). | Final |
| D33 | Titular de cuentas Google Play, Firebase y Copernicus | "Luis Janco" | Luis Janco es titular de las tres cuentas. Crearlas queda como tarea (PT-40). Ilse Romero recibe acceso de administradora (D42). | Final |
| D34 | Visibilidad del repositorio | "Privado" | El repositorio se mantiene privado. | Final |
| D35 | Fuente de lluvia | "Open-Meteo (recomendado)" | Pronóstico y lluvia observada solo desde Open-Meteo. Sus condiciones de uso y atribución siguen pendientes (P9). | Final |
| D36 | Aviso de privacidad y condiciones de uso | "Solo nuestro borrador" | El equipo redacta el aviso de privacidad y las condiciones de uso, sin revisión legal. El texto debe describir exactamente lo que hace el sistema (P2; riesgo en la sección 13). | Final |
| D37 | Métricas | "Operativas, sin rastreo (recomendado)" | Solo métricas operativas calculadas con datos propios: reportes por categoría y zona, tiempo hasta validar, tiempo hasta resolver o derivar y rutas pedidas. Sin SDK de analítica de terceros (sin Firebase Analytics). La sección de seguridad de los datos de Play lo declara así. | Final |
| D38 | Lanzamiento en Google Play | "Por etapas (recomendado)" | Prueba cerrada, después prueba abierta, después producción. Las cuentas personales nuevas exigen prueba cerrada; los requisitos exactos de Play quedan **a verificar** contra la política vigente (Etapa 11, PT-48, P14). | Final |
| D39 | Canal desbordado y sumidero tapado en el ruteo | "Penalizar, no bloquear (recomendado)" | Estos dos tipos crean `Penalizacion` (no `Bloqueo`) en los tramos cercanos al validarse. | Final |
| D40 | Rutas en el mapa web público | "Solo con Google" | Pedir rutas en la web exige iniciar sesión con Google. El mapa se ve sin sesión. En la web no se reporta. | Final |
| D41 | Vigencias por defecto | "Usar las propuestas y ajustar con datos" | Se usan los valores propuestos de la sección 3.1 y se recalibran con el tiempo observado hasta resolver por tipo (PT-49). | Final |
| D42 | Acceso compartido a las cuentas | "Sí (recomendado)" | Ilse Romero recibe acceso de administradora en Play Console, Firebase y Google Cloud donde la plataforma lo permita. | Final |
| D43 | Motor geoespacial | "Me parece perfecto! incorporalo y diseña el diagrama de arquitectura y despligue en html por favor" | Motor geoespacial único en Rust en `engine/` (workspace de Cargo): `alerta-core` (grafo vial CSR compacto, Dijkstra y A* con `Bloqueo`/`Penalizacion` acotados en el tiempo y `SinRuta` explícito, Dijkstra multiorigen para accesibilidad por hexágono H3 con `h3o`, ajuste a la red con R-tree `rstar` midiendo en UTM 20S EPSG:32720, Gi* y DBSCAN) y `alerta-build` (CLI que lee el `.osm.pbf` de Geofabrik, recorta al área metropolitana, parte vías en nodos OSM compartidos, carga las tablas `RedVial` y escribe el archivo de grafo versionado con la fecha de la instantánea OSM, P7). Enlaces: .NET por biblioteca nativa con ABI C generada por `csbindgen` (P/Invoke), web por WebAssembly (`wasm-bindgen`/`wasm-pack`), Android por UniFFI a Kotlin para ruteo sin conexión de cuadrillas. Reemplaza el grafo .NET de D10. Diagramas: `design/alerta-crucena-arquitectura/01-arquitectura.html` y `02-despliegue.html`. | Final |

### 2.2 Pendientes

Ninguno bloquea el inicio (Etapa 0). Cada uno indica la etapa que sí bloquea.

| # | Pendiente | Bloquea | Nota |
|---|---|---|---|
| P2 | Redactar el borrador propio del aviso de privacidad y de las condiciones de uso (D36, sin revisión legal) | Etapa 11 (y el modo producción de OAuth en la Etapa 3) | Debe describir exactamente lo que hace el sistema: cuenta de Google, ubicación, fotos borradas a los 90 días, notificaciones push, métricas operativas sin rastreo, vínculo del incidente con la cuenta y eliminación de cuenta. |
| P3 | Elegir entre Kontur Population y WorldPop (D26) | Etapa 9 | Solo verificar licencia, fecha, resolución y atribución de cada una y elegir. |
| P7 | Fecha de la instantánea OSM que usa hoy OSRM | Etapa 4 | Leerla del log de `osrm-prepare` en Coolify o del volumen `osrm-data`, sin tocar el código. |
| P9 | Condiciones de uso de Open-Meteo para un servicio público (fuente única, D35) | Etapa 9 | Revisar límites y atribución. |
| P10 | Contacto institucional (alcaldía, SEARPI, bomberos) | Nada | Opcional; se retoma cuando el sistema esté publicado. |
| P12 | Entidad responsable y canal oficial de cada tipo de incidente (catálogo de la sección 3) | Etapa 5 (estado Derivado) | Todo marcado **a verificar** hasta confirmarlo con fuentes oficiales. |
| P13 | Números de emergencia que muestra la categoría Riesgo | Etapa 6 | **A verificar** con fuentes oficiales antes de publicar. |
| P14 | Requisitos vigentes de Google Play para lanzar por etapas con una cuenta personal nueva (D38) | Etapa 11 | **A verificar** contra la política vigente: cantidad de testers y duración de la prueba cerrada. |

**Cerrados el 2026-12-08:** P1 (dominios, D22; el ajuste de `CORS_ORIGINS` y `CORS_ALLOWED_ORIGINS` pasa a PT-36 y Etapa 11), P4, P5 y P11 (titular Luis Janco, D33; crear las cuentas es PT-40), P6 (D12 final) y P8 (D30).

---

## 3. Alcance por niveles

| Nivel | Contenido | Prioridad |
|---|---|---|
| **1. Núcleo** | Red vial de toda Santa Cruz, identidad con Google, reporte ciudadano por categorías, validación humana, derivación, asociación incidente–tramo, ruteo híbrido con restricciones temporales calculado por el motor Rust `alerta-core` (D43) y mapa web público de solo lectura | **Imprescindible** |
| **2. Ciclo operativo** | Tiempo real, cuadrillas de drenaje en la app, notificaciones por zona, retención, accesibilidad a servicios de emergencia, ruteo sin conexión para cuadrillas en Android (motor Rust por UniFFI) y operación (respaldos, monitoreo, registro de errores, métricas) | **Imprescindible** |
| **3. Análisis avanzado** | Susceptibilidad a anegamiento, concentración de reportes, alertas por pronóstico de lluvia, Sentinel-2 y Sentinel-1, y simulación de escenarios en el navegador (motor Rust en WebAssembly recalcula rutas y accesibilidad de toda la ciudad en la Mesa de escenarios) | Diferenciador |

**Fuera de alcance:** navegación giro a giro, simulación hidráulica, restricciones de giro, app para iPhone (el iPhone solo consulta el mapa web), reporte desde la web, envío automático a entidades, integración con WhatsApp, inteligencia artificial generativa, otras ciudades y **cualquier cambio en `map-server/`** (incluye generar tiles propios, estilos nuevos, Planetiler, Nominatim, relieve y mapa base satelital).

### 3.1 Catálogo de categorías de incidente (D23, D29, D31, D39, D41)

Vigencias por defecto: **propuesta configurable** (D31); se usan tal cual al inicio y se recalibran con el tiempo observado hasta resolver por tipo (D41, PT-49). El validador puede ajustarlas por incidente. Entidad responsable típica y canal oficial: **a verificar** (P12). "Sí (bloqueo)" crea `Bloqueo` (D29); "Sí (penalización)" crea `Penalizacion` en los tramos cercanos (D39); "No" no crea restricciones.

| Categoría | Tipo | ¿Afecta ruteo? | Vigencia por defecto (propuesta configurable) | Entidad responsable típica |
|---|---|---|---|---|
| Agua y drenaje | Calle anegada | Sí (bloqueo) | Horas (propuesta: 6 h) | A verificar |
| Agua y drenaje | Sumidero tapado | Sí (penalización) | Días (propuesta: 7 d) | A verificar |
| Agua y drenaje | Canal desbordado | Sí (penalización) | Horas (propuesta: 12 h) | A verificar |
| Agua y drenaje | Fuga de agua | No | Días (propuesta: 3 d) | A verificar |
| Tránsito y vías | Calle bloqueada | Sí (bloqueo) | Hasta resolver o 24 h | A verificar |
| Tránsito y vías | Bache | No | Semanas (propuesta: 30 d) | A verificar |
| Tránsito y vías | Semáforo apagado | No | Horas (propuesta: 24 h) | A verificar |
| Tránsito y vías | Obra sin señalizar | No | Días (propuesta: 7 d) | A verificar |
| Servicios y limpieza | Basura acumulada | No | Días (propuesta: 7 d) | A verificar |
| Servicios y limpieza | Microbasural | No | Semanas (propuesta: 30 d) | A verificar |
| Servicios y limpieza | Alumbrado apagado | No | Días (propuesta: 14 d) | A verificar |
| Servicios y limpieza | Árbol caído | Sí (bloqueo) | Hasta resolver o 24 h | A verificar |
| Riesgo | Cable caído | Sí (bloqueo) | Hasta resolver o 24 h | A verificar |
| Riesgo | Incendio de pastizal o basura | No | Horas (propuesta: 6 h) | A verificar |
| Riesgo | Poste en riesgo | No | Días (propuesta: 7 d) | A verificar |

Reglas:

- La categoría **Riesgo** muestra, antes de enviar, un aviso de seguridad y los números de emergencia (números **a verificar**, P13). Copia propuesta: "Si hay peligro inmediato, alejate y llamá a emergencias. Después reportá acá."
- El análisis específico de anegamiento (E9.3 susceptibilidad, Sentinel-1 en la Etapa 10, E9.4 alertas de lluvia) usa solo la categoría Agua y drenaje. Las demás categorías usan concentración Gi* y agrupamiento (E9.2) y, si afectan el ruteo, accesibilidad (E9.1).
- Los valores en horas o días marcados "propuesta" son puntos de partida, no cifras medidas.

---

## 4. Estado actual que condiciona el plan

Revisado sobre `HEAD` (`9d611c6`). Las rutas son relativas a la raíz.

### 4.1 Repositorio

| Área | Estado en `HEAD` | Implicancia |
|---|---|---|
| Mapas web | Leaflet en `MapPage`, `AssignmentPage` y `MonitoringPage`; MapLibre solo en `Map3D.tsx` | Unificar en MapLibre GL JS con los estilos de `maps.devhooh.com`. |
| Mapas base externos | `tile.openstreetmap.org` (`MapPage.tsx:57`, `AssignmentPage.tsx:143`, `MonitoringPage.tsx:326`), OpenTopoMap y Esri (`MapPage.tsx:58-59`), relieve de AWS (`map3dStyle.ts:17`) | Se reemplazan por `maps.devhooh.com`. OpenTopoMap, Esri y el relieve de AWS se quitan sin reemplazo. |
| Android | App GeoIT Operaciones (`mobile/app`, cortes y reconexiones de San Ignacio); sin librería de mapas | No se modifica. Alerta Cruceña es un proyecto Android aparte en `alerta-crusena/` (Etapa 6). |
| Red vial | `dbo.Vias` de San Ignacio, sin sentido de circulación; nodos por coordenadas redondeadas | Grafo nuevo desde nodos OSM de Santa Cruz, en tablas propias. |
| Asignaciones | `TipoAsignacion` restringido a `Corte` y `Reconexion` | Cuadrillas de drenaje en tablas nuevas. |
| Tiempo real | No existe | Agregar SignalR. |
| Despliegue | Un recurso de Compose con `secret-init`, `sqlserver` (SQL Server Express persistente), `init` (arranque seguro y cuenta `sig-admin`), `api` y `frontend` (commits `392796f`, `9d611c6`). Dominios por defecto: `sig.devhooh.com` y `api-sig.devhooh.com` (`compose.yaml:70`, `compose.yaml:81`). Evidencias en el volumen `sig-evidence-data` (`compose.yaml:64`) | Los servicios nuevos se agregan a este recurso. |
| Integración continua | No hay `.github/workflows` | Crearla en la Etapa 1. |
| Pruebas | 13 archivos de pruebas en backend, 14 en frontend y 1 en mobile; además `backend/scripts/test-container-secrets.sh` | Ejecutarlas en la Etapa 0 y registrar el resultado. |

### 4.2 Servidor de mapas (`maps.devhooh.com`)

Se consume como servicio externo. **No se modifica** (D11).

| Servicio | Ruta | Detalle |
|---|---|---|
| Mapa base vectorial | `/tiles/bolivia.pmtiles` | Esquema OpenMapTiles 3.x, zoom 0–14, copia de noviembre generada fuera del proyecto. |
| Estilos | `/styles/bright.json`, `/styles/dark.json` | Fuentes y sprites bajo `/tiles/`. |
| Ruteo | `/osrm/route/v1/driving/...` | OSRM, perfil auto, algoritmo MLD. Límite: 10 solicitudes/s por IP (ráfaga 20). |
| Búsqueda | `/photon/api`, `/photon/reverse` | Photon. Límite: 20 solicitudes/s por IP (ráfaga 40). |
| Acceso | Solo `GET`, `HEAD` y `OPTIONS` | CORS según `CORS_ORIGINS`. Estado en `/health`. |

**Límites conocidos**

- Detalle hasta zoom 14; por encima, el mapa se amplía sin detalle nuevo.
- Faltan íconos de puntos de interés en el sprite; esos lugares se ven sin ícono.
- El mapa base es una copia de noviembre; OSRM y Photon se regeneran aparte. Son instantáneas distintas (sección 5.2).
- Sin imagen satelital, relieve ni sombreado.
- Atribución obligatoria: **"© OpenStreetMap contributors"** y **"© OpenMapTiles"**.

### 4.3 Seguridad: hallazgos de la auditoría en `HEAD`

Los 7 hallazgos siguen **vigentes**. Dos cambiaron de contexto, no de fondo.

| # | Hallazgo | Estado | Evidencia en `HEAD` |
|---|---|---|---|
| S1 | `/api/mobile/ejecutar-corte` no verifica que la tarea pertenezca al operador | Vigente | El handler no recibe la identidad (`backend/VisorDatosSig.Api/Program.cs:612`); la consulta filtra solo por `IdAsignacionDetalle` (`Application/Services/TrackingAndExecutionService.cs:170-189`). |
| S2 | Evidencias con cualquier extensión, servidas públicamente | Vigente; **cambió**: ahora persisten en un volumen | Extensión tomada del nombre del archivo (`Program.cs:649-654`); `/uploads` servido como estático sin autorización (`Program.cs:187-193`); volumen `sig-evidence-data` (`compose.yaml:64`). |
| S3 | `ex.Message` de SQL en respuestas de asignaciones | Vigente | `Program.cs:513`, `:524`, `:539`, `:549`, `:559`. Los endpoints móviles ya responden con mensajes genéricos. |
| S4 | CORS acepta cualquier `localhost` con credenciales | Vigente; **cambió**: los orígenes de producción ahora son configurables | `localhost` y `127.0.0.1` aceptados siempre (`Program.cs:118`) con `AllowCredentials` (`Program.cs:124`); orígenes desde `CORS_ALLOWED_ORIGINS` (`Program.cs:106-110`). La lógica de cookies aún nombra los dominios viejos `visordatossig.devhooh.com` (`Program.cs:218-219`). |
| S5 | Antiforgery deshabilitado en endpoints que modifican datos | Vigente | `.DisableAntiforgery()` en `Program.cs:311`, `:338`, `:423` y `:663`. |
| S6 | Android permite HTTP sin cifrar | Vigente | `android:usesCleartextTraffic="true"` (`mobile/app/src/main/AndroidManifest.xml:26`). |
| S7 | `chmod -R 777` y contenedor como root | Vigente | `backend/Dockerfile:22`; sin directiva `USER`. Ojo: `backend/container-entrypoint.sh` exige permisos `400`/`600` en los secretos, así que el cambio de usuario debe coordinarse con su propietario. |

---

## 5. Arquitectura objetivo

Diagramas navegables en HTML (D43): arquitectura en `design/alerta-crucena-arquitectura/01-arquitectura.html` y despliegue en `design/alerta-crucena-arquitectura/02-despliegue.html`. El diagrama de abajo es el resumen versionado junto al plan.

```mermaid
flowchart LR
    subgraph Clientes
        APP[App Android Alerta Cruceña<br/>Ciudadano · Validador · Cuadrilla · Admin<br/>alerta-core vía UniFFI: ruteo sin conexión]
        WEB[Panel del equipo<br/>alerta.devhooh.com/panel<br/>Sala de situación · Mesa de escenarios · Modo feria<br/>alerta-core en WebAssembly]
        PUB[Mapa web público de solo lectura<br/>alerta.devhooh.com: mapa, aviso de privacidad]
        OPS[App GeoIT Operaciones<br/>sin cambios]
    end

    subgraph MAPS[maps.devhooh.com · no se modifica]
        NGX[nginx]
        PMT[(PMTiles, estilos,<br/>sprites y fuentes)]
        OSRM[OSRM<br/>perfil auto]
        PHO[Photon<br/>búsqueda]
    end

    subgraph SIG[Recurso Compose del SIG]
        API[API ASP.NET Core<br/>api-alerta.devhooh.com<br/>REST + SignalR]
        CORE[alerta-core Rust<br/>biblioteca nativa linux-x64<br/>P/Invoke con csbindgen]
        GRAPH[(Archivo de grafo versionado<br/>CSR + fecha OSM)]
        DB[(SQL Server Express<br/>geometry SRID 4326)]
        FILES[(Fotos privadas<br/>retención 90 días)]
        FE[Frontend web]
    end

    subgraph Externos
        GOO[Google Sign-In<br/>ID token]
        FCM[Firebase Cloud Messaging]
        METEO[Open-Meteo<br/>pronóstico y lluvia observada]
        MON[Monitoreo de disponibilidad<br/>y registro de errores]
    end

    subgraph Offline[Procesamiento fuera de línea · analysis/]
        ETL[alerta-build Rust CLI<br/>.osm.pbf Geofabrik, mismo extracto que OSRM]
        PY[Python: susceptibilidad,<br/>Sentinel-2 y Sentinel-1]
    end

    APP & WEB & PUB --> NGX
    NGX --> PMT & OSRM & PHO
    APP & WEB & PUB & OPS --> API
    APP --> GOO
    API --> GOO
    API --> DB & FILES
    API --> FCM --> APP
    METEO --> API
    API --> CORE --> GRAPH
    ETL --> DB & GRAPH
    GRAPH -. descarga con sesión .-> APP & WEB
    PY --> DB
    PY -. PMTiles raster con upload-data.sh, sin --delete .-> PMT
    MON -.-> API & PUB
```

### 5.1 Principios

1. **Un solo motor cartográfico:** MapLibre GL JS en la web y MapLibre Native en Android, con los estilos de `maps.devhooh.com`.
2. **El servidor es la autoridad:** permisos, roles, validación y pertenencia se comprueban en la API.
3. **Todo es real:** producción no contiene datos de demostración. Los datos simulados viven solo en pruebas y prototipos.
4. **El servidor de mapas no se toca:** lo que se suma ahí son archivos de datos o variables de entorno, nunca código.
5. **El módulo de agua no se toca:** las funciones nuevas usan tablas, endpoints y app propios.
6. **El procesamiento pesado se hace fuera de línea:** satélite, susceptibilidad e importación OSM; en vivo solo ruteo, accesibilidad, tiempo real y notificaciones.
7. **Nada se publica sin revisión humana (D25):** el mapa público solo muestra incidentes validados o derivados.
8. **Solo lo que impide o dificulta pasar afecta el ruteo:** calle anegada, calle bloqueada, árbol caído y cable caído bloquean (D29); canal desbordado y sumidero tapado penalizan (D39).
9. **Reportar solo desde Android, consultar desde cualquier navegador (D24); pedir rutas en la web requiere Google (D40).**
10. **Sin rastreo (D37):** métricas operativas calculadas con datos propios; ningún SDK de analítica de terceros.
11. **Un solo motor geoespacial en Rust para API, navegador y Android (D43):** `alerta-core` se compila para la API (biblioteca nativa con `csbindgen`), para el navegador (WebAssembly con `wasm-bindgen`) y para Android (UniFFI). Los mismos casos dan resultados idénticos en los tres destinos (pruebas de equivalencia). Donde Rust no es la mejor herramienta no se usa: satélite en Python/GDAL/rasterio, interfaz Android en Kotlin/Compose, endpoints, autenticación y tiempo real en .NET/SignalR, ruteo normal y búsqueda en OSRM/Photon.

### 5.2 Ruteo híbrido: qué motor atiende cada solicitud

| Solicitud | Motor | Motivo |
|---|---|---|
| Ajustar un punto GPS o tocado a la calle para mostrarlo | OSRM `/nearest` (desde el cliente) | Respuesta inmediata, sin carga en la API. |
| Asociar un incidente a tramos y crear restricciones | Motor Rust `alerta-core` desde la API (D43) | Las restricciones viven en `RedVialTramos`; OSRM no expone identificadores de tramo propios. |
| Ruta normal (A → B) | OSRM `/route` (desde el cliente) | Rápido y sin estado. |
| Ruta cuando una restricción vigente afecta el trayecto | Motor Rust `alerta-core` desde la API | `Bloqueo` y `Penalizacion` con vigencia; `SinRuta` explícito. |
| Accesibilidad publicada | Motor Rust `alerta-core` desde la API | Dijkstra multiorigen sobre toda la ciudad, agregado por hexágono H3 (`h3o`). |
| Escenarios en la Mesa de escenarios | Motor Rust en WebAssembly, en el navegador | Recálculo en vivo de rutas y accesibilidad de toda la ciudad sin ida y vuelta a la API; el escenario confirmado se guarda por la API. |
| Ruta de cuadrilla con señal | La misma regla que la ruta ciudadana | Un solo comportamiento. |
| Ruta de cuadrilla sin señal | Motor Rust por UniFFI en Android | La app usa el archivo de grafo y las restricciones vigentes descargados con conexión, y recalcula evitando tramos anegados. |

**Flujo de una ruta**

0. En la web, la opción de ruta solo aparece con sesión de Google iniciada (D40); en la app siempre hay sesión.
1. El cliente pide la ruta a OSRM directamente, para que el límite por IP se aplique a cada dispositivo y no a la API entera.
2. El cliente envía origen, destino y la geometría obtenida a `POST /api/rutas`.
3. La API verifica si la geometría cruza algún tramo con restricción vigente (con una tolerancia configurable).
   - No cruza: responde `motor: "osrm"` y la ruta queda confirmada.
   - Cruza: calcula con el motor propio (`alerta-core`) y responde `motor: "grafo"` con la ruta, o `SinRuta`.
4. Si OSRM no responde (502 o 429), el cliente llama a la API solo con origen y destino, y la API usa el motor propio.
5. Si la app de cuadrilla no tiene red, calcula en el dispositivo con `alerta-core` (UniFFI), el archivo de grafo y la última copia de restricciones vigentes; la ruta indica la hora de esa copia.

**Misma instantánea OSM**

- OSRM se construye con el extracto de Bolivia de Geofabrik; `alerta-build` lee el **mismo extracto**, lo recorta al área metropolitana, parte las vías en nodos OSM compartidos, carga `RedVial*` y escribe el archivo de grafo versionado con la fecha del extracto.
- La fecha del extracto se registra en `InstantaneasOsm` (sección 7.1) para OSRM y para el grafo; `alerta-build` la compara con la de OSRM (P7) y las respuestas de ruta la devuelven.
- Si las fechas no coinciden, la verificación del paso 3 puede fallar. Cuando se regenere OSRM (ajuste operativo `MAP_FORCE_REBUILD`, a confirmar con quien opera el servidor), se reimporta el grafo con el extracto del mismo día.
- El mapa base (copia de noviembre) es una tercera instantánea. Solo se usa para mostrar; no participa en el ruteo.

### 5.3 Identidad y roles

| Rol | Quién | Puede |
|---|---|---|
| Público anónimo | Cualquier persona en un navegador | Consultar el mapa web público de solo lectura (D24). No reporta ni pide rutas. |
| Ciudadano en la web | Cualquier persona que inicia sesión con Google en `alerta.devhooh.com` | Ver el mapa y pedir rutas (D40). No reporta. |
| Ciudadano | Cualquier persona con cuenta de Google | Reportar, seguir sus reportes, pedir rutas, guardar lugares, recibir avisos, eliminar su cuenta. |
| Validador | Equipo (asignado por un administrador) | Ver fotos, validar, rechazar, fusionar, derivar, ajustar la vigencia y resolver incidentes. Puede recibir push por cada reporte pendiente nuevo. |
| Cuadrilla | Equipo (asignado por un administrador) | Ver y ejecutar sus órdenes, con foto y GPS. |
| Administrador | Equipo | Asignar roles, suspender cuentas, ver auditoría. |

- La app obtiene el ID token de Google y lo envía a `POST /api/auth/google`. La API valida firma, emisor, audiencia y vencimiento, y emite su propio token.
- Los límites de envío se aplican por cuenta.
- La web pública usa Google Sign-In para la web con el mismo `POST /api/auth/google`; el cliente web es otra audiencia permitida del mismo proyecto de Google Cloud (D40).
- Las cuentas de Alerta Cruceña viven en tablas propias (sección 7.2); las cuentas locales del módulo de agua siguen igual.
- El equipo entra al panel con Google o con su cuenta local; ambas se vinculan a la misma persona (D30).

---

## 6. Etapas e hitos

Cada etapa se cierra cuando sus criterios se **observan**, no cuando el código está escrito. No hay estimaciones de tiempo. Cualquier persona toma el siguiente paquete libre cuyas dependencias estén cerradas (sección 10).

```mermaid
flowchart TD
    E0[E0 Preparación] --> E1[E1 Seguridad y CI]
    E0 --> E2[E2 Mapa base desde maps.devhooh.com]
    E0 --> E4b[E4b Motor geoespacial en Rust]
    E0 & E4b --> E4[E4 Red vial y ruteo híbrido]
    E1 --> E3[E3 Identidad y roles]
    E1 & E3 & E4 --> E5[E5 Incidentes, validación y tiempo real]
    E2 & E3 & E5 --> E6[E6 App Android Alerta Cruceña]
    E4b & E5 & E6 --> E7[E7 Cuadrillas de drenaje]
    E5 & E6 --> E8[E8 Notificaciones y retención]
    E4 & E4b & E5 --> E9[E9 Análisis espacial]
    E2 --> E10[E10 Teledetección]
    E3 & E6 & E8 --> E11[E11 Publicación y operación]
    E7 & E9 & E10 & E11 --> E12[E12 Integración y evidencia]
    E12 --> E13[E13 Presentación en feria]
```

| Hito | Se alcanza cuando cierran | Qué demuestra |
|---|---|---|
| H1 Cimientos | E1, E2, E3 | Sistema seguro, mapa propio en la web y acceso con Google. |
| H2 Ruteo con restricciones | E4b, E4 | Un solo motor Rust probado en .NET, navegador y Android; rutas en toda la ciudad que respetan bloqueos vigentes. |
| H3 Ciclo ciudadano real | E5, E6 | Un reporte real se valida y cambia las rutas. |
| H4 Ciclo operativo | E7, E8 | Una cuadrilla resuelve el incidente; los avisos llegan por zona. |
| H5 Análisis | E9, E10 | Accesibilidad, susceptibilidad y capas satelitales con fuente. |
| H6 Publicado | E11 | App en Google Play, mapa web público con aviso de privacidad, respaldos probados y monitoreo activo. |
| H7 Evidencia | E12 | Matriz de validación con resultados observados. |
| Feria | E13 | Presentación con el sistema en producción. |

### Etapa 0 — Preparación

Depende de: nada.

- Ejecutar las suites actuales sobre `HEAD` (`dotnet test`, `npm test -- --run`, `./gradlew test`, `backend/scripts/test-container-secrets.sh`) y registrar qué pasa y qué falla.
- Definir el **contrato de datos de la red vial** (sección 7.1).
- Registrar la fecha de la instantánea OSM de OSRM (P7).
- Acordar las reglas de desarrollo con IA y la plantilla de PR (sección 11).
- Redactar el **protocolo de evento de lluvia** (sección 9): la temporada de lluvias es noviembre–marzo.

**Aceptación**
- [ ] Resultado de las suites actuales documentado.
- [ ] Contrato de la red vial aprobado por ambos.
- [ ] Fecha de la instantánea OSM de OSRM registrada.

### Etapa 1 — Seguridad y CI

Depende de: E0.

| Hallazgo (sección 4.3) | Corrección | Criterio de aceptación |
|---|---|---|
| S1 IDOR en `ejecutar-corte` | Pasar la identidad al servicio y filtrar por usuario y asignación | Prueba: un operador no puede ejecutar una tarea ajena; recibe 403/404 y los datos quedan sin cambios. |
| S2 Evidencias públicas | Lista blanca (JPEG, PNG, WebP), verificación del contenido, eliminación de EXIF y descarga por endpoint autorizado; quitar el estático `/uploads` | Prueba: HTML o SVG rechazados; una foto sin sesión no se descarga. |
| S3 `ex.Message` de SQL | Mensaje genérico; el detalle solo en el log | Prueba: la respuesta no contiene texto de SQL. |
| S4 CORS con `localhost` | `localhost` solo en desarrollo; orígenes explícitos por entorno; dominios de cookies actualizados | Prueba de orígenes permitidos y rechazados en producción. |
| S5 Antiforgery | Revisar SameSite y antiforgery por endpoint | Pruebas de solicitudes cruzadas. |
| S6 HTTP sin cifrar | `network_security_config` solo para desarrollo | La build de release rechaza HTTP. |
| S7 `chmod 777` y root | Usuario sin privilegios, permisos mínimos y secretos legibles por ese usuario | El contenedor corre sin root y la API sigue leyendo sus secretos. |

También:
- Integración continua con GitHub Actions: backend, frontend, build web y pruebas unitarias Android de ambas apps.
- Pruebas de integración con SQL Server en contenedor (Testcontainers) para los servicios nuevos.

**Aceptación**
- [ ] Las 7 pruebas anteriores pasan en CI.
- [ ] CI bloquea el merge si falla.

### Etapa 2 — Mapa base desde `maps.devhooh.com`

Depende de: E0. **No incluye cambios en `map-server/`.**

| Tarea | Detalle |
|---|---|
| Migrar la web a MapLibre | `MapPage`, `AssignmentPage` y `MonitoringPage` pasan de Leaflet a MapLibre GL JS con el protocolo `pmtiles`. |
| Estilos | `bright.json` para operación y `dark.json` para el Modo feria. |
| Búsqueda de direcciones | Photon (`/photon/api` y `/photon/reverse`) con espera mientras se escribe, para respetar el límite por IP. |
| Quitar servicios externos | `tile.openstreetmap.org`, OpenTopoMap, Esri y el relieve de AWS. `Map3D` pierde el relieve. |
| Atribución | "© OpenStreetMap contributors" y "© OpenMapTiles", visibles en web y app. |
| CORS del servidor de mapas | Agregar `https://alerta.devhooh.com` (mapa público y panel `/panel`) a `CORS_ORIGINS` solo si no está en `*`; primero leer el valor actual. **Es configuración de entorno en Coolify, no código** (dominios confirmados en D22). La app Android no necesita CORS. |

**Aceptación**
- [ ] La pestaña de red del navegador muestra solo `maps.devhooh.com` para mapas, búsqueda y rutas normales.
- [ ] Ninguna página pide recursos a `tile.openstreetmap.org`, OpenTopoMap, Esri ni AWS.
- [ ] La atribución es visible.
- [ ] Sobre zoom 14 el mapa se amplía sin errores.

### Etapa 3 — Identidad y roles

Depende de: E1.

- Proyecto de Google Cloud con pantalla de consentimiento (nombre de la app, dominio y enlace al aviso de privacidad).
- `POST /api/auth/google`: valida el ID token y crea o vincula la cuenta.
- Acceso del equipo al panel con Google o cuenta local, vinculadas a la misma persona (D30). Las cuentas locales siguen funcionando para el módulo de agua.
- Roles por cuenta y asignación desde administración.
- `CORS_ALLOWED_ORIGINS` de la API en producción: solo `https://alerta.devhooh.com` (D22).
- Límites de envío por cuenta.
- Eliminación de cuenta desde la app y desde la web (requisito de Google Play).
- Borrador propio del aviso de privacidad y de las condiciones de uso, sin revisión legal (P2, D36).
- Google Sign-In también en la web pública, solo para pedir rutas (D40).

**Aceptación**
- [ ] Un token de otra audiencia, vencido o con firma inválida se rechaza.
- [ ] Un ciudadano no puede validar ni ver fotos.
- [ ] Solo un administrador asigna roles.
- [ ] Una persona del equipo entra con Google o con su cuenta local y obtiene los mismos roles; la cuenta local sigue entrando al módulo de agua.
- [ ] Eliminar la cuenta desvincula y anonimiza sus reportes y borra sus lugares y dispositivos.

### Etapa 4b — Motor geoespacial en Rust

Depende de: E0. La Etapa 4 (ruteo), la Etapa 7 (ruteo sin conexión de cuadrillas) y la Etapa 9 (accesibilidad, Gi*, DBSCAN y Mesa de escenarios) dependen de esta (D43). Se numera 4b para no renumerar las etapas existentes.

| Pieza | Contenido |
|---|---|
| Workspace | `engine/` como workspace de Cargo con `alerta-core`, `alerta-build` y los crates de enlace (`alerta-ffi`, `alerta-wasm`, `alerta-uniffi`). |
| `alerta-core` (biblioteca) | Grafo vial CSR compacto (sentido, clase de vía, velocidad); Dijkstra y A* con `Bloqueo` y `Penalizacion` acotados en el tiempo y `SinRuta` explícito; Dijkstra multiorigen para accesibilidad por hexágono H3 (`h3o`); ajuste a la red con R-tree (`rstar`) midiendo en UTM 20S (EPSG:32720); Gi* y DBSCAN. |
| `alerta-build` (CLI) | Lee el `.osm.pbf` de Bolivia de Geofabrik, recorta al área metropolitana, parte vías en nodos OSM compartidos, carga `RedVial*`, `Servicios` y `RedDrenaje` en SQL Server y escribe el archivo de grafo versionado con la fecha de la instantánea OSM; compara esa fecha con la de OSRM (P7) y avisa si difieren. |
| Enlace .NET | Biblioteca nativa con ABI C generada por `csbindgen` y llamada por P/Invoke desde la API; se empaqueta en la imagen linux-x64 de la API. |
| Enlace web | Paquete WebAssembly con `wasm-bindgen`/`wasm-pack`, cargado por el panel para recalcular en vivo rutas y accesibilidad de toda la ciudad en la Mesa de escenarios. |
| Enlace Android | UniFFI a Kotlin; la app descarga con conexión el archivo de grafo y las restricciones vigentes y recalcula sin señal evitando tramos anegados (modo Cuadrilla). |
| Calidad | Pruebas de propiedades con `proptest` (una ruta nunca cruza un tramo bloqueado; una penalización nunca produce `SinRuta`), fuzzing con `cargo-fuzz` del lector OSM, benchmarks con `criterion` en CI y suite de equivalencia entre destinos (los mismos casos dan resultados idénticos en .NET, WASM y Android). |
| CI | Compila Rust para linux-x64 (contenedor de la API), `wasm32-unknown-unknown` y las ABI de Android con `cargo-ndk`; corre pruebas, propiedades, benchmarks y equivalencia. |

**No se hace en Rust:** procesamiento satelital (Python con GDAL y rasterio), interfaz Android (Kotlin y Compose), endpoints, autenticación y tiempo real (.NET y SignalR), ruteo normal y búsqueda (OSRM y Photon en `maps.devhooh.com`).

**Aceptación**
- [ ] `alerta-build` genera el archivo de grafo de toda Santa Cruz con la fecha OSM y la registra en `InstantaneasOsm`; la fecha coincide con la de OSRM o el desfase queda informado (V42).
- [ ] Las pruebas de propiedades pasan en CI (V41) y el fuzzing del lector OSM corre sin fallas en su tiempo asignado.
- [ ] La suite de equivalencia da resultados idénticos en .NET, WASM y Android (V38).
- [ ] Los benchmarks de `criterion` corren en CI y sus resultados quedan registrados.
- [ ] CI produce los artefactos linux-x64, `wasm32-unknown-unknown` y Android (`arm64-v8a`, `armeabi-v7a`, `x86_64`).

### Etapa 4 — Red vial de Santa Cruz y ruteo híbrido

Depende de: E0 y E4b (el motor y el importador son los de la Etapa 4b, D43).

#### E4.1 Importación OSM

- Usar el **mismo extracto de Geofabrik que OSRM** (sección 5.2) y recortarlo al área metropolitana con `osmium`.
- Filtrar vías transitables por `highway`.
- **Partir cada vía en los nodos compartidos.** Dos calles que se cruzan comparten un nodo; un puente o túnel no comparte nodos con la calle de abajo.
- Conservar `oneway`, `highway`, `maxspeed`, `bridge`, `tunnel`, `layer` y `name`.
- Importar servicios de emergencia (`amenity=hospital|clinic|fire_station|police`) y la red de drenaje (`waterway=canal|drain|ditch`).
- Cargar en tablas nuevas (sección 7). `dbo.Vias` queda intacta.
- Herramienta: `alerta-build` (Rust, Etapa 4b) lee el `.osm.pbf`, carga las tablas en SQL Server y escribe el archivo de grafo versionado. El análisis en Python lee las tablas cargadas, no vuelve a importar OSM.

#### E4.2 Grafo propio (motor Rust) y elección de motor

| Tema | Decisión |
|---|---|
| Rol | Rutas con restricciones vigentes, asociación a tramos y accesibilidad. El resto lo atiende OSRM (sección 5.2). |
| Peso | Tiempo = longitud / velocidad según la clase de vía (tabla configurable); la distancia se informa aparte. |
| Sentido | Respetar `oneway` (aristas dirigidas). |
| Restricción por incidente | `Bloqueo` elimina la arista; `Penalizacion` multiplica su costo; ambas con vigencia desde–hasta. |
| Ajuste a la red | Proyección del punto al tramo en UTM 20S (EPSG:32720), no en grados. |
| Sin camino | Respuesta explícita `SinRuta`, sin unir puntos con líneas rectas. |
| Distancia reportada | Incluir los tramos de acceso al principio y al final. |
| Implementación | `alerta-core` (Rust) cargado por la API como biblioteca nativa con ABI C generada por `csbindgen` (P/Invoke). Reemplaza el grafo .NET previsto en D10 (D43). |
| Rendimiento | Grafo CSR en memoria con invalidación cuando cambia una restricción. Tiempo de respuesta en toda la ciudad: **medir y registrar** con `criterion` y desde la API; la meta se fija con la primera medición. |

**Aceptación**
- [ ] Pruebas: un cruce intermedio conecta; un puente no conecta con la calle de abajo; una calle de sentido único no se recorre al revés.
- [ ] Pruebas: un bloqueo vigente desvía la ruta; uno vencido ya no la afecta; sin alternativa se devuelve `SinRuta`.
- [ ] Prueba: una ruta OSRM que cruza un tramo bloqueado se reemplaza por la del grafo.
- [ ] La API llama a `alerta-core` por P/Invoke desde el contenedor linux-x64 y las pruebas de equivalencia .NET pasan (V38).
- [ ] La fecha de instantánea del grafo coincide con la de OSRM.
- [ ] Rutas de referencia en Plan 3000 revisadas en campo y contra el mapa.
- [ ] Tiempo de respuesta medido en toda la ciudad y registrado.

### Etapa 5 — Incidentes, validación y tiempo real

Depende de: E1, E3, E4.

```mermaid
stateDiagram-v2
    [*] --> Pendiente: reporte ciudadano con cuenta
    Pendiente --> Validado: validador asocia tramos y vigencia
    Pendiente --> Rechazado: falso, duplicado o fuera del área
    Pendiente --> Fusionado: mismo incidente que otro
    Validado --> Derivado: validador elige la entidad responsable
    Derivado --> Derivado: evidencia nueva actualiza el incidente
    Validado --> Resuelto: cuadrilla o validador
    Derivado --> Resuelto: evidencia de solución
    Validado --> Expirado: vence la vigencia
    Derivado --> Expirado: vence la vigencia
    Resuelto --> [*]
    Expirado --> [*]
    Rechazado --> [*]
```

- La validación crea `Bloqueo` para calle anegada, calle bloqueada, árbol caído y cable caído (D29) y `Penalizacion` en los tramos cercanos para canal desbordado y sumidero tapado (D39; radio y factor configurables). Los demás tipos no crean restricciones. Resolver o expirar las desactiva. Derivar no las cambia.
- Cada reporte lleva categoría y tipo del catálogo (sección 3.1). La vigencia inicial sale del valor por defecto del tipo (D31) y el validador puede ajustarla.
- **Derivado (D27, D28):** el incidente sigue publicado con la etiqueta "Derivado a &lt;entidad&gt;" y el enlace al canal oficial de la entidad (catálogo de entidades, sección 7.3). Sin correo automático. Un reporte nuevo del mismo lugar se fusiona como evidencia y renueva la vigencia; si nadie lo actualiza, vence.
- **Solo validación humana (D25):** nada se publica sin revisión, aunque tarde horas. Los validadores pueden activar push por cada reporte pendiente nuevo (Etapa 8).
- Agrupación de reportes cercanos en espacio y tiempo (DBSCAN; radio y ventana configurables) para sugerir fusiones.
- Asociación sugerida al tramo más cercano, confirmada por el validador.
- Expiración automática con un servicio en segundo plano.
- Fotos en almacenamiento privado, sin EXIF, descargables solo por Validador, Cuadrilla y Administrador.
- Nada se publica sin validar. El mapa público muestra el incidente sin foto ni datos de la cuenta.
- Hub SignalR `/hubs/operacion` con `IncidenteReportado`, `IncidenteValidado`, `RestriccionActivada`, `RestriccionLevantada`, `OrdenAsignada`, `OrdenEjecutada` y `EscenarioRecalculado`.
- Panel del equipo (`alerta.devhooh.com/panel`): **Sala de situación** con bandeja y mapa sincronizados, validar, rechazar, fusionar, derivar y resolver, y editor de restricciones (tramos, tipo y vigencia).
- **Mapa web público de solo lectura (D24)** en `alerta.devhooh.com`: incidentes validados y derivados, alerta de lluvia y accesibilidad, en cualquier navegador (iPhone incluido), sin iniciar sesión. Pedir rutas exige iniciar sesión con Google (D40). No permite reportar; invita a instalar la app Android.

**Aceptación**
- [ ] Un reporte enviado desde la app aparece en la bandeja en tiempo real (tiempo medido y registrado).
- [ ] Un reporte no validado no aparece en el mapa público.
- [ ] Validar activa la restricción y la ruta cambia; resolver la levanta.
- [ ] Validar un bache o basura acumulada no crea restricciones ni cambia rutas.
- [ ] Validar un canal desbordado o un sumidero tapado crea `Penalizacion` (no `Bloqueo`) en los tramos cercanos.
- [ ] Un incidente derivado aparece en el mapa público con "Derivado a &lt;entidad&gt;" y el enlace oficial; vence si nadie lo actualiza.
- [ ] La vigencia inicial coincide con la del tipo y el validador puede cambiarla.
- [ ] El mapa público abre en un navegador de iPhone sin sesión y no ofrece reportar.
- [ ] En la web, pedir una ruta sin sesión de Google se rechaza; con sesión funciona.
- [ ] Un ciudadano no puede validar ni ver reportes ajenos.
- [ ] La foto no se descarga sin rol interno y no conserva EXIF.

### Etapa 6 — App Android Alerta Cruceña

Depende de: E2, E3, E5.

| Tema | Decisión |
|---|---|
| Ubicación | Proyecto Gradle independiente en la raíz del repositorio, `alerta-crusena/` (módulo `app`, `applicationId` `com.visordatossig.alerta`). `mobile/` (GeoIT Operaciones) no cambia. |
| Código compartido | Se puede reutilizar copiando o extrayendo a un módulo común; ninguna extracción puede cambiar el comportamiento de GeoIT Operaciones. |
| Tecnología | Kotlin, Jetpack Compose, MapLibre Native con los estilos de `maps.devhooh.com`. |
| Acceso | Inicio de sesión de Google obligatorio; el modo (Ciudadano, Validador, Cuadrilla, Administrador) depende de los roles de la cuenta. |
| Red | Solo HTTPS en release. |
| Analítica | Sin SDK de analítica de terceros (sin Firebase Analytics); solo Firebase Cloud Messaging (D37). |

Pantallas del modo Ciudadano (dirección **03 Ruta segura** + botón rápido de **01 Radar de calle**):
1. Mapa con incidentes validados, alerta de lluvia y accesibilidad de la zona.
2. Botón de reporte siempre visible: categoría y tipo del catálogo (sección 3.1: Agua y drenaje, Tránsito y vías, Servicios y limpieza, Riesgo), ubicación por GPS o tocando el mapa, foto opcional y descripción. La categoría Riesgo muestra antes un aviso de seguridad y los números de emergencia (**a verificar**, P13).
3. Mis reportes y su estado.
4. Ruta segura: origen, destino y ruta que evita los tramos afectados, con aviso si no hay alternativa.
5. Lugares guardados para recibir avisos.

Ejemplos de texto: "Reportá la calle anegada", "¿Qué pasó? Elegí una categoría", "Tu reporte lo revisa una persona antes de publicarse", "Derivado a &lt;entidad&gt;. Mirá su canal oficial", "Elegí tu destino", "Guardá tu casa para recibir avisos", "No hay ruta segura ahora. Probá más tarde."

Modo Validador: lista de pendientes cercanos con foto, validación rápida con el tramo sugerido. La edición completa de restricciones queda en la web.

**Aceptación**
- [ ] Sin iniciar sesión no se puede reportar.
- [ ] Elegir Riesgo muestra el aviso de seguridad antes del formulario.
- [ ] Cada modo aparece solo con el rol correspondiente.
- [ ] El mapa carga solo desde `maps.devhooh.com` y muestra la atribución.
- [ ] Las pruebas de GeoIT Operaciones siguen pasando.

### Etapa 7 — Cuadrillas de drenaje

Depende de: E4b, E5, E6.

- Tablas propias de órdenes (sección 7.4). El módulo de cortes y reconexiones queda igual.
- Desde la web, un incidente validado de tipo sumidero o canal genera una orden asignada a una cuenta con rol Cuadrilla.
- Modo Cuadrilla en la app (dirección **01 Modo misión**, con modo de botones grandes de **03 Manos libres** como opción): lista de órdenes, detalle con mapa y ruta, y ejecución con estado (`Resuelto`, `NoResuelto`, `Observado`), foto y GPS.
- Cola offline con la estrategia de `PendingSyncWorker` y una **clave de idempotencia** por ejecución.
- Una ejecución `Resuelto` resuelve el incidente y levanta la restricción.
- **Ruteo sin conexión (D43):** con conexión la app descarga el archivo de grafo vigente (verificando versión y suma) y las restricciones vigentes; sin señal calcula la ruta en el dispositivo con `alerta-core` por UniFFI, evitando los tramos bloqueados y mostrando la hora de la copia de restricciones.

**Aceptación**
- [ ] Una cuenta de cuadrilla ve solo sus órdenes y no puede ejecutar órdenes ajenas.
- [ ] Una ejecución sin conexión se envía al reconectar, una sola vez.
- [ ] En modo avión, la app recalcula una ruta que evita un tramo anegado descargado antes, igual a la que da la API con las mismas restricciones (V39).
- [ ] Las pruebas del módulo de cortes siguen pasando.

### Etapa 8 — Notificaciones y retención

Depende de: E5, E6.

| Aviso | Destinatarios | Disparador |
|---|---|---|
| Alerta de lluvia | Cuentas con lugares guardados en las celdas H3 afectadas | Cambio de nivel de alerta (Etapa 9). |
| Incidente validado cerca | Cuentas con un lugar guardado a menos de la distancia configurada | Validación de un incidente. |
| Cambio de estado de mi reporte | La cuenta que reportó | Validado, rechazado, fusionado, derivado o resuelto. |
| Reporte pendiente nuevo | Validadores que activaron este aviso | Llega un reporte a la bandeja (D25). |

- El backend envía por FCM; los temas o grupos se calculan por celda H3 del lugar guardado.
- Registro y baja de tokens por dispositivo; los tokens inválidos se desactivan.
- Trabajo programado de retención (sección 14.2).

**Aceptación**
- [ ] Un aviso llega solo a las cuentas de la zona.
- [ ] Al cerrar sesión, el dispositivo deja de recibir avisos.
- [ ] El trabajo de retención borra las fotos vencidas a los 90 días sin tocar el incidente ni su vínculo con la cuenta (D19).

### Etapa 9 — Análisis espacial

Depende de: E4, E4b, E5. Accesibilidad, Gi* y DBSCAN se calculan con `alerta-core` (D43); la susceptibilidad y la teledetección siguen en Python.

#### E9.1 Accesibilidad a servicios de emergencia

- Unidad de análisis: hexágonos H3 sobre toda la ciudad.
- Población por hexágono: grilla modelada de Kontur Population o WorldPop (D26), elegida al verificar licencia, fecha, resolución y atribución (P3).
- Escenario actual: cuentan los bloqueos (D29) y las penalizaciones (D39) vigentes.
- Dijkstra multiorigen desde hospitales y bomberos con pesos de tiempo.
- Escenarios: **base** (sin incidentes), **actual** (restricciones vigentes) y **simulado** (tramos elegidos por un validador en la **Mesa de escenarios**). El simulado se recalcula en vivo en el navegador con `alerta-core` en WebAssembly; al confirmarlo se guarda por `POST /api/analisis/escenarios`.
- Indicadores: minutos al servicio más cercano por hexágono, diferencia contra la base y población que supera el umbral (configurable y justificado).
- Endpoint público por hexágono con fuente y fecha (D8).

#### E9.2 Concentración de reportes

- Getis-Ord Gi* sobre conteos por hexágono, con ventana temporal y **categoría o tipo** elegibles (D23). Es el análisis principal para Tránsito y vías, Servicios y limpieza y Riesgo, junto con el agrupamiento DBSCAN de la Etapa 5.
- Zonas con concentración estadísticamente significativa, sin interpretarlas como causa.

#### E9.3 Susceptibilidad a anegamiento por tramo

Evaluación multicriterio con pesos por AHP, informando el índice de consistencia. Solo usa reportes de la categoría Agua y drenaje (D23).

| Variable | Fuente | Advertencia |
|---|---|---|
| Distancia a canales y drenajes | OSM `waterway` | La cobertura OSM de drenajes puede estar incompleta. |
| Superficie impermeable alrededor | Sentinel-2 (NDVI y NDBI, 10 m) | Medida indirecta. |
| Posición topográfica relativa | Copernicus GLO-30 | **30 m es grueso para una ciudad tan plana**: peso bajo. Solo para análisis, no como relieve del mapa. |
| Anegamientos históricos | Prensa y municipio, con fuente y fecha | Sesgo hacia zonas con más cobertura de prensa. |
| Reportes ciudadanos acumulados | Sistema propio | Disponible a medida que llegan reportes reales. |

- **Validación:** separar puntos históricos para prueba y medir el porcentaje que cae en tramos de alta susceptibilidad. Informar el resultado aunque sea modesto.
- **Presentación:** índice de susceptibilidad, nunca "predicción de inundación".

#### E9.4 Alertas por pronóstico de lluvia

- Precipitación horaria pronosticada y observada, solo de Open-Meteo, para toda la ciudad (D35; condiciones de uso en P9). Aplica solo a anegamiento (D23).
- Umbrales **calibrados con eventos históricos**, no inventados.
- Con alerta activa: lista priorizada de sumideros y canales cerca de tramos de alta susceptibilidad, que se convierten en órdenes preventivas.
- Endpoint público de la alerta con fuente y fecha (D8).

**Aceptación**
- [ ] Accesibilidad recalculada en vivo en toda la ciudad, con tiempo medido y registrado.
- [ ] En la Mesa de escenarios, bloquear tramos recalcula rutas y accesibilidad de toda la ciudad en el navegador, sin llamar a la API, y el resultado coincide con el de la API para el mismo escenario (V40).
- [ ] Validación de la susceptibilidad documentada, con sus limitaciones.
- [ ] Umbrales de alerta justificados con fuente.
- [ ] Los endpoints públicos devuelven fuente y fecha.

### Etapa 10 — Teledetección

Depende de: E2. Requiere la cuenta de Copernicus a nombre de Luis Janco (D33, PT-40). D12 confirmada. Sentinel-1 se contrasta solo con reportes de Agua y drenaje.

| Producto | Datos | Método | Uso |
|---|---|---|---|
| Impermeabilidad | Sentinel-2 L2A | NDVI y NDBI | Variable del modelo de susceptibilidad y capa de análisis. |
| Agua tras una tormenta | Sentinel-1 GRD (VV) | Cambio entre una escena anterior y una posterior | Contrastar con reportes. **Funciona mejor en zonas abiertas que entre edificios.** |

**Cómo se sirven sin cambiar `map-server/` (D12, final)**

1. Procesamiento en Python dentro de `analysis/` (`pystac-client`, `rasterio`, `rioxarray`, `geopandas`); salida en COG y **PMTiles raster**.
2. Desde la máquina que tiene la copia del mapa base, copiar los PMTiles a la carpeta local de datos del servidor de mapas (`map-server/data/tiles/`, ignorada por Git) y subirlos con el script existente `map-server/scripts/upload-data.sh` a su `/tiles/`. nginx ya sirve archivos `.pmtiles` con rangos HTTP.
3. La web y la app los agregan como fuentes raster del lado del cliente.

Condiciones de esa subida:
- El script valida primero el mapa base local, así que la carpeta local debe contener también la copia completa del mapa base.
- **Nunca** usar `--delete`.
- Los archivos deben quedar legibles por el proceso de nginx.
- Agregar "Contiene datos modificados de Copernicus Sentinel" a la atribución de esas capas.

**Aceptación**
- [ ] Cada capa indica fecha de escena, sensor y procesamiento.
- [ ] Si no hubo un evento útil, se informa y se usa un evento histórico documentado.

### Etapa 11 — Publicación y operación

Depende de: E3, E6, E8.

**Publicación**

- [ ] Dominios configurados (D22): `alerta.devhooh.com` (mapa público y aviso de privacidad), `alerta.devhooh.com/panel` (panel del equipo) y `api-alerta.devhooh.com` (API), con HTTPS.
- [ ] `CORS_ALLOWED_ORIGINS` de la API y, si no está en `*`, `CORS_ORIGINS` de `maps.devhooh.com` incluyen solo `https://alerta.devhooh.com` (configuración de entorno en Coolify).
- [ ] Aviso de privacidad publicado en `alerta.devhooh.com` (P2).
- [ ] Pantalla de consentimiento de Google en modo producción, con dominio verificado.
- [ ] Cuenta de desarrollador de Google Play a nombre de Luis Janco, con Ilse Romero como administradora donde la plataforma lo permita (D33, D42, PT-40).
- [ ] Ficha de Play Store, formulario de seguridad de los datos (sin analítica de terceros ni rastreo, D37) y enlace de eliminación de cuenta.
- [ ] Condiciones de uso publicadas junto al aviso de privacidad (D36).
- [ ] Lanzamiento por etapas (D38, PT-48): prueba cerrada → prueba abierta → producción. Cantidad de testers y duración de la prueba cerrada **a verificar** contra la política vigente de Play (P14).
- [ ] Firma de la app con claves fuera del repositorio.

**Operación (D32)**

- [ ] Respaldo diario de SQL Server fuera del servidor, con una **prueba de restauración** registrada.
- [ ] Monitoreo de disponibilidad de `alerta.devhooh.com` y `api-alerta.devhooh.com` con alertas al equipo.
- [ ] Registro centralizado de errores de la API, la web y la app, sin datos personales.
- [ ] Métricas operativas calculadas con datos propios (D37): reportes por categoría y zona, tiempo hasta validar, tiempo hasta resolver o derivar por tipo y rutas pedidas. Sin SDK de analítica de terceros.

### Etapa 12 — Integración, pruebas y evidencia

Depende de: E7, E9, E10, E11.

- Prueba de punta a punta del ciclo completo con Playwright (web) y pruebas instrumentadas (app).
- Prueba de carga con k6 sobre los endpoints de la API, con un número de reportes simultáneos definido y justificado antes de correrla.
- Ejecutar la matriz de validación (sección 9) y **registrar los resultados observados**, con fecha y evidencia.
- Revisión de seguridad final sobre los endpoints públicos y los de autenticación.

### Etapa 13 — Presentación en feria

Depende de: E12.

| Entregable | Contenido |
|---|---|
| Informe | Distingue lo implementado, lo validado y lo pendiente, con evidencia. |
| Lámina de conceptos SIG | Cada tema de la materia y dónde aparece (sección 12). |
| Póster | Problema, arquitectura, ciclo real y resultados medidos. |
| ~~Modo feria~~ (retirado el 2026-12-09) | Pantalla grande con datos reales de producción, sin reportes simulados. El QR lleva al mapa web público `alerta.devhooh.com` (abre en cualquier teléfono, iPhone incluido), con el enlace a Google Play para reportar. Texto: "Escaneá y mirá tu barrio". |
| Plan de respaldo | Video de 2–3 minutos del ciclo completo y conexión móvil propia por si falla la red del lugar. |
| Pitch | 3 minutos, más preguntas frecuentes preparadas. |
| Congelamiento | Sin despliegues los días previos, salvo correcciones críticas. |

---

## 7. Modelo de datos nuevo

Scripts `11_` en adelante, agregados al orden de `DatabaseScriptRunner` y **idempotentes**.

### 7.1 Red vial y cobertura (contrato de datos)

| Tabla | Columnas principales |
|---|---|
| `RedVialNodos` | `IdNodo` BIGINT (ID de nodo OSM), `Geom` POINT |
| `RedVialTramos` | `IdTramo`, `OsmWayId`, `IdNodoOrigen`, `IdNodoDestino`, `Clase`, `SentidoUnico`, `Nombre`, `LongitudM`, `VelocidadKmh`, `EsPuente`, `EsTunel`, `Capa`, `IdInstantanea`, `Geom` LINESTRING, índice espacial |
| `InstantaneasOsm` | `IdInstantanea`, `Fuente`, `FechaExtracto`, `Suma` (MD5 o SHA-256), `UsadoPor` (Grafo, OSRM, MapaBase), `FechaRegistro` |
| `ArchivosGrafo` | `IdArchivoGrafo`, `IdInstantanea`, `VersionFormato` (versión del formato CSR que lee `alerta-core`), `VersionMotor` (versión de `alerta-core`/`alerta-build`), `Ruta` (ubicación del archivo servido por la API), `TamanoBytes`, `Suma` (SHA-256), `CantidadNodos`, `CantidadAristas`, `Vigente` (bit), `FechaGeneracion`. Lo escribe `alerta-build` (D43); la API, el navegador y la app descargan el archivo vigente y verifican la suma. |
| `Servicios` | `IdServicio`, `OsmId`, `Tipo` (Hospital, Clinica, Bomberos, Policia), `Nombre`, `Geom` |
| `RedDrenaje` | `IdDrenaje`, `OsmWayId`, `Tipo` (Canal, Drenaje, Zanja), `Nombre`, `Geom` |
| `AreaCobertura` | `IdArea`, `Nombre` (Santa Cruz metropolitana), `Geom` POLYGON |
| `ZonasValidacionCampo` | `IdZona`, `Nombre` (Plan 3000), `Geom` POLYGON |

### 7.2 Cuentas, roles y lugares

| Tabla | Columnas principales |
|---|---|
| `Cuentas` | `IdCuenta` GUID, `GoogleSub` UNIQUE (NULL si la persona solo usa cuenta local), `IdUsuarioLocal` (vínculo opcional a la cuenta local existente del módulo de agua, D30), `Email`, `EmailVerificado`, `Nombre`, `Estado` (Activa, Suspendida, Eliminada), `FechaAlta`, `UltimoAcceso`, `FechaEliminacion` |
| `CuentaRoles` | `IdCuenta`, `Rol` (Ciudadano, Validador, Cuadrilla, Administrador), `AsignadoPor`, `FechaAsignacion` |
| `LugaresGuardados` | `IdLugar`, `IdCuenta`, `Nombre`, `Geom` POINT, `CeldaH3`, `RecibirAvisos`, `FechaAlta` |
| `DispositivosPush` | `IdDispositivo`, `IdCuenta`, `TokenFcm` UNIQUE, `Plataforma`, `FechaRegistro`, `UltimoUso`, `Activo` |
| `SuscripcionesZona` | `IdSuscripcion`, `IdCuenta`, `CeldaH3`, `IdLugar`, `Tipo` (Lluvia, Incidentes) |
| `NotificacionesEnviadas` | `IdNotificacion`, `Tipo`, `IdCuenta` o `CeldaH3`, `IdIncidente`, `FechaEnvio`, `Resultado` |

### 7.3 Incidentes y restricciones

| Tabla | Columnas principales |
|---|---|
| `TiposIncidente` | `IdTipo`, `Categoria` (AguaDrenaje, TransitoVias, ServiciosLimpieza, Riesgo), `Nombre`, `RestriccionRuteo` (Ninguna, Bloqueo, Penalizacion; D29, D39), `FactorPenalizacion`, `RadioPenalizacionM` (configurables), `VigenciaPorDefecto` (configurable, D31; recalibrada con datos, D41), `VigenciaHastaResolver` (BIT), `IdEntidadSugerida`, `MuestraAvisoSeguridad` (BIT) |
| `EntidadesResponsables` | `IdEntidad`, `Nombre`, `CanalOficialUrl`, `CanalOficialTexto`, `Verificado` (BIT; falso hasta confirmar con fuente oficial, P12), `FuenteVerificacion`, `Activa` |
| `Incidentes` | `IdIncidente` GUID, `CodigoSeguimiento`, `IdTipo`, `Estado` (Pendiente, Validado, Derivado, Resuelto, Expirado, Rechazado, Fusionado), `Geom`, `CeldaH3`, `Descripcion`, `FotoClave` (almacenamiento privado), `FotoEliminadaEn`, `Origen` (Ciudadano, Cuadrilla, Validador), `IdCuentaReportante` (se conserva mientras la cuenta exista; NULL al eliminar la cuenta, D19), `CuentaDesvinculadaEn`, `FechaReporte`, `IdValidador`, `FechaValidacion`, `VigenteHasta` (por defecto del tipo, ajustable por el validador), `IdEntidadDerivada`, `FechaDerivacion`, `UltimaEvidenciaEn`, `IdIncidenteFusion` |
| `RestriccionesTramo` | `IdRestriccion`, `IdTramo`, `IdIncidente`, `Tipo` (Bloqueo, Penalizacion), `Factor`, `Desde`, `Hasta`, `Activa`. Solo se crea si el tipo del incidente tiene `RestriccionRuteo` distinto de Ninguna (D29, D39). |
| `AnegamientosHistoricos` | `IdRegistro`, `Geom`, `Fecha`, `Fuente`, `Url`, `Confiabilidad` |

### 7.4 Cuadrillas

| Tabla | Columnas principales |
|---|---|
| `OrdenesCuadrilla` | `IdOrden`, `IdIncidente`, `IdCuenta` (rol Cuadrilla), `Tipo` (Correctiva, Preventiva), `Estado`, `Prioridad`, `FechaAsignacion` |
| `EjecucionesCuadrilla` | `IdEjecucion`, `IdOrden`, `ClaveIdempotencia` UNIQUE, `Resultado`, `Observacion`, `FotoClave`, `FotoEliminadaEn`, `Geom`, `FechaDispositivo`, `FechaRecepcion` |

### 7.5 Análisis y clima

| Tabla | Columnas principales |
|---|---|
| `Hexagonos` | `IdHex` (índice H3), `Resolucion`, `Poblacion`, `FuentePoblacion`, `FechaFuente`, `Geom` |
| `SusceptibilidadTramo` | `IdTramo`, `Indice`, `Clase`, `VersionModelo`, valores de cada variable |
| `EscenariosAccesibilidad` | `IdEscenario`, `Tipo` (Base, Actual, Simulado), `Fecha`, tramos involucrados |
| `ResultadosAccesibilidad` | `IdEscenario`, `IdHex`, `TipoServicio`, `Minutos` |
| `RutasSolicitadas` | `IdRuta`, `Fecha`, `Canal` (App, Web), `Motor` (osrm, grafo), `Resultado` (Ruta, SinRuta), `CeldaH3Origen` (resolución gruesa). Sin `IdCuenta` ni coordenadas exactas: solo para métricas operativas (D37). |
| `AlertasLluvia` | `IdAlerta`, `FechaPronostico`, `Fuente` (Open-Meteo, D35), `LluviaObservadaMm`, `PrecipitacionMm`, `Nivel`, `Umbral`, `FuenteUmbral`, `VigenteDesde`, `VigenteHasta` |

---

## 8. API nueva

Base en producción: `https://api-alerta.devhooh.com` (D22). Las rutas de Alerta Cruceña no usan `/api/mobile/`, que pertenece al módulo de agua.

| Método y ruta | Acceso | Propósito |
|---|---|---|
| `POST /api/auth/google` | Anónimo | Validar el ID token de Google y emitir la sesión. |
| `POST /api/cuentas/yo/vincular-local` | Cuenta del equipo | Vincular la cuenta de Google con la cuenta local de la misma persona (D30). |
| `GET /api/cuentas/yo` · `DELETE /api/cuentas/yo` | Cuenta | Ver los propios datos y roles; eliminar la cuenta. |
| `POST /api/incidentes` | Ciudadano, con límite por cuenta | Reportar un incidente con foto opcional. |
| `GET /api/incidentes/mios` | Ciudadano | Estado de los propios reportes. |
| `GET /api/public/incidentes?bbox=&categoria=` | Anónimo | Incidentes **validados o derivados** en el área visible, con categoría, tipo y, si está derivado, entidad y canal oficial; sin foto ni cuenta. Lo usa el mapa web público (D24). |
| `GET /api/public/tipos-incidente` | Anónimo | Catálogo de categorías y tipos (sección 3.1) con su aviso de seguridad. |
| `GET /api/public/clima/alerta` | Anónimo | Nivel de alerta de lluvia, con fuente y fecha. |
| `GET /api/public/accesibilidad?bbox=&servicio=` | Anónimo | Minutos al servicio por hexágono, con fuente y fecha. |
| `POST /api/rutas` | Cuenta (app o web con Google, D40), con límite por cuenta | Confirmar una ruta OSRM o calcular con el grafo; devuelve `motor`, la ruta o `SinRuta`, y la fecha de instantánea. |
| `GET /api/grafo/vigente` | Validador, Cuadrilla | Metadatos del archivo de grafo vigente (`ArchivosGrafo`: versión, suma, fecha OSM) y descarga del archivo, para `alerta-core` en WebAssembly y en Android (D43). |
| `GET /api/restricciones/vigentes?desde=` | Validador, Cuadrilla | Restricciones vigentes (tramo, tipo, factor, vigencia) para el cálculo en el navegador y la copia sin conexión de la cuadrilla (D43). |
| `GET` · `POST` · `DELETE /api/lugares` | Cuenta | Lugares guardados para avisos. |
| `POST /api/push/dispositivos` · `DELETE /api/push/dispositivos/{id}` | Cuenta | Registrar o dar de baja un token FCM. |
| `GET /api/incidentes` | Validador | Bandeja con filtros. |
| `GET /api/incidentes/{id}/foto` | Validador, Cuadrilla, Administrador | Descargar la foto (sin EXIF). |
| `POST /api/incidentes/{id}/validar` | Validador | Confirmar tipo y vigencia (por defecto del tipo, ajustable); asociar tramos y restricción solo si el tipo afecta el ruteo. |
| `POST /api/incidentes/{id}/derivar` | Validador | Pasar a Derivado con `IdEntidad` (D27, D28). Sin envío de correo. |
| `POST /api/incidentes/{id}/rechazar` · `/fusionar` · `/resolver` | Validador | Transiciones de estado. |
| `GET` · `POST` · `PUT /api/admin/entidades` · `PUT /api/admin/tipos-incidente/{id}` | Administrador | Catálogo de entidades y vigencias por defecto. |
| `POST /api/cuadrillas/ordenes` · `GET /api/cuadrillas/ordenes` | Validador | Crear y listar órdenes. |
| `GET /api/cuadrillas/mis-ordenes` | Cuadrilla | Solo las órdenes propias. |
| `POST /api/cuadrillas/ordenes/{id}/ejecutar` | Cuadrilla dueña de la orden | Ejecución con foto, GPS y clave de idempotencia. |
| `GET /api/analisis/accesibilidad` · `POST /api/analisis/escenarios` | Validador | Resultados por escenario y simulación de tramos bloqueados. |
| `GET /api/analisis/concentracion` · `GET /api/analisis/susceptibilidad?bbox=` | Validador | Zonas Gi* e índice por tramo. |
| `GET /api/admin/cuentas` · `PUT /api/admin/cuentas/{id}/roles` | Administrador | Gestión de cuentas y roles. |
| `GET /api/admin/metricas` | Administrador | Métricas operativas (D37) y tiempo observado hasta resolver por tipo para recalibrar vigencias (D41). |
| `/hubs/operacion` | Según rol | Eventos en tiempo real. |

---

## 9. Matriz de validación (para registrar resultados reales)

Se completa en la Etapa 12. Cada fila lleva fecha, entorno, resultado observado y enlace a la evidencia.

| # | Escenario | Resultado esperado |
|---|---|---|
| V1 | Reportar una calle anegada desde la app | Aparece en la bandeja en tiempo real; no aparece en el mapa público. |
| V2 | Validar el incidente | Se crea la restricción y cambia la ruta. |
| V3 | Pedir una ruta sin alternativa | Respuesta `SinRuta`, sin líneas rectas. |
| V4 | Vence la vigencia | La restricción se levanta sola. |
| V5 | Escenario con varios tramos cortados | La accesibilidad muestra hexágonos y población afectada. |
| V6 | Orden a cuadrilla ejecutada sin conexión | Se envía al reconectar, una sola vez. |
| V7 | Cuadrilla u operador intenta ejecutar una orden ajena | 403/404; datos sin cambios. |
| V8 | Subir un archivo HTML como foto | Rechazado. |
| V9 | Reportes simultáneos (número definido en la Etapa 12) | Sin errores; tiempos registrados. |
| V10 | Operación de cortes y reconexiones | Sigue funcionando igual. |
| V11 | Ruta con calle de sentido único | No se recorre al revés. |
| V12 | Mapa base, búsqueda y rutas normales | Todo llega desde `maps.devhooh.com`; ningún servicio de mapas externo. |
| V13 | Iniciar sesión con Google; token inválido, vencido o de otra audiencia | Sesión válida en el primer caso; rechazo en los demás. |
| V14 | Reportar sin sesión | Rechazado (401). |
| V15 | Ciudadano o usuario anónimo pide la foto de un incidente | 401/403; la foto solo se descarga con rol interno y sin EXIF. |
| V16 | Trabajo de retención sobre datos de más de 90 días | Foto borrada; incidente conservado y todavía vinculado a la cuenta (D19). |
| V17 | Incidente validado cerca de un lugar guardado | Aviso a esa cuenta y a ninguna fuera de la zona. |
| V18 | Ruta OSRM que cruza un tramo bloqueado | La API la reemplaza por la ruta del grafo. |
| V19 | Fechas de instantánea OSM del grafo y de OSRM | Coinciden y quedan registradas. |
| V20 | Ruta y accesibilidad en toda la ciudad | Tiempos medidos y registrados. |
| V21 | Eliminar la cuenta | Lugares y dispositivos borrados; reportes desvinculados y anónimos. |
| V22 | Validar un tipo que no impide pasar (bache, basura acumulada) | No se crea restricción; la ruta no cambia (D29). |
| V23 | Derivar un incidente | Aparece en el mapa público con "Derivado a &lt;entidad&gt;" y el enlace oficial; no se envía correo (D27, D28). |
| V24 | Incidente derivado sin evidencia nueva | Vence al cumplirse su vigencia; con evidencia nueva, la vigencia se renueva. |
| V25 | Vigencia por tipo | La vigencia inicial coincide con la del catálogo; el validador la ajusta (D31). |
| V26 | Abrir `alerta.devhooh.com` en un navegador de iPhone | Muestra incidentes validados, alerta y accesibilidad; no permite reportar (D24). |
| V27 | Reporte pendiente fuera de horario | No se publica hasta que un validador lo revisa; el validador con aviso activo recibe push (D25). |
| V28 | Elegir la categoría Riesgo | Se muestra el aviso de seguridad con números de emergencia verificados (P13). |
| V29 | Restaurar el respaldo diario de SQL Server en un entorno aparte | La base restaurada abre y contiene los datos del día (D32). |
| V30 | Caída simulada de la API | El monitoreo alerta al equipo (D32). |
| V31 | Entrar al panel con Google y con la cuenta local de la misma persona | Mismos roles; la cuenta local sigue entrando al módulo de agua (D30). |
| V32 | Validar un canal desbordado o un sumidero tapado | Se crea `Penalizacion` (no `Bloqueo`) en los tramos cercanos; la ruta los evita si hay alternativa razonable y nunca devuelve `SinRuta` solo por ellos (D39). |
| V33 | Pedir una ruta en `alerta.devhooh.com` sin sesión y con sesión de Google | Sin sesión: 401 y la web no muestra la opción; con sesión: ruta (D40). |
| V34 | Revisar el tráfico de red y las dependencias de la app y la web | Ningún SDK ni llamada de analítica de terceros; las métricas salen de datos propios (D37). |
| V35 | Lluvia pronosticada y observada | Ambas vienen de Open-Meteo y se registran con fuente y fecha (D35). |
| V36 | Recalibrar vigencias | El informe de tiempo observado hasta resolver por tipo existe y los cambios de vigencia quedan registrados (D41). |
| V37 | Lanzamiento por etapas en Play | Prueba cerrada y prueba abierta completadas antes de producción, con fechas registradas (D38). |
| V38 | Suite de equivalencia del motor Rust en .NET, WASM y Android | Los mismos casos (rutas, `SinRuta`, penalizaciones, accesibilidad por hexágono, ajuste a la red) dan resultados idénticos en los tres destinos (D43). |
| V39 | Ruta de cuadrilla en Android sin red (modo avión), con un tramo anegado descargado antes | La app calcula en el dispositivo una ruta que evita el tramo, igual a la de la API con las mismas restricciones, e indica la hora de la copia (D43). |
| V40 | Bloquear tramos en la Mesa de escenarios | Rutas y accesibilidad de toda la ciudad se recalculan en el navegador sin llamar a la API; tiempo medido y registrado; resultado igual al de la API para el mismo escenario (D43). |
| V41 | Pruebas de propiedades de `alerta-core` en CI | Ninguna ruta cruza un tramo bloqueado y ninguna penalización produce `SinRuta` en los casos generados por `proptest` (D43). |
| V42 | Fecha de la instantánea OSM del archivo de grafo y de OSRM | `alerta-build` registra la fecha en `InstantaneasOsm` y `ArchivosGrafo`; coincide con la de OSRM (P7) o el desfase queda informado y bloquea la publicación del archivo (D43). |

### 9.1 Protocolo de evento de lluvia

Cuando se pronostique una tormenta fuerte en Santa Cruz:
1. Registrar el pronóstico y la lluvia observada de Open-Meteo (D35).
2. Validar reportes reales y recolectar fotos propias **sin ponerse en riesgo**.
3. Anotar las fechas de las escenas Sentinel-1 anteriores y posteriores al evento.
4. Guardar todo con fecha y fuente para el informe.

---

## 10. Backlog de paquetes de trabajo

Sin frentes fijos ni responsables asignados: cualquiera toma el siguiente paquete libre cuyas dependencias estén cerradas. **La otra persona revisa cada PR.** Un paquete puede necesitar varios PR.

| ID | Paquete | Etapa | Depende de |
|---|---|---|---|
| PT-01 | Ejecutar y registrar las suites actuales | E0 | — |
| PT-02 | Contrato de datos de la red vial | E0 | — |
| PT-03 | Registrar la instantánea OSM de OSRM | E0 | — |
| PT-04 | Protocolo de evento de lluvia | E0 | — |
| PT-05 | CI con GitHub Actions | E1 | PT-01 |
| PT-06 | S1: pertenencia en `ejecutar-corte` | E1 | PT-05 |
| PT-07 | S2: evidencias privadas y validadas | E1 | PT-05 |
| PT-08 | S3 y S4: errores genéricos y CORS por entorno | E1 | PT-05 |
| PT-09 | S5: antiforgery y SameSite | E1 | PT-05 |
| PT-10 | S6 y S7: HTTPS en Android y contenedor sin root | E1 | PT-05 |
| PT-11 | Web a MapLibre con estilos de `maps.devhooh.com` | E2 | PT-01 |
| PT-12 | Búsqueda con Photon y atribución | E2 | PT-11 |
| PT-13 | Cuentas, roles y `POST /api/auth/google` | E3 | PT-05 |
| PT-14 | Eliminación de cuenta y borrador propio del aviso de privacidad y de las condiciones de uso (D36) | E3 | PT-13 |
| PT-15 | Importación OSM del área metropolitana con `alerta-build` en producción (carga de tablas y archivo de grafo vigente; antes: script Python, reemplazado por D43) | E4 | PT-02, PT-03, PT-55 |
| PT-16 | Grafo dirigido, pesos y ajuste UTM servidos por la API con `alerta-core` (antes: grafo .NET, reemplazado por D43) | E4 | PT-15, PT-56 |
| PT-17 | Restricciones, `SinRuta` y elección de motor | E4 | PT-16 |
| PT-18 | API de incidentes, estados y expiración | E5 | PT-07, PT-13, PT-17 |
| PT-19 | Fotos privadas sin EXIF | E5 | PT-18 |
| PT-20 | SignalR y fusión sugerida | E5 | PT-18 |
| PT-21 | Sala de situación: bandeja y editor de restricciones | E5 | PT-11, PT-20 |
| PT-22 | Proyecto Android `alerta-crusena/`, inicio de sesión y roles | E6 | PT-13 |
| PT-23 | Modo Ciudadano: mapa, reporte y mis reportes | E6 | PT-18, PT-22 |
| PT-24 | Modo Ciudadano: ruta segura y lugares guardados | E6 | PT-17, PT-23 |
| PT-25 | Modo Validador en la app | E6 | PT-19, PT-22 |
| PT-26 | Órdenes de cuadrilla (backend y web) | E7 | PT-18 |
| PT-27 | Modo Cuadrilla con cola offline | E7 | PT-22, PT-26 |
| PT-28 | Notificaciones FCM por zona | E8 | PT-24 |
| PT-29 | Trabajo de retención | E8 | PT-19 |
| PT-30 | Población por hexágono y accesibilidad (Dijkstra multiorigen de `alerta-core`) | E9 | PT-16, PT-54 |
| PT-31 | Mesa de escenarios y endpoint público de accesibilidad | E9 | PT-21, PT-30 |
| PT-32 | Concentración Gi* (con `alerta-core`) | E9 | PT-18, PT-54 |
| PT-33 | Susceptibilidad AHP y validación | E9 | PT-15 |
| PT-34 | Alerta de lluvia y endpoint público | E9 | PT-33 |
| PT-35 | Sentinel-2 y Sentinel-1 como PMTiles raster | E10 | PT-11 |
| PT-36 | Dominios (`alerta`, `alerta/panel`, `api-alerta`), CORS de la API y de `maps.devhooh.com`, aviso de privacidad publicado y OAuth en producción | E11 | PT-14 |
| PT-37 | Publicación en Google Play: ficha y seguridad de los datos sin analítica de terceros (D37) | E11 | PT-27, PT-28, PT-36 |
| PT-38 | Pruebas de punta a punta, carga y matriz | E12 | PT-31, PT-32, PT-34, PT-35, PT-37, PT-43, PT-45, PT-46, PT-48, PT-50, PT-61, PT-62, PT-64 |
| PT-39 | Modo feria, informe, póster, video y pitch | E13 | PT-38 |
| PT-40 | Crear las cuentas de Google Play, Firebase y Copernicus a nombre de Luis Janco (D33) y dar a Ilse Romero acceso de administradora en Play Console, Firebase y Google Cloud donde la plataforma lo permita (D42) | E0 | — |
| PT-41 | Catálogo de tipos y entidades responsables, vigencias por defecto y aviso de Riesgo (sección 3.1; P12, P13) | E5 | PT-18 |
| PT-42 | Estado Derivado: transición, etiqueta, enlace oficial, evidencia nueva y vencimiento | E5 | PT-41 |
| PT-43 | Mapa web público de solo lectura en `alerta.devhooh.com` | E5 | PT-11, PT-42 |
| PT-44 | Vinculación de cuenta de Google y cuenta local del equipo | E3 | PT-13 |
| PT-45 | Respaldo diario de SQL Server y prueba de restauración | E11 | PT-18 |
| PT-46 | Monitoreo de disponibilidad, registro de errores y métricas operativas con datos propios, sin SDK de terceros (D37) | E11 | PT-36 |
| PT-47 | Push a validadores por reporte pendiente nuevo | E8 | PT-28 |
| PT-48 | Lanzamiento por etapas en Play: prueba cerrada → prueba abierta → producción; verificar requisitos vigentes (D38, P14) | E11 | PT-37 |
| PT-49 | Recalibrar vigencias por defecto con el tiempo observado hasta resolver por tipo (D41) | E11 | PT-46 |
| PT-50 | Rutas en la web pública con Google Sign-In (D40) | E5 | PT-13, PT-43 |
| PT-51 | Penalización de tramos cercanos para canal desbordado y sumidero tapado (D39) | E5 | PT-17, PT-41 |
| PT-52 | Workspace de Cargo `engine/` con `alerta-core`, `alerta-build` y crates de enlace; formato y lint de Rust (D43) | E4b | PT-02 |
| PT-53 | `alerta-core`: grafo CSR compacto, Dijkstra y A*, `Bloqueo`/`Penalizacion` con vigencia, `SinRuta`, ajuste a la red con R-tree (`rstar`) en UTM 20S | E4b | PT-52 |
| PT-54 | `alerta-core`: Dijkstra multiorigen por hexágono H3 (`h3o`), Gi* y DBSCAN | E4b | PT-53 |
| PT-55 | `alerta-build`: lectura del `.osm.pbf` de Geofabrik, recorte, partición en nodos compartidos, carga de `RedVial*`, `Servicios` y `RedDrenaje`, archivo de grafo versionado, registro en `InstantaneasOsm` y `ArchivosGrafo` y comparación con la fecha de OSRM (P7) | E4b | PT-02, PT-03, PT-52 |
| PT-56 | Enlace .NET: ABI C con `csbindgen`, P/Invoke en la API y biblioteca nativa linux-x64 en la imagen de la API | E4b | PT-05, PT-53 |
| PT-57 | Paquete WebAssembly con `wasm-bindgen`/`wasm-pack` para el panel | E4b | PT-53 |
| PT-58 | Enlace Android con UniFFI a Kotlin (AAR con las ABI de `cargo-ndk`) | E4b | PT-53 |
| PT-59 | Matriz de CI de Rust: linux-x64, `wasm32-unknown-unknown` y ABI de Android con `cargo-ndk` | E4b | PT-05, PT-52 |
| PT-60 | Pruebas de propiedades (`proptest`), fuzzing del lector OSM (`cargo-fuzz`) y benchmarks (`criterion`) en CI | E4b | PT-53, PT-55, PT-59 |
| PT-61 | Suite de equivalencia entre .NET, WASM y Android con casos compartidos (V38) | E4b | PT-56, PT-57, PT-58, PT-59 |
| PT-62 | Ruteo sin conexión en modo Cuadrilla: descarga del grafo y de las restricciones vigentes y cálculo con UniFFI (V39) | E7 | PT-27, PT-58, PT-63 |
| PT-63 | Endpoints `GET /api/grafo/vigente` y `GET /api/restricciones/vigentes` | E4 | PT-17, PT-55 |
| PT-64 | Mesa de escenarios con recálculo en vivo en el navegador (WASM) y guardado por la API (V40) | E9 | PT-31, PT-57, PT-63 |

---

## 11. Forma de trabajo

- Ramas por funcionalidad desde `main`; PR de alrededor de 400 líneas.
- Mensajes de commit con formato convencional (`feat:`, `fix:`, `test:`, `docs:`).
- **Definición de terminado:** pruebas que cubren la regla y sus errores, CI en verde, documentación actualizada, revisión aprobada y criterio de aceptación observado.
- Demo interna al cerrar cada hito.
- Registro de decisiones en este documento (sección 15).

### 11.1 Desarrollo asistido por IA

| Regla | Detalle |
|---|---|
| Pruebas primero | La prueba que describe la regla se escribe y se ve fallar antes de implementar. |
| PR pequeños | Alrededor de 400 líneas; un paquete grande se divide. |
| Revisión humana | La otra persona revisa y aprueba cada PR antes del merge. |
| Sin secretos | Nunca pegar en un prompt credenciales, tokens, claves de Firebase o Google, ni datos personales de reportes. |
| CI obligatoria | Sin CI en verde no hay merge. |
| Sin despliegues por agentes | Los agentes no despliegan, no publican en Play Store y no cambian variables de entorno; eso lo hace una persona. |

---

## 12. Relación con la materia de SIG

| Tema de la materia | Dónde aparece |
|---|---|
| Sistemas de referencia y proyecciones | WGS84 para almacenar y servir; UTM 20S para medir y ajustar puntos a la red. |
| Modelo vectorial y topología | Red vial partida en nodos OSM; puentes y túneles sin conexión falsa. |
| Bases de datos espaciales | SQL Server `geometry`, índices espaciales y consultas por área visible. |
| Análisis de redes | Dijkstra y A* con pesos de tiempo, sentido único y restricciones temporales sobre un grafo CSR (`alerta-core`, D43); comparación con OSRM. |
| Análisis de redes en el dispositivo | Ruteo sin conexión en Android con el mismo motor (UniFFI) sobre el archivo de grafo descargado y las restricciones vigentes. |
| Índices espaciales | R-tree (`rstar`) para ajustar puntos a la red en memoria, junto a los índices espaciales de SQL Server. |
| SIG en el navegador con WebAssembly | `alerta-core` compilado a WebAssembly recalcula rutas y accesibilidad de toda la ciudad en la Mesa de escenarios. |
| Análisis de accesibilidad | Dijkstra multiorigen e isócronas por hexágono. |
| Geoprocesos vectoriales | Distancias a canales, asociación punto–tramo, agregación por hexágono. |
| Estadística espacial | Getis-Ord Gi* y agrupación DBSCAN. |
| Evaluación multicriterio | Susceptibilidad con AHP e índice de consistencia. |
| Teledetección | Índices NDVI y NDBI con Sentinel-2; detección de agua con radar Sentinel-1. |
| Modelos digitales de elevación | Posición topográfica relativa con GLO-30 en el análisis. |
| Cartografía web | Tiles vectoriales PMTiles propios, estilos, capas raster y atribución. |
| Calidad de datos | Fuente y fecha por capa; instantánea OSM registrada; validación del modelo con datos separados. |
| Captura de datos en campo | GPS, fotos y reportes ciudadanos como fuente participativa. |

---

## 13. Riesgos

| Riesgo | Probabilidad | Impacto | Mitigación |
|---|---|---|---|
| Verificación de Google OAuth demorada o rechazada | Media | Alto | Aviso de privacidad y dominio listos temprano (PT-14, PT-36); solo los scopes básicos de identidad. |
| Revisión de Google Play demorada o rechazada | Media | Alto | Formulario de seguridad de datos completo, eliminación de cuenta y prueba cerrada a tiempo (PT-37). |
| Escala de toda la ciudad: grafo, accesibilidad y Gi* lentos | Media | Alto | Medir temprano (V20), grafo CSR en memoria en `alerta-core`, benchmarks con `criterion` en CI (PT-60), precálculo de la base y recálculo incremental. |
| Divergencia numérica del motor Rust entre .NET, WASM y Android (coma flotante, orden de desempate en la cola de prioridad) | Media | Alto | Pesos enteros (milisegundos y milímetros) en el grafo, desempate determinista por identificador de nodo y suite de equivalencia en CI (V38, PT-61). |
| Tamaño del archivo de grafo y memoria en teléfonos de gama baja | Media | Medio | Formato CSR compacto, descarga por zonas del área metropolitana cuando el archivo completo exceda lo medido en dispositivos de referencia, y verificación por suma antes de usarlo. |
| Errores en el límite FFI (memoria liberada dos veces, cadenas mal codificadas) | Baja | Alto | ABI generada con `csbindgen` y UniFFI en lugar de escrita a mano, propiedad de la memoria documentada por función y pruebas de la API y de Android contra la biblioteca nativa en CI. |
| Restricciones desactualizadas en el ruteo sin conexión de la cuadrilla | Media | Medio | La app muestra la hora de la copia, la actualiza en cuanto hay señal y la API vuelve a verificar la ruta al reconectar (V39). |
| Archivos OSM malformados rompen la importación | Baja | Medio | Fuzzing del lector con `cargo-fuzz` (PT-60); `alerta-build` no publica el archivo de grafo si falla la validación. |
| Abuso real: reportes falsos, spam o fotos inapropiadas | Media | Alto | Cuenta obligatoria, límites por cuenta, nada público sin validar, fotos internas, suspensión de cuentas. |
| Disponibilidad del equipo como validadores y cuadrillas | Alta | Alto | Vigencias que expiran solas, avisos al equipo por SignalR, horario de atención visible en la app; sumar una institución cuando sea posible. |
| Demora nocturna de validación: con solo validación humana (D25), un reporte de noche puede tardar horas en publicarse y en desviar rutas | Alta | Alto | Push opcional a validadores por reporte pendiente (PT-47); texto en la app: "Tu reporte lo revisa una persona antes de publicarse"; mostrar el tiempo hasta validar en las métricas (D32); la categoría Riesgo remite a los números de emergencia. No se publica sin revisión. |
| Entidades responsables o canales oficiales mal asignados | Media | Medio | Catálogo con `Verificado` en falso hasta confirmar con fuente oficial (P12); sin correo automático (D28). |
| Números de emergencia incorrectos en la categoría Riesgo | Baja | Alto | Verificarlos con fuente oficial antes de publicar (P13, V28). |
| Pérdida de datos o caída sin aviso | Baja | Alto | Respaldo diario con prueba de restauración y monitoreo con alertas (D32, PT-45, PT-46, V29, V30). |
| Dependencia de una sola persona como titular de Google Play, Firebase y Copernicus (D33) | Baja | Medio | Ilse Romero con acceso de administradora en Play Console, Firebase y Google Cloud donde la plataforma lo permita (D42, PT-40). Donde no se pueda compartir (por ejemplo, Copernicus), guardar el acceso de recuperación del titular. |
| Aviso de privacidad y condiciones de uso sin revisión legal (D36) | Media | Alto | El texto describe exactamente lo que hace el sistema: cuenta de Google, ubicación, fotos borradas a los 90 días, push, métricas operativas sin rastreo y eliminación de cuenta. Se revisa cada vez que cambia el comportamiento; pedir revisión legal si se suma una institución. |
| Declaración de seguridad de los datos de Play distinta de lo que hace la app | Baja | Alto | Sin SDK de analítica de terceros (D37, V34); revisar la declaración con cada versión. |
| Lanzamiento en Play más largo de lo esperado por la prueba cerrada obligatoria | Media | Medio | Empezar la prueba cerrada apenas el modo Ciudadano sea usable; requisitos **a verificar** (D38, P14, PT-48). |
| Fuente única de lluvia (Open-Meteo) cae o cambia condiciones | Baja | Medio | La alerta muestra fuente y fecha y avisa si los datos están desactualizados; revisar condiciones (P9). |
| Vigencias propuestas no coinciden con la realidad | Media | Bajo | Recalibrar con el tiempo observado hasta resolver (D41, PT-49); el validador ajusta mientras tanto. |
| Catálogo amplio de categorías diluye el foco en anegamientos | Media | Medio | El análisis de anegamiento sigue limitado a Agua y drenaje; solo seis tipos afectan el ruteo: cuatro bloquean y dos penalizan (D23, D29, D39). |
| Instantáneas OSM distintas entre OSRM y el grafo | Media | Medio | Fecha registrada (V19, V42); `alerta-build` compara con la fecha de OSRM y no publica el archivo de grafo si difieren; reimportar junto a cada regeneración de OSRM. |
| Límite por IP del servidor de mapas (OSRM 10/s, Photon 20/s) | Media | Medio | Llamadas desde cada dispositivo, no desde la API; espera mientras se escribe en la búsqueda. En la feria, muchos teléfonos pueden compartir una IP. |
| Usuarios de iPhone no pueden reportar | Alta | Medio | Mapa web público de solo lectura en `alerta.devhooh.com` (D24); app para iPhone fuera de alcance por ahora. |
| No ocurre una tormenta útil | Media | Medio | Evento histórico documentado con escenas archivadas. |
| La susceptibilidad valida mal | Media | Medio | Presentarla como índice e informar la métrica real. |
| Cobertura OSM de drenajes incompleta | Media | Medio | Completar OSM con mapeo propio, empezando por Plan 3000. |
| Mapa base desactualizado (copia de noviembre) | Media | Bajo | Solo se usa para mostrar; las rutas y tramos vienen del extracto registrado. |
| Red de la feria inestable | Alta | Medio | Conexión móvil propia y video de respaldo. |
| Se rompe el módulo de agua | Baja | Alto | Tablas, endpoints y app separados; pruebas existentes en CI; escenario V10. |

---

## 14. Privacidad, retención y publicación

### 14.1 Datos personales

| Dato | Quién lo ve | Nota |
|---|---|---|
| Cuenta de Google (sub, correo, nombre) | La propia cuenta y administradores | Nunca en respuestas públicas. |
| Vínculo con la cuenta local del equipo (D30) | La propia cuenta y administradores | Solo para personas del equipo. |
| Foto del reporte | Validador, Cuadrilla, Administrador | Sin EXIF; nunca en el mapa público. |
| Ubicación del reporte | Pública solo después de validar | Sin vínculo con la cuenta en la vista pública. |
| Lugares guardados y tokens FCM | Solo la propia cuenta y el backend | Se borran al eliminar la cuenta. |
| Rutas pedidas | Nadie con identidad | Se guardan solo para métricas, sin cuenta ni coordenadas exactas (`RutasSolicitadas`, D37). |

### 14.2 Retención

| Dato | Plazo | Acción | Estado |
|---|---|---|---|
| Fotos de reportes y de ejecuciones | 90 días | Un trabajo programado borra el archivo y marca `FotoEliminadaEn`. | Final |
| Incidente | Siempre | Se conserva para el análisis histórico. | Final |
| Vínculo incidente–cuenta | Mientras la cuenta exista | No se desvincula a los 90 días (D19: "No"). Al eliminar la cuenta, se pone `IdCuentaReportante` en NULL, se marca `CuentaDesvinculadaEn` y el incidente queda anónimo. | Final |
| Tokens FCM inválidos | Al detectarlos | Se desactivan. | Final |

### 14.3 Publicación

Los requisitos de Google OAuth y Google Play se cumplen en la Etapa 11: aviso de privacidad público en `alerta.devhooh.com`, pantalla de consentimiento, formulario de seguridad de los datos, eliminación de cuenta y prueba cerrada. El aviso debe explicar que el incidente queda vinculado a la cuenta hasta que se elimina. El aviso y las condiciones de uso son un borrador propio, sin revisión legal (D36). El registro de errores y las métricas operativas (D32, D37) no guardan datos personales ni usan SDK de analítica de terceros; la sección de seguridad de los datos de Play lo declara así. La app se lanza por etapas: prueba cerrada, prueba abierta y producción (D38). El repositorio es privado (D34); aun así, ningún secreto va en Git.

---

## 15. Registro de decisiones

| Fecha | Decisión | Motivo |
|---|---|---|
| 2026-12-07 | Enfoque en Santa Cruz de la Sierra con zona piloto | Coincide con el informe y con la experiencia del jurado. *Reemplazada el 2026-12-08: cobertura de toda la ciudad.* |
| 2026-12-07 | Alcance completo, niveles 1 a 3 | Pedido del equipo. |
| 2026-12-07 | Mapa OSM en servidor privado | Pedido del equipo; la política de uso de tiles de OSM no permite usarlo en producción. *Concretada el 2026-12-08: `maps.devhooh.com`.* |
| 2026-12-07 | Grafo propio en .NET en lugar de un motor externo | Restricciones dinámicas directas y valor académico. *Ajustada el 2026-12-08: ruteo híbrido; el grafo propio pasa a Rust (D43).* |
| 2026-12-07 | App ciudadana como PWA | El jurado reporta sin instalar nada. *Reemplazada el 2026-12-08: Android nativa.* |
| 2026-12-07 | Cuadrillas en tablas nuevas | Proteger el módulo de cortes y reconexiones. |
| 2026-12-08 | Propuestas de diseño con mapas reales de OpenStreetMap | Pedido del equipo; solo diseño, sin implementación. |
| 2026-12-08 | Sin fecha límite; etapas con dependencias en lugar de semanas; se quita el recorte por fecha | "Es lo de menos, esto lo debemos desarrollar dure lo que dure." |
| 2026-12-08 | Todo real: sin datos de demostración en producción | "Ya no haremos demo, lo haremos todo real." |
| 2026-12-08 | Se consume `maps.devhooh.com` y no se modifica `map-server/`; se quitan Planetiler, estilos propios, Nominatim, relieve y mapa base satelital; los dominios de la app se suman a `CORS_ORIGINS` solo como ajuste operativo, a confirmar | "No tocarlo." |
| 2026-12-08 | Ruteo híbrido: OSRM para ruteo normal y ajuste; grafo .NET para restricciones y accesibilidad; misma instantánea OSM registrada | "Híbrido." *Ajustada el 2026-12-08 por D43: el grafo propio es el motor Rust `alerta-core` llamado desde .NET.* |
| 2026-12-08 | Capas satelitales como PMTiles raster subidos a `/tiles/` con el script existente (propuesta, confirmar). *Confirmada más abajo.* | Respuesta a "¿Eso lo podemos establecer en el servidor de mapas?" |
| 2026-12-08 | Cobertura de toda Santa Cruz; Plan 3000 solo para la primera validación en campo | "Toda Santa Cruz." |
| 2026-12-08 | El equipo valida y actúa como cuadrilla; contacto institucional opcional | "Nosotros, por ahora." |
| 2026-12-08 | Identidad con Google; reportar requiere cuenta; límites y roles por cuenta | "Por oauth google." |
| 2026-12-08 | Fotos ciudadanas solo internas, sin EXIF | "Solo internas." |
| 2026-12-08 | Endpoints públicos de alerta de lluvia y accesibilidad por hexágono | D8: "Sí, ambos." |
| 2026-12-08 | Sin planificación en horas; reglas de desarrollo con IA | "NO interesa porque lo desarrollaremos con IA." |
| 2026-12-08 | Sin frentes fijos: backlog de paquetes con revisión cruzada | "Cualquiera hace lo que puede hasta acabar." |
| 2026-12-08 | App ciudadana Android nativa (Kotlin + Compose); iPhone fuera por ahora | "Android nativa." |
| 2026-12-08 | Una sola app nueva, Alerta Cruceña, con roles; módulo Gradle nuevo en `mobile/`; GeoIT Operaciones sin cambios | "Una app con roles." |
| 2026-12-08 | Notificaciones FCM por zona H3 y lugares guardados | "Sí, por zona." |
| 2026-12-08 | Fotos 90 días, incidente siempre; desvinculación de la cuenta a los 90 días (propuesta). *Desvinculación a los 90 días descartada más abajo.* | "Fotos 90 días, incidente siempre." |
| 2026-12-08 | Feria con el sistema real; Modo feria con datos reales; video de respaldo | "Sí, con el sistema real." |
| 2026-12-09 | Se retira el Modo feria de la web (`/feria`): no es parte del producto. La presentación usa la Sala de situación y el mapa público reales. | "Ademas el modo feria jamas lo debiste implementar porque eso no es parte del proyecto, eso es solo una implementacion!!!!!!" |
| 2026-12-08 | Voseo cruceño en todas las interfaces | "Voseo cruceño." |
| 2026-12-08 | Direcciones de diseño elegidas (sección 16) | D7: "Mi recomendación." |
| 2026-12-08 | `alerta.devhooh.com` y dominio de API (propuesta, confirmar). *Confirmada más abajo.* | "Alerta Cruceña en devhooh.com." |
| 2026-12-08 | D23: problemas urbanos amplios en cuatro categorías (Agua y drenaje, Tránsito y vías, Servicios y limpieza, Riesgo); análisis de anegamiento solo para Agua y drenaje | "Problemas urbanos amplios"; las cuatro categorías elegidas. |
| 2026-12-08 | D24: mapa web público de solo lectura en `alerta.devhooh.com`; reportar solo desde Android; el QR de la feria apunta ahí | "Sí (recomendado)." |
| 2026-12-08 | D25: nada se publica sin revisión humana; push opcional a validadores | "Solo validación humana." |
| 2026-12-08 | D26: población de grilla modelada (Kontur o WorldPop); P3 se reduce a elegir verificando licencia, fecha, resolución y atribución | "Kontur o WorldPop." |
| 2026-12-08 | D27: estado nuevo Derivado, publicado con "Derivado a &lt;entidad&gt;" | "Derivar y seguir (recomendado)." |
| 2026-12-08 | D28: derivar solo muestra entidad y canal oficial, sin correo automático | "Solo etiqueta y enlace." |
| 2026-12-08 | D29: solo calle anegada, calle bloqueada, árbol caído y cable caído crean restricciones de ruteo | "Solo las que impiden pasar." |
| 2026-12-08 | D30: el equipo entra con Google o cuenta local vinculadas; cierra P8 | "Ambos." |
| 2026-12-08 | D31: vigencia por defecto configurable por tipo, ajustable por el validador | "Según categoría (recomendado)." |
| 2026-12-08 | D22 final: `alerta.devhooh.com`, `api-alerta.devhooh.com` y `alerta.devhooh.com/panel`; cierra P1 | "Separados (recomendado)." |
| 2026-12-08 | D32: operación completa (respaldos con prueba de restauración, monitoreo, errores, métricas) dentro de la Etapa 11 | "Completo (recomendado)." |
| 2026-12-08 | D12 final: PMTiles raster con `upload-data.sh` desde la máquina con la copia del mapa base, nunca con `--delete`; cierra P6 | "Sí (recomendado)." |
| 2026-12-08 | D19 final: sin desvinculación a los 90 días; el incidente queda vinculado mientras exista la cuenta | Sobre anonimizar a los 90 días: "No." |
| 2026-12-08 | D33: Luis Janco es titular de Google Play, Firebase y Copernicus; cierra P4, P5 y P11 | "Luis Janco." |
| 2026-12-08 | D34: repositorio privado | "Privado." |
| 2026-12-08 | D35: pronóstico y lluvia observada solo de Open-Meteo; P9 sigue abierto | "Open-Meteo (recomendado)." |
| 2026-12-08 | D36: aviso de privacidad y condiciones de uso como borrador propio, sin revisión legal | "Solo nuestro borrador." |
| 2026-12-08 | D37: métricas operativas con datos propios; sin Firebase Analytics ni otro SDK de terceros | "Operativas, sin rastreo (recomendado)." |
| 2026-12-08 | D38: lanzamiento en Play por etapas (cerrada, abierta, producción); requisitos a verificar (P14) | "Por etapas (recomendado)." |
| 2026-12-08 | D39: canal desbordado y sumidero tapado crean `Penalizacion`, no `Bloqueo`; amplía D29 | "Penalizar, no bloquear (recomendado)." |
| 2026-12-08 | D40: rutas en la web solo con Google; el mapa se ve sin sesión; se descarta la lectura previa de rutas anónimas con límite por IP | "Solo con Google." |
| 2026-12-08 | D41: vigencias propuestas en uso, recalibradas con el tiempo observado hasta resolver | "Usar las propuestas y ajustar con datos." |
| 2026-12-08 | D42: Ilse Romero administradora en Play Console, Firebase y Google Cloud donde se pueda | "Sí (recomendado)." |
| 2026-12-08 | D43: motor geoespacial único en Rust (`engine/`: `alerta-core`, `alerta-build`) para la API (`csbindgen`), el navegador (`wasm-bindgen`) y Android (UniFFI); reemplaza el grafo .NET de D10; nueva Etapa 4b, PT-52 a PT-64 y V38 a V42; diagramas en `design/alerta-crucena-arquitectura/` | "Me parece perfecto! incorporalo y diseña el diagrama de arquitectura y despligue en html por favor" |
| 2026-12-08 | Sección 17: stack tecnológico por capa, con lo no implementado marcado como "Nuevo" | Manteniendo el stack actual y sumando las mejores tecnologías para cada capa (D43). |

---

## 16. Propuestas de diseño

Prototipos HTML interactivos. **No son código de producción** y son el único lugar, junto con las pruebas, donde se permiten datos de demostración. Usan una instantánea real de OpenStreetMap incrustada (`docs/fair/mapas-osm/`); los incidentes, cuadrillas, poblaciones y tiempos son de demostración.

### 16.1 Direcciones elegidas (D7)

| Superficie | Carpeta | Elegida | Se implementa como |
|---|---|---|---|
| Web institucional | `design/alerta-crucena-web/` | 01 Sala de situación + 02 Mesa de escenarios + 03 Modo feria | Panel del equipo en `alerta.devhooh.com/panel`: operación (Etapa 5), análisis (Etapa 9) y presentación (Etapa 13), en el frontend existente. |
| Mapa web público (D24) | Sin prototipo propio | Se deriva de 03 Ruta segura en versión de solo lectura | `alerta.devhooh.com` (Etapa 5, PT-43). |
| App, modo Ciudadano | `design/alerta-crucena-movil-ciudadana/` | 03 Ruta segura como base + botón de reporte rápido de 01 Radar de calle | Pantallas Compose nativas en Alerta Cruceña (Etapa 6). |
| App, modo Cuadrilla | `design/alerta-crucena-movil-cuadrillas/` | 01 Modo misión + modo de botones grandes de 03 Manos libres como opción | Pantallas Compose nativas en Alerta Cruceña (Etapa 7). |

### 16.2 Correcciones pendientes antes de implementar

- [ ] Etiquetas que chocan con los íconos de hospital.
- [ ] Nombres de calle genéricos: usar los nombres reales de OSM.
- [ ] Tono: pasar todo el texto a voseo cruceño ("Reportá", "Escaneá", "Elegí").
- [ ] Reporte por categoría y tipo (sección 3.1), aviso de seguridad de Riesgo y etiqueta "Derivado a &lt;entidad&gt;" en el modo Ciudadano y en la Sala de situación.
- [ ] Versión de solo lectura de Ruta segura para el mapa web público, con invitación a instalar la app para reportar.
- [ ] Notas al pie recortadas en Ciudadano 03 (Ruta segura).
- La corrección de los mapas vacíos de Cuadrillas 02 ya no aplica: esa dirección no se eligió.

### 16.3 Notas

- Las rutas de los prototipos usan geometría simplificada, sin sentido de circulación. La red real se construye con los nodos OSM (Etapa 4).
- El QR de los prototipos es ilustrativo y no se puede escanear. El QR real del Modo feria apunta al mapa web público `alerta.devhooh.com`.
- Los mapas de diseño se regeneran con `docs/fair/mapas-osm/generador/`. En la implementación, los mapas vienen de `maps.devhooh.com`.
- Los diagramas de arquitectura y de despliegue (D43) están en `design/alerta-crucena-arquitectura/01-arquitectura.html` y `design/alerta-crucena-arquitectura/02-despliegue.html`.

---

## 17. Stack tecnológico

Se mantiene el stack actual y se suma la mejor herramienta para cada capa (D43). **Nuevo** marca lo que todavía no está en el repositorio.

### 17.1 Backend

| Tecnología | Uso | Estado |
|---|---|---|
| C# con ASP.NET Core (.NET 10), Minimal APIs | API de Alerta Cruceña en `api-alerta.devhooh.com` | Existente (endpoints nuevos) |
| NetTopologySuite y ProjNet | Geometrías y transformación de coordenadas en la API | Existente |
| Microsoft.Data.SqlClient | Acceso a SQL Server | Existente |
| JWT Bearer | Sesión emitida por la API | Existente |
| Google Sign-In (validación del ID token) | `POST /api/auth/google` (D13) | Nuevo |
| SignalR | Tiempo real en `/hubs/operacion` | Nuevo |
| Firebase Cloud Messaging (Admin SDK) | Notificaciones por zona (D18) | Nuevo |
| `alerta-core` por P/Invoke (`csbindgen`) | Ruteo con restricciones, accesibilidad, Gi* y DBSCAN (D43) | Nuevo |
| xUnit | Pruebas unitarias | Existente |
| Testcontainers (SQL Server) | Pruebas de integración | Nuevo |

### 17.2 Base de datos

| Tecnología | Uso | Estado |
|---|---|---|
| SQL Server / SQL Server Express | Base del SIG y de Alerta Cruceña | Existente |
| Tipo `geometry` con SRID 4326 | Almacenamiento de geometrías | Existente |
| Índices espaciales | Consultas por área visible y por tramo | Existente (tablas nuevas) |
| Celdas H3 como columnas | Lugares guardados, avisos por zona y agregación por hexágono | Nuevo |

### 17.3 Web

| Tecnología | Uso | Estado |
|---|---|---|
| React 19, TypeScript 5.8, Vite 6 | Panel del equipo y mapa web público | Existente |
| Tailwind CSS 4, Radix UI, lucide-react | Interfaz y componentes | Existente |
| React Router 7 | Navegación (`/panel` y mapa público) | Existente |
| MapLibre GL JS con protocolo `pmtiles` | Mapa con estilos de `maps.devhooh.com`; reemplaza Leaflet (Etapa 2) | Nuevo |
| `alerta-core` en WebAssembly (`wasm-bindgen`/`wasm-pack`) | Recálculo en vivo en la Mesa de escenarios (D43) | Nuevo |
| Vitest y Testing Library | Pruebas unitarias y de componentes | Existente |
| Playwright | Pruebas de punta a punta (Etapa 12) | Nuevo |

### 17.4 Android

| Tecnología | Uso | Estado |
|---|---|---|
| Kotlin 2.0, Jetpack Compose | App Alerta Cruceña (D16) | Existente en GeoIT Operaciones; app nueva |
| Hilt, Navigation Compose | Inyección de dependencias y navegación por rol | Existente |
| Retrofit y OkHttp | Cliente de la API | Existente |
| Room y WorkManager | Cola sin conexión con clave de idempotencia; copia local de restricciones | Existente |
| CameraX, Play Services Location, ML Kit | Foto, GPS y escaneo | Existente |
| MapLibre Native | Mapa con estilos de `maps.devhooh.com` | Nuevo |
| Google Sign-In (Credential Manager) | Inicio de sesión (D13) | Nuevo |
| Firebase Cloud Messaging | Avisos por zona (D18) | Nuevo |
| `alerta-core` por UniFFI | Ruteo sin conexión de cuadrillas (D43) | Nuevo |
| minSdk 26, targetSdk 35, Java 17 | Plataforma objetivo | Existente |

### 17.5 Motor geoespacial en Rust (`engine/`)

| Tecnología | Uso | Estado |
|---|---|---|
| Workspace de Cargo | `alerta-core`, `alerta-build` y crates de enlace | Nuevo |
| `alerta-core` | Grafo CSR, Dijkstra y A* con `Bloqueo`/`Penalizacion` y `SinRuta`, accesibilidad multiorigen, Gi* y DBSCAN | Nuevo |
| `h3o` | Hexágonos H3 | Nuevo |
| `rstar` | R-tree para ajustar puntos a la red en UTM 20S (EPSG:32720) | Nuevo |
| `alerta-build` | Importación del `.osm.pbf` de Geofabrik, carga en SQL Server y archivo de grafo versionado | Nuevo |
| `csbindgen` | ABI C para P/Invoke desde .NET | Nuevo |
| `wasm-bindgen` y `wasm-pack` | Paquete WebAssembly para el navegador | Nuevo |
| UniFFI y `cargo-ndk` | Enlace Kotlin y compilación para las ABI de Android | Nuevo |
| `proptest`, `cargo-fuzz`, `criterion` | Pruebas de propiedades, fuzzing del lector OSM y benchmarks en CI | Nuevo |
| Suite de equivalencia | Mismos casos, resultados idénticos en .NET, WASM y Android | Nuevo |

### 17.6 Servidor de mapas `maps.devhooh.com` (no se modifica, D11)

| Tecnología | Uso | Estado |
|---|---|---|
| nginx 1.30 | Servidor de archivos y proxy | Existente |
| PMTiles con esquema OpenMapTiles 3.x, z0–14, estilos Bright y Dark | Mapa base vectorial | Existente |
| OSRM v26.11, MLD, perfil `car` | Ruteo normal y `/nearest` | Existente |
| Photon 1.0 | Búsqueda y geocodificación inversa | Existente |
| Extracto de Bolivia de Geofabrik | Fuente OSM compartida con `alerta-build` | Existente |

### 17.7 Análisis

| Tecnología | Uso | Estado |
|---|---|---|
| Python con geopandas, rasterio, rioxarray y pystac-client | Susceptibilidad y procesamiento satelital fuera de línea (GDAL debajo) | Nuevo |
| Sentinel-1 y Sentinel-2 (Copernicus) | Agua por radar, NDVI y NDBI | Nuevo |
| Open-Meteo | Pronóstico y lluvia observada (D35) | Nuevo |
| Kontur Population o WorldPop | Población por hexágono (D26, P3) | Nuevo |
| Gi* y DBSCAN (en `alerta-core`), AHP (en Python) | Estadística espacial y evaluación multicriterio | Nuevo |

### 17.8 Infraestructura y operación

| Tecnología | Uso | Estado |
|---|---|---|
| Docker Compose en Coolify con Traefik y HTTPS | Despliegue del recurso del SIG | Existente |
| Dominios `alerta.devhooh.com`, `alerta.devhooh.com/panel`, `api-alerta.devhooh.com` y `maps.devhooh.com` | Mapa público, panel, API y servidor de mapas (D22) | Nuevo (salvo `maps.devhooh.com`) |
| GitHub Actions (alojamiento del repositorio **a confirmar**) | CI de backend, web, Android y matriz de Rust | Nuevo |
| Respaldos diarios de SQL Server con prueba de restauración | D32 | Nuevo |
| Monitoreo de disponibilidad y registro de errores (herramienta **a definir**) | D32 | Nuevo |
| k6 | Prueba de carga (Etapa 12) | Nuevo |
