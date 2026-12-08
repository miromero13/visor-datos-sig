# Plan de implementación — Alerta Cruceña sobre VisorDatosSIG

**Qué se construye:** una plataforma SIG para Santa Cruz de la Sierra que **anticipa, detecta y responde** a calles anegadas o bloqueadas. Reutiliza VisorDatosSIG (API, SQL Server espacial, web y app Android) y agrega una aplicación ciudadana, un ruteo con restricciones temporales, cuadrillas de drenaje, análisis espacial y teledetección. El mapa base y los servicios geográficos se sirven desde un servidor propio, sin depender de los servidores públicos de OpenStreetMap.

**Equipo:** Ilse Romero y Luis Janco.
**Duración estimada:** 16 semanas en dos frentes paralelos. Hay que ajustarla a la fecha real de la feria (ver [Recorte por fecha](#14-recorte-si-la-feria-llega-antes)).
**Estado:** propuesta de plan. Ninguna fase está iniciada.

---

## 1. Resumen en una página

| Pregunta | Respuesta |
|---|---|
| ¿Qué problema resuelve? | Los anegamientos recurrentes de Santa Cruz: calles intransitables, canales y sumideros tapados, barrios que pierden acceso a servicios de emergencia. |
| ¿Qué es lo novedoso? | El mapa deja de ser una ilustración: predice tramos susceptibles, recibe reportes ciudadanos, recalcula rutas y accesibilidad en vivo, y despacha cuadrillas con evidencia. |
| ¿Qué se conserva del informe? | Todo su núcleo: reportar, validar, asociar el incidente a un tramo y calcular rutas alternativas con restricciones temporales. |
| ¿Qué se reutiliza del proyecto? | API ASP.NET Core, SQL Server con tipos espaciales, importador y transformación de coordenadas, grafo vial con Dijkstra, asignaciones, seguimiento GPS y app Android con evidencia y sincronización. |
| ¿Qué se corrige obligatoriamente? | La red vial cargada es de San Ignacio de Velasco: hay que cargar la de Santa Cruz. Antes de exponer el sistema al público hay que corregir las fallas de seguridad detectadas en la auditoría. |
| ¿Dónde se valida? | En una **zona piloto** (a definir: Plan 3000 / Distrito 8 o la cuenca del canal Guapilo). Las capas pueden cubrir toda la ciudad. |
| ¿Qué se muestra en la feria? | Un ciclo completo en vivo: reporte por QR → validación → ruta recalculada y barrios aislados → orden a cuadrilla → ejecución con foto → tramo rehabilitado. |

---

## 2. Decisiones pendientes (bloquean la Semana 1)

| # | Decisión | Quién | Por qué importa |
|---|---|---|---|
| D1 | Fecha de la feria y criterios de evaluación | Equipo | Define el recorte del alcance y la prioridad de cada fase. |
| D2 | Zona piloto | Equipo | Define qué datos se validan en campo y dónde se hace la demo. |
| D3 | Servidor privado: proveedor, CPU, RAM, disco y dominio | Equipo | Dimensiona el servidor de mapas, la base de datos y el TLS. |
| D4 | Contacto institucional (alcaldía, SEARPI, bomberos) | Equipo | Una carta de interés es el diferenciador más fuerte frente al jurado. |
| D5 | Reparto de frentes de trabajo (sección 10) | Ilse y Luis | La propuesta se puede ajustar a las fortalezas de cada uno. |
| D6 | Cuentas para datos satelitales (Copernicus Data Space o Microsoft Planetary Computer) | Luis | Sin cuenta no se pueden descargar escenas Sentinel. |
| D7 | Dirección de diseño elegida para cada superficie (sección 16) | Ilse y Luis | Define qué se implementa en las Fases 3 y 4. |
| D8 | ¿El ciudadano ve la alerta de lluvia y el acceso a hospitales? | Equipo | Las propuestas de la app ciudadana los muestran, pero en la sección 8 esos servicios son solo para supervisores. Si se aprueba, hay que agregar endpoints públicos de solo lectura. |

---

## 3. Alcance por niveles

| Nivel | Contenido | Prioridad |
|---|---|---|
| **1. Núcleo del informe** | Red vial de Santa Cruz, reporte ciudadano, validación web, asociación incidente–tramo y ruteo con restricciones temporales | **Imprescindible** |
| **2. Ciclo operativo** | Tiempo real, cuadrillas de drenaje en la app Android, accesibilidad a servicios de emergencia | **Imprescindible para ganar** |
| **3. Análisis avanzado** | Susceptibilidad a anegamiento, zonas de concentración de reportes, alertas por pronóstico de lluvia, Sentinel-2 y Sentinel-1 | Diferenciador |

**Fuera de alcance:** navegación giro a giro, simulación hidráulica, restricciones de giro, integración con WhatsApp, inteligencia artificial generativa y cobertura de otras ciudades.

---

## 4. Estado actual que condiciona el plan

Basado en la revisión del repositorio. Las rutas son relativas a la raíz.

| Área | Estado actual | Implicancia |
|---|---|---|
| Mapas web | Leaflet en `MapPage`, `AssignmentPage` y `MonitoringPage`; MapLibre solo en `Map3D.tsx` | Unificar en MapLibre GL JS. |
| Mapas base | Tiles de `tile.openstreetmap.org`, OpenTopoMap y Esri World Imagery; relieve 3D desde `elevation-tiles-prod` de AWS | Todo pasa al servidor propio. La política de uso de tiles de OSM no permite usarlo como servidor de producción. |
| Android | Sin librería de mapas; Retrofit, Room, WorkManager, CameraX, OCR y GPS | Agregar MapLibre Native para las cuadrillas. |
| Red vial | `dbo.Vias` sin sentido de circulación ni clase de vía usada en el grafo; nodos por coordenadas redondeadas | Construir el grafo desde los nodos OSM, que ya traen topología. |
| Asignaciones | `TipoAsignacion` restringido a `Corte` y `Reconexion`; detalles atados a `CodigosFijos` | Las cuadrillas de drenaje van en tablas nuevas para no romper el módulo de agua. |
| Tiempo real | No existe | Agregar SignalR. |
| Despliegue | `compose.yaml` solo con la API; sin contenedor del frontend; sin CI | Armar el despliegue completo y la integración continua. |
| Pruebas | 12 archivos de pruebas en backend, 14 en frontend y 1 en mobile; no se ejecutaron en la auditoría | Primero comprobar que pasen; después agregar las pruebas nuevas. |
| Seguridad | Hallazgos de la auditoría (Fase 1, apartado 1.1) | Corregir antes de abrir reportes públicos. |

---

## 5. Arquitectura objetivo

```mermaid
flowchart LR
    subgraph Clientes
        PWA[App ciudadana PWA<br/>Alerta Cruceña]
        WEB[Web institucional<br/>supervisión y análisis]
        AND[App Android<br/>cuadrillas y cortes]
        PANT[Pantalla de feria<br/>modo presentación]
    end

    subgraph Servidor privado
        PROXY[Caddy<br/>TLS y proxy inverso]
        API[API ASP.NET Core<br/>REST + SignalR]
        TILES[Servidor de tiles<br/>PMTiles: mapa, relieve, satélite]
        GEO[Nominatim<br/>búsqueda de direcciones]
        DB[(SQL Server<br/>geometry SRID 4326)]
        FILES[(Evidencias<br/>almacenamiento privado)]
    end

    subgraph Procesamiento offline
        ETL[Importador OSM<br/>red vial y servicios]
        PY[Análisis Python<br/>susceptibilidad y satélite]
        BUILD[Planetiler<br/>generación de tiles]
    end

    PWA & WEB & AND & PANT --> PROXY
    PROXY --> API & TILES & GEO
    API --> DB & FILES
    ETL --> DB
    PY --> DB & TILES
    BUILD --> TILES
    METEO[Pronóstico de lluvia<br/>Open-Meteo] --> API
```

### Principios

1. **Un solo motor cartográfico:** MapLibre GL JS en la web y MapLibre Native en Android, con el mismo estilo.
2. **El servidor es la autoridad:** toda regla de permisos, validación y pertenencia se comprueba en la API.
3. **El procesamiento pesado se hace antes de la feria:** satélite, susceptibilidad y tiles se calculan offline; en vivo solo se ejecutan ruteo, accesibilidad y tiempo real.
4. **Datos reales y simulados separados:** toda capa simulada se rotula como tal en la interfaz y en el informe.
5. **El módulo de agua no se toca:** las funciones nuevas usan tablas y endpoints propios.

---

## 6. Fases

Cada fase indica responsable, entregables y criterios de aceptación. Una fase se cierra cuando sus criterios se **observan**, no cuando el código está escrito.

### Fase 0 — Preparación (Semana 1, ambos)

- Resolver D1–D6.
- Ejecutar las suites actuales (`dotnet test`, `npm test -- --run`, `./gradlew test`) y registrar qué pasa y qué falla.
- Crear el tablero de tareas, la estrategia de ramas y la plantilla de PR (sección 11).
- Definir el **contrato de datos de la red vial** (sección 7.1), porque une los dos frentes.
- Redactar el **protocolo de evento de lluvia** (sección 9): la temporada de lluvias es noviembre–marzo y un evento real puede ocurrir en cualquier momento del plan.

**Aceptación**
- [ ] Decisiones D1–D6 registradas.
- [ ] Resultado de las suites actuales documentado.
- [ ] Contrato de la red vial firmado por ambos.

---

### Fase 1 — Cimientos (Semanas 2–3)

#### 1.1 Seguridad y calidad — Ilse

| Hallazgo | Corrección | Criterio de aceptación |
|---|---|---|
| `/api/mobile/ejecutar-corte` no verifica que la tarea pertenezca al operador | Pasar la identidad al servicio y filtrar por usuario y asignación | Prueba: un operador no puede ejecutar una tarea ajena; recibe 403/404 y los datos quedan sin cambios. |
| Evidencias con cualquier extensión, servidas públicamente | Lista blanca de formatos (JPEG, PNG, WebP), verificación del contenido, eliminación de metadatos EXIF y descarga por endpoint autorizado | Prueba: HTML o SVG rechazados; una foto sin sesión no se descarga. |
| `ex.Message` de SQL en respuestas de asignaciones | Mensaje genérico; el detalle solo en el log | Prueba: la respuesta no contiene texto de SQL. |
| CORS acepta cualquier `localhost` con credenciales | Orígenes explícitos por entorno | Prueba de orígenes permitidos y rechazados. |
| Cookies JWT con antiforgery deshabilitado en endpoints que modifican datos | Revisar SameSite y antiforgery por endpoint | Pruebas de solicitudes cruzadas. |
| Android permite HTTP sin cifrar | `network_security_config` solo para desarrollo | La build de release rechaza HTTP. |
| `chmod -R 777` en el Dockerfile | Usuario sin privilegios y permisos mínimos | El contenedor corre sin root. |

También:
- Integración continua con GitHub Actions: backend, frontend, build web y pruebas unitarias Android.
- Pruebas de integración con SQL Server en contenedor (Testcontainers) para los servicios nuevos.

#### 1.2 Servidor de mapas propio — Luis

| Componente | Decisión | Detalle |
|---|---|---|
| Datos fuente | Extracto de Bolivia de Geofabrik (`.osm.pbf`) | Actualización mensual programada. |
| Generación de tiles vectoriales | Planetiler con el esquema OpenMapTiles | Produce un único archivo PMTiles. |
| Servicio | Martin, o Caddy sirviendo PMTiles por rangos HTTP | Sin base de datos adicional. |
| Estilo | Estilo compatible con OpenMapTiles, adaptado a la identidad del proyecto | Fuentes y sprites alojados en el mismo servidor. |
| Relieve 3D | Terrain-RGB generado desde Copernicus GLO-30 | Reemplaza los tiles de AWS. |
| Imagen satelital | Mosaico Sentinel-2 propio sin nubes, en raster PMTiles | Reemplaza Esri World Imagery. |
| Búsqueda de direcciones | Nominatim con el extracto de Bolivia | Nivel "Should": se puede recortar. |
| Atribución | "© OpenStreetMap contributors", "© OpenMapTiles", "Contiene datos modificados de Copernicus Sentinel" | Obligatoria por licencia (ODbL y CC BY). |

**Aceptación**
- [ ] Mapa base, relieve y satélite cargan desde el dominio propio, verificado en la pestaña de red del navegador.
- [ ] Ninguna página pide tiles a `tile.openstreetmap.org`, Esri ni AWS.
- [ ] La atribución es visible en web y Android.
- [ ] Hay un script reproducible que regenera los tiles desde cero.

---

### Fase 2 — Red vial de Santa Cruz y ruteo con restricciones (Semanas 4–6)

#### 2.1 Importación OSM — Luis (datos) con Ilse (esquema)

- Recortar el extracto al área metropolitana con `osmium`.
- Filtrar vías transitables por `highway` y excluir peatonales cuando el modo sea vehicular.
- **Partir cada vía en los nodos compartidos.** OSM ya trae la topología: dos calles que se cruzan comparten un nodo, y un puente o túnel no comparte nodos con la calle de abajo. Esto corrige el problema actual de conectar solo los extremos.
- Conservar `oneway`, `highway`, `maxspeed`, `bridge`, `tunnel`, `layer` y `name`.
- Importar servicios de emergencia: `amenity=hospital|clinic|fire_station|police`.
- Importar la red de drenaje: `waterway=canal|drain|ditch`.
- Cargar todo en tablas nuevas (sección 7). `dbo.Vias` queda intacta para el módulo de San Ignacio.
- Herramienta: un comando de la API (`--import-osm`), siguiendo el patrón existente de `--migrate-database`, o un script Python con `pyosmium` que genere CSV para carga masiva. **Recomendación:** script Python, porque también lo usa el análisis.

#### 2.2 Grafo y ruteo — Ilse

| Tema | Decisión |
|---|---|
| Motor | Mantener el grafo propio en .NET: demuestra los conceptos de la materia y las restricciones dinámicas son directas. Valhalla queda como referencia opcional para comparar resultados. |
| Peso | Tiempo = longitud / velocidad según la clase de vía (tabla configurable); la distancia se informa aparte. |
| Sentido | Respetar `oneway` (aristas dirigidas). |
| Restricción por incidente | `Bloqueo` elimina la arista; `Penalizacion` multiplica su costo; ambas con vigencia desde–hasta. |
| Ajuste a la red | Proyección del punto al tramo en UTM 20S (EPSG:32720), que ya soporta el importador, no en grados. |
| Sin camino | Respuesta explícita `SinRuta`, sin unir puntos con líneas rectas. |
| Distancia reportada | Incluir los tramos de acceso al principio y al final, corrigiendo la asimetría actual. |
| Rendimiento | Grafo en memoria con invalidación cuando cambia una restricción. Meta a **medir**: ruta en menos de 500 ms en la zona piloto. |

**Aceptación**
- [ ] Pruebas: un cruce intermedio conecta; un puente no conecta con la calle de abajo; una calle de sentido único no se recorre al revés.
- [ ] Pruebas: un bloqueo vigente desvía la ruta; uno vencido ya no la afecta; sin alternativa se devuelve `SinRuta`.
- [ ] Ruta de referencia en la zona piloto revisada visualmente contra el mapa.
- [ ] Tiempo de respuesta medido y registrado.

---

### Fase 3 — Incidentes ciudadanos y validación (Semanas 4–8)

#### 3.1 Backend de incidentes — Ilse

Flujo de estados:

```mermaid
stateDiagram-v2
    [*] --> Pendiente: reporte ciudadano
    Pendiente --> Validado: supervisor asocia tramos y vigencia
    Pendiente --> Rechazado: falso, duplicado o fuera de zona
    Pendiente --> Fusionado: mismo incidente que otro
    Validado --> Resuelto: cuadrilla o supervisor
    Validado --> Expirado: vence la vigencia
    Resuelto --> [*]
    Expirado --> [*]
    Rechazado --> [*]
```

- La validación crea las restricciones de tramo; resolver o expirar las desactiva.
- Agrupación de reportes cercanos en espacio y tiempo (DBSCAN; radio y ventana configurables) para sugerir fusiones.
- Asociación sugerida al tramo más cercano y confirmada por el supervisor.
- Expiración automática con un servicio en segundo plano.
- **Reportes anónimos:** sin cuenta, con límite de envíos por dispositivo e IP, identificador de seguimiento, EXIF eliminado de la foto y **sin publicar nada que no esté validado**.

#### 3.2 Tiempo real — Ilse

Hub SignalR `/hubs/operacion` con los eventos `IncidenteReportado`, `IncidenteValidado`, `RestriccionActivada`, `RestriccionLevantada`, `OrdenAsignada`, `OrdenEjecutada` y `EscenarioRecalculado`.

#### 3.3 App ciudadana PWA — Luis

**Decisión:** aplicación web instalable (PWA), no Android nativo. En la feria, el jurado escanea un QR y reporta sin instalar nada.

Pantallas:
1. Mapa con incidentes validados.
2. Reportar: tipo (calle anegada, calle bloqueada, sumidero tapado, canal desbordado), ubicación por GPS o tocando el mapa, foto opcional y descripción.
3. Seguimiento del reporte por código.
4. Ruta alternativa: origen, destino y ruta que evita los tramos afectados, con aviso si no hay alternativa.

#### 3.4 Web institucional — Luis

- Migrar `MapPage`, `AssignmentPage` y `MonitoringPage` de Leaflet a MapLibre.
- Bandeja de incidentes: lista y mapa sincronizados, validar, rechazar, fusionar y resolver.
- Editor de restricciones: elegir tramos en el mapa, tipo y vigencia.
- **Modo presentación** para la pantalla de la feria: mapa a pantalla completa con eventos en vivo.

**Aceptación**
- [ ] Un reporte enviado desde un celular aparece en la bandeja en menos de 2 segundos (medido).
- [ ] Un reporte no validado no aparece en el mapa público.
- [ ] Validar activa la restricción y la ruta cambia; resolver la levanta.
- [ ] Prueba de permisos: un ciudadano no puede validar ni ver reportes ajenos.
- [ ] La foto se publica sin metadatos de ubicación del dispositivo.

---

### Fase 4 — Cuadrillas de drenaje (Semanas 7–10) — Ilse

- Tablas propias de órdenes de cuadrilla (sección 7). El módulo de cortes y reconexiones queda igual.
- Desde la web, un incidente validado de tipo sumidero o canal genera una orden asignada a un operador.
- Android:
  - Agregar MapLibre Native con el mismo estilo del servidor propio.
  - Lista de órdenes, detalle con mapa y ruta, y ejecución con estado (`Resuelto`, `NoResuelto`, `Observado`), foto y GPS.
  - Cola offline con la misma estrategia de `PendingSyncWorker`, más una **clave de idempotencia** por ejecución para evitar duplicados al reintentar.
- Al ejecutar una orden como `Resuelto`, se resuelve el incidente y se levanta la restricción.

**Aceptación**
- [ ] Un operador ve solo sus órdenes y no puede ejecutar órdenes ajenas.
- [ ] Una ejecución sin conexión se envía al recuperarla, sin duplicarse.
- [ ] Las pruebas existentes del módulo de cortes siguen pasando.

---

### Fase 5 — Análisis espacial (Semanas 9–12) — Luis

#### 5.1 Accesibilidad a servicios de emergencia

- Unidad de análisis: hexágonos H3, porque no hay catastro abierto de la ciudad.
- Población por hexágono: Kontur Population o WorldPop. **Verificar licencia y resolución antes de usarlos.**
- Dijkstra multiorigen desde hospitales y bomberos con pesos de tiempo.
- Escenarios: **base** (sin incidentes), **actual** (restricciones vigentes) y **simulado** (tramos elegidos por el supervisor).
- Indicadores: minutos al servicio más cercano por hexágono, diferencia contra la base y **población que supera el umbral de minutos** (umbral configurable y justificado en el informe).

#### 5.2 Concentración de reportes

- Getis-Ord Gi* sobre conteos por hexágono, con ventana temporal elegible.
- Mapa de zonas con concentración estadísticamente significativa, sin interpretarlas como causa.

#### 5.3 Susceptibilidad a anegamiento por tramo

Evaluación multicriterio con pesos por AHP, informando el índice de consistencia.

| Variable | Fuente | Advertencia |
|---|---|---|
| Distancia a canales y drenajes | OSM `waterway` | La cobertura OSM de drenajes puede estar incompleta. |
| Superficie impermeable alrededor | Sentinel-2 (NDVI y NDBI, 10 m) | Es una medida indirecta. |
| Posición topográfica relativa | Copernicus GLO-30 | **30 m es grueso para una ciudad tan plana**: peso bajo. |
| Anegamientos históricos | Prensa y municipio, con fuente y fecha | Sesgo hacia zonas con más cobertura de prensa. |
| Reportes ciudadanos acumulados | Sistema propio | Disponible solo después de recibir reportes. |

- **Validación:** separar puntos históricos para prueba y medir el porcentaje que cae en tramos clasificados como alta susceptibilidad. Informar el resultado aunque sea modesto.
- **Presentación:** índice de susceptibilidad, nunca "predicción de inundación".

#### 5.4 Alertas por pronóstico de lluvia — Ilse (backend) y Luis (interfaz)

- Precipitación horaria de Open-Meteo para la zona piloto.
- Umbrales de alerta **calibrados con eventos históricos**, no inventados.
- Con alerta activa: lista priorizada de sumideros y canales cercanos a tramos de alta susceptibilidad, que se convierten en órdenes preventivas.

**Aceptación**
- [ ] Accesibilidad recalculada en vivo para la zona piloto en un tiempo medido y registrado.
- [ ] Resultados de validación de la susceptibilidad documentados, con sus limitaciones.
- [ ] Umbrales de alerta justificados con fuente.

---

### Fase 6 — Teledetección (Semanas 11–13) — Luis

| Producto | Datos | Método | Uso |
|---|---|---|---|
| Mosaico base | Sentinel-2 L2A, estación seca | Compuesto mediano sin nubes | Capa satelital propia. |
| Impermeabilidad | Sentinel-2 | NDVI y NDBI | Variable del modelo de susceptibilidad. |
| Agua tras una tormenta | Sentinel-1 GRD (VV) | Cambio entre una escena anterior y una posterior al evento | Contrastar con reportes. **Funciona mejor en zonas abiertas que entre edificios.** |

- Herramientas: Python con `pystac-client`, `rasterio`, `rioxarray` y `geopandas`; salida en COG y raster PMTiles.
- Todo en notebooks y scripts reproducibles dentro de `analysis/`. Los datos pesados quedan fuera de Git.

**Aceptación**
- [ ] Cada capa indica fecha de escena, sensor y procesamiento.
- [ ] Si no hubo un evento útil durante el plan, se informa y se usa un evento histórico documentado.

---

### Fase 7 — Integración, pruebas y evidencia (Semana 14, ambos)

- Prueba de punta a punta del guion de demo con Playwright.
- Prueba de carga con k6: N reportes simultáneos, con N definido según el público esperado en la feria.
- Ejecutar la matriz de validación (sección 9) y **registrar los resultados observados**, con fecha y evidencia.
- Revisión de seguridad final sobre los endpoints públicos.

### Fase 8 — Feria (Semanas 15–16, ambos)

| Entregable | Contenido |
|---|---|
| Informe | Actualizado según la evidencia: conclusiones que distingan lo implementado, lo validado y lo pendiente. |
| Lámina de conceptos SIG | Cada tema de la materia con el lugar del sistema donde se aplica (sección 12). |
| Póster | Problema, arquitectura, demo y resultados medidos. |
| Video de respaldo | 2–3 minutos con el ciclo completo, por si falla la red. |
| Pitch | 3 minutos, más preguntas frecuentes del jurado preparadas. |
| Kit offline | Laptop con todo el `docker compose`, router propio, IP fija y QR a la red local. |
| Congelamiento | Sin cambios de código en los últimos 5 días, salvo correcciones críticas. |

---

## 7. Modelo de datos nuevo

Scripts `11_` en adelante, agregados al orden de `DatabaseScriptRunner` y **idempotentes**.

### 7.1 Red vial (contrato entre los dos frentes)

| Tabla | Columnas principales |
|---|---|
| `RedVialNodos` | `IdNodo` BIGINT (ID de nodo OSM), `Geom` POINT |
| `RedVialTramos` | `IdTramo`, `OsmWayId`, `IdNodoOrigen`, `IdNodoDestino`, `Clase`, `SentidoUnico`, `Nombre`, `LongitudM`, `VelocidadKmh`, `EsPuente`, `EsTunel`, `Capa`, `Geom` LINESTRING, índice espacial |
| `Servicios` | `IdServicio`, `OsmId`, `Tipo` (Hospital, Clinica, Bomberos, Policia), `Nombre`, `Geom` |
| `RedDrenaje` | `IdDrenaje`, `OsmWayId`, `Tipo` (Canal, Drenaje, Zanja), `Nombre`, `Geom` |
| `ZonaPiloto` | `IdZona`, `Nombre`, `Geom` POLYGON |

### 7.2 Incidentes y restricciones

| Tabla | Columnas principales |
|---|---|
| `Incidentes` | `IdIncidente` GUID, `CodigoSeguimiento`, `Tipo`, `Estado`, `Geom`, `Descripcion`, `FotoRuta`, `Origen` (Ciudadano, Cuadrilla, Supervisor), `ReportanteHash`, `FechaReporte`, `IdValidador`, `FechaValidacion`, `VigenteHasta`, `IdIncidenteFusion` |
| `RestriccionesTramo` | `IdRestriccion`, `IdTramo`, `IdIncidente`, `Tipo` (Bloqueo, Penalizacion), `Factor`, `Desde`, `Hasta`, `Activa` |
| `AnegamientosHistoricos` | `IdRegistro`, `Geom`, `Fecha`, `Fuente`, `Url`, `Confiabilidad` |

### 7.3 Cuadrillas

| Tabla | Columnas principales |
|---|---|
| `OrdenesCuadrilla` | `IdOrden`, `IdIncidente`, `IdOperador`, `Tipo` (Correctiva, Preventiva), `Estado`, `Prioridad`, `FechaAsignacion` |
| `EjecucionesCuadrilla` | `IdEjecucion`, `IdOrden`, `ClaveIdempotencia` UNIQUE, `Resultado`, `Observacion`, `FotoRuta`, `Geom`, `FechaDispositivo`, `FechaRecepcion` |

### 7.4 Análisis

| Tabla | Columnas principales |
|---|---|
| `Hexagonos` | `IdHex` (índice H3), `Resolucion`, `Poblacion`, `FuentePoblacion`, `Geom` |
| `SusceptibilidadTramo` | `IdTramo`, `Indice`, `Clase`, `VersionModelo`, valores de cada variable |
| `EscenariosAccesibilidad` | `IdEscenario`, `Tipo` (Base, Actual, Simulado), `Fecha`, tramos involucrados |
| `ResultadosAccesibilidad` | `IdEscenario`, `IdHex`, `TipoServicio`, `Minutos` |

---

## 8. API nueva

| Método y ruta | Acceso | Propósito |
|---|---|---|
| `POST /api/public/incidentes` | Anónimo con límite de envíos | Reportar un incidente. |
| `GET /api/public/incidentes/{codigo}` | Anónimo | Ver el estado del propio reporte. |
| `GET /api/public/incidentes?bbox=` | Anónimo | Incidentes **validados** en el área visible. |
| `POST /api/public/rutas` | Anónimo con límite | Ruta que evita restricciones vigentes, o `SinRuta`. |
| `GET /api/incidentes` | Supervisor | Bandeja con filtros. |
| `POST /api/incidentes/{id}/validar` | Supervisor | Asociar tramos, tipo de restricción y vigencia. |
| `POST /api/incidentes/{id}/rechazar` · `/fusionar` · `/resolver` | Supervisor | Transiciones de estado. |
| `POST /api/cuadrillas/ordenes` · `GET /api/cuadrillas/ordenes` | Supervisor | Crear y listar órdenes. |
| `GET /api/mobile/mis-ordenes` | Operador | Solo las órdenes propias. |
| `POST /api/mobile/ordenes/{id}/ejecutar` | Operador dueño de la orden | Ejecución con foto, GPS y clave de idempotencia. |
| `GET /api/analisis/accesibilidad` | Supervisor | Resultados por escenario y servicio. |
| `POST /api/analisis/escenarios` | Supervisor | Simular tramos bloqueados. |
| `GET /api/analisis/concentracion` | Supervisor | Zonas Gi* por período. |
| `GET /api/analisis/susceptibilidad?bbox=` | Supervisor | Índice por tramo. |
| `GET /api/clima/alerta` | Supervisor | Pronóstico y nivel de alerta. |
| `/hubs/operacion` | Según rol | Eventos en tiempo real. |

---

## 9. Matriz de validación (para registrar resultados reales)

Se completa en la Fase 7. Cada fila lleva fecha, entorno, resultado observado y enlace a la evidencia.

| # | Escenario | Resultado esperado |
|---|---|---|
| V1 | Reportar una calle anegada desde la PWA | Aparece en la bandeja en tiempo real; no aparece en el mapa público. |
| V2 | Validar el incidente | Se crea la restricción y cambia la ruta. |
| V3 | Pedir una ruta sin alternativa | Respuesta `SinRuta`, sin líneas rectas. |
| V4 | Vence la vigencia | La restricción se levanta sola. |
| V5 | Escenario con varios tramos cortados | La accesibilidad muestra hexágonos y población afectada. |
| V6 | Orden a cuadrilla ejecutada sin conexión | Se envía al reconectar, una sola vez. |
| V7 | Operador intenta ejecutar una orden ajena | 403/404; datos sin cambios. |
| V8 | Subir un archivo HTML como foto | Rechazado. |
| V9 | N reportes simultáneos | Sin errores; tiempos registrados. |
| V10 | Operación de cortes y reconexiones | Sigue funcionando igual. |
| V11 | Ruta con calle de sentido único | No se recorre al revés. |
| V12 | Mapa base sin internet externo | Carga completo desde el servidor propio. |

### Protocolo de evento de lluvia

Cuando se pronostique una tormenta fuerte en la zona piloto:
1. Registrar el pronóstico y la lluvia observada (Open-Meteo y SENAMHI).
2. Recolectar reportes y fotos propias **sin ponerse en riesgo**.
3. Anotar las fechas de las escenas Sentinel-1 anteriores y posteriores al evento.
4. Guardar todo con fecha y fuente para el informe.

---

## 10. Reparto de trabajo

Propuesta inicial, para ajustar en D5. Ilse aparece en el README como autora del código actual, por eso se le asigna el frente de plataforma.

| Frente | Responsable | Contenido |
|---|---|---|
| **Plataforma y operaciones** | Ilse Romero | Seguridad, base de datos, grafo y ruteo, API de incidentes, SignalR, cuadrillas (backend y Android), despliegue e integración continua. |
| **Geodatos, análisis y experiencia** | Luis Janco | Servidor de mapas, importación OSM, migración web a MapLibre, PWA ciudadana, bandeja de supervisión, accesibilidad, concentración, susceptibilidad y teledetección. |
| **Compartido** | Ambos | Contrato de datos, revisión cruzada de PR, pruebas de punta a punta, informe, póster, video y pitch. |

### Cronograma

| Semana | Ilse Romero | Luis Janco | Hito |
|---|---|---|---|
| 1 | Fase 0: decisiones y suites actuales | Fase 0: decisiones y contrato de datos | Plan aprobado |
| 2 | Seguridad: IDOR, evidencias, errores | Servidor de tiles y estilo | |
| 3 | CORS, CSRF, Android, Docker, CI | Relieve, satélite base y atribución | **H1: cimientos** |
| 4 | Esquema de red vial e incidentes | Importación OSM de la zona piloto | |
| 5 | Grafo dirigido, pesos y ajuste UTM | Migración de `MapPage` a MapLibre | |
| 6 | Restricciones, `SinRuta`, pruebas de ruteo | PWA: mapa y reporte | **H2: ruteo con restricciones** |
| 7 | API de incidentes y estados | PWA: seguimiento y ruta alternativa | |
| 8 | SignalR, expiración y fusión | Bandeja de supervisión y modo presentación | **H3: ciclo ciudadano** |
| 9 | Órdenes de cuadrilla (backend) | Accesibilidad: hexágonos y población | |
| 10 | Android: MapLibre, órdenes y ejecución offline | Accesibilidad: escenarios y panel | **H4: ciclo operativo** |
| 11 | Alertas por pronóstico (backend) | Concentración Gi* y Sentinel-2 | |
| 12 | Órdenes preventivas y rendimiento | Susceptibilidad AHP y validación | |
| 13 | Prueba de carga y kit offline | Sentinel-1 y capas satelitales | **H5: análisis completo** |
| 14 | Pruebas de punta a punta y matriz | Pruebas de punta a punta y matriz | **H6: evidencia registrada** |
| 15 | Informe, póster y video | Informe, lámina SIG y pitch | |
| 16 | Ensayos y congelamiento | Ensayos y congelamiento | **Feria** |

Las fiestas de fin de año caen en las primeras semanas: conviene sumar una semana de holgura si se empieza en diciembre.

---

## 11. Forma de trabajo

- Ramas por funcionalidad desde `main`; PR de alrededor de 400 líneas con la revisión de la otra persona.
- Mensajes de commit con formato convencional (`feat:`, `fix:`, `test:`, `docs:`).
- **Definición de terminado:** pruebas que cubren la regla y sus errores, CI en verde, documentación actualizada y criterio de aceptación observado.
- Reunión corta dos veces por semana y demo interna al cerrar cada hito.
- Registro de decisiones en este documento (sección 15).

---

## 12. Relación con la materia de SIG

| Tema de la materia | Dónde aparece |
|---|---|
| Sistemas de referencia y proyecciones | WGS84 para almacenar y servir; UTM 20S para medir y ajustar puntos a la red. |
| Modelo vectorial y topología | Red vial partida en nodos OSM; puentes y túneles sin conexión falsa. |
| Bases de datos espaciales | SQL Server `geometry`, índices espaciales y consultas por área visible. |
| Análisis de redes | Dijkstra con pesos de tiempo, sentido único y restricciones temporales. |
| Análisis de accesibilidad | Dijkstra multiorigen e isócronas por hexágono. |
| Geoprocesos vectoriales | Distancias a canales, asociación punto–tramo, agregación por hexágono. |
| Estadística espacial | Getis-Ord Gi* y agrupación DBSCAN. |
| Evaluación multicriterio | Susceptibilidad con AHP e índice de consistencia. |
| Teledetección | Índices NDVI y NDBI con Sentinel-2; detección de agua con radar Sentinel-1. |
| Modelos digitales de elevación | Relieve 3D y posición topográfica relativa con GLO-30. |
| Cartografía web | Tiles vectoriales propios, estilo, 3D y atribución. |
| Calidad de datos | Fuente y fecha por capa; validación del modelo con datos separados. |
| Captura de datos en campo | GPS, fotos y reportes ciudadanos como fuente participativa. |

---

## 13. Riesgos

| Riesgo | Probabilidad | Impacto | Mitigación |
|---|---|---|---|
| Wifi de la feria inestable | Alta | Alto | Kit offline, router propio y video de respaldo. |
| No ocurre una tormenta útil durante el plan | Media | Medio | Usar un evento histórico documentado con escenas archivadas. |
| La susceptibilidad valida mal | Media | Medio | Presentarla como índice, informar la métrica real y sus limitaciones. |
| La cobertura OSM de drenajes es incompleta en la zona piloto | Media | Medio | Elegir la zona piloto según la cobertura; completar OSM con mapeo propio. |
| Reportes falsos o abusivos durante la demo | Media | Medio | Nada público sin validar, límites de envío y moderación. |
| Dos personas para todo el alcance | Alta | Alto | Recorte por prioridad (sección 14) y congelamiento anticipado. |
| Recursos del servidor insuficientes | Baja | Medio | Dimensionar en D3; los tiles de Bolivia y la zona piloto son pequeños. |
| Se rompe el módulo de agua | Baja | Alto | Tablas separadas, pruebas existentes en CI y escenario V10. |

---

## 14. Recorte si la feria llega antes

| Si quedan | Se entrega |
|---|---|
| **16 semanas o más** | Todo el plan. |
| **12 semanas** | Niveles 1 y 2 completos y susceptibilidad; sin Sentinel-1 ni Nominatim. |
| **8 semanas** | Niveles 1 y 2: seguridad, servidor de mapas, red vial, PWA, validación, tiempo real, cuadrillas y accesibilidad básica. |
| **Menos de 6 semanas** | Nivel 1 completo con una demo pulida, y accesibilidad como extra. |

Lo que nunca se recorta: las correcciones de seguridad, el servidor de mapas propio, la matriz de validación con resultados reales y el kit offline.

---

## 15. Registro de decisiones

| Fecha | Decisión | Motivo |
|---|---|---|
| 2026-12-07 | Enfoque en Santa Cruz de la Sierra con zona piloto | Coincide con el informe y con la experiencia del jurado. |
| 2026-12-07 | Alcance completo, niveles 1 a 3 | Pedido del equipo. |
| 2026-12-07 | Mapa OSM en servidor privado | Pedido del equipo; además, la política de uso de tiles de OSM no permite usarlo en producción. |
| 2026-12-07 | Grafo propio en .NET en lugar de un motor externo | Restricciones dinámicas directas y valor académico. |
| 2026-12-07 | App ciudadana como PWA | El jurado reporta sin instalar nada. |
| 2026-12-07 | Cuadrillas en tablas nuevas | Proteger el módulo de cortes y reconexiones. |
| 2026-12-08 | Propuestas de diseño con mapas reales de OpenStreetMap | Pedido del equipo; solo diseño, sin implementación. |

---

## 16. Propuestas de diseño

Prototipos HTML interactivos para elegir la dirección de cada superficie (decisión D7). **No son código de producción.** Usan una instantánea real de OpenStreetMap incrustada (`docs/fair/mapas-osm/`); los incidentes, cuadrillas, poblaciones y tiempos son datos de demostración.

| Superficie | Carpeta | Direcciones |
|---|---|---|
| App ciudadana (PWA) | `design/alerta-crucena-movil-ciudadana/` | 01 Radar de calle · 02 Pulso del barrio · 03 Ruta segura |
| App de cuadrillas (Android) | `design/alerta-crucena-movil-cuadrillas/` | 01 Modo misión · 02 Turno en una pantalla · 03 Manos libres |
| Módulo web institucional | `design/alerta-crucena-web/` | 01 Sala de situación · 02 Mesa de escenarios · 03 Modo feria |

**Notas para la implementación:**
- Las tres direcciones web pueden convivir: Sala de situación para operar, Mesa de escenarios para el análisis de accesibilidad (Fase 5) y Modo feria para la pantalla grande (Fase 8).
- Las rutas de los prototipos se calculan sobre geometría simplificada, sin sentido de circulación. La red real se construye con los nodos OSM (Fase 2).
- El código QR del Modo feria es ilustrativo y no se puede escanear.
- Los mapas de diseño se regeneran con `docs/fair/mapas-osm/generador/`.
