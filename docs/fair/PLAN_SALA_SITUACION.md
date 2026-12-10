# Plan maestro: panel `/panel` igual al prototipo «Sala de situación»

Objetivo: que `https://alerta.devhooh.com/panel` quede **completo y fiel** a
`design/alerta-crucena-web/01-sala-de-situacion.html`, con **datos reales** (sin datos de demostración en producción).

Fecha: 2026-12-10. Estado: fases 1–5 y 8 implementadas, verificadas y desplegadas el 2026-12-10 (`1368f09`); fase 6 (comparación visual con sesión real) pendiente de la revisión del equipo; fase 7 (Sentinel) espera imágenes reales.

## 1. Resumen

| | |
|---|---|
| Qué ya existe | El esqueleto del prototipo: mapa a pantalla completa, paneles flotantes, isla de lluvia, eventos en vivo, paleta ⌘K, capas, atajos, tema claro y oscuro. |
| Por qué no se ve igual | La bandeja, la tarjeta del reporte, la línea de tiempo y las cuadrillas en turno se armaron con otra forma, y **siete funciones del prototipo no tienen datos en el servidor**. |
| Qué hace falta | Rehacer la parte visual de la web con la forma exacta del prototipo y **construir los datos que faltan** en la API, la base de datos y la app de cuadrillas. |
| Tamaño | 8 fases. Las fases 1 y 2 corren en paralelo (web y API). Las fases 5 y 7 dependen de decisiones y cuentas externas. |

Evidencia: inventario del prototipo (81 funciones, F1–F81) y mapa del panel y la API actuales, ambos de 2026-12-10.

## 2. Comparación por zona

Leyenda: ✅ igual · 🟡 existe con otra forma · ❌ falta en la web · ⛔ falta el dato en el servidor.

| Zona del prototipo | Estado hoy | Qué falta |
|---|---|---|
| Barra superior: marca, «En vivo · reloj» | 🟡 | Reloj vivo y estado «Desconectado · datos de HH:MM» según la conexión del hub. |
| Isla de lluvia + «Ver pronóstico» con barras por hora | 🟡 ⛔ | La API guarda solo totales y máximo; **no guarda ni sirve la serie por hora**. |
| Buscar ⌘K, Capas L, ? | ✅ | Grupos de la paleta: calles, barrios, restricciones, cuadrillas, servicios, capas. |
| Bandeja: pestañas Pendientes / Validados / Duplicados con contadores | 🟡 ⛔ | Hoy son filtros por estado. **No hay lista de pares duplicados** en la API (solo la sugerencia dentro del detalle). |
| Tarjeta del reporte activo dentro de la bandeja | 🟡 | Rehacer con la forma del prototipo: código, tipo, «hace N min», nota, foto, aviso de duplicado con «Fusionar F». |
| Tramos afectados con casillas y buscador «Agregar tramo» | 🟡 ⛔ | Hay tramos sugeridos y elección en el mapa. **No hay búsqueda de tramos por nombre** en la API. |
| Restricción: Bloqueo B / Penalización ×3 P | ⛔ | El tipo sale del tipo de incidente. **No se puede elegir al validar.** |
| Vigencia 2 h / 6 h / 12 h / Al resolver + «vence a las HH:MM» | 🟡 | La API ya acepta `vigenciaHoras` y `hastaResolver`: solo falta la interfaz. |
| Validar V / Rechazar R (3 motivos) / Siguiente J | 🟡 | La API ya acepta `motivo` al rechazar: solo falta la interfaz. |
| «Deshacer» en el aviso tras validar, rechazar y fusionar | ⛔ | Estados finales en la API; no hay forma de revertir. |
| Cola «En cola · N pendientes» | 🟡 | Rehacer con la forma del prototipo. |
| Eventos en vivo con filtros y «Pausar flujo» | 🟡 ⛔ | El feed arranca vacío en cada sesión: **no hay historial de eventos**. |
| Cuadrillas en turno: «En ruta», «Sin conexión», «última posición», «ejecuciones en cola» | ⛔ | **No hay posición GPS en vivo** de las cuadrillas ni estado de turno. |
| Cuadrillas en el mapa moviéndose | ⛔ | Igual que arriba. |
| Línea de tiempo 6 h: histograma, «Repetir 6 h», «En vivo G», curva de lluvia observada | ⛔ | **No hay historial** de incidentes y restricciones por momento ni lluvia observada por hora. |
| Símbolos por tipo (círculo, cuadrado, rombo, triángulo), pulso, caída, destello | 🟡 | Hoy son círculos por estado. Falta forma por tipo y animaciones. |
| Tooltip al pasar por un tramo (nombre, índice, clase, largo, restricción) | ❌ | Falta en la web; los datos están en `/api/tramos`. |
| Capas: susceptibilidad, Gi*, accesibilidad, servicios | 🟡 | Existen en la pestaña Análisis; moverlas al panel de capas como en el prototipo. |
| Capas Sentinel-1 y Sentinel-2 | ⛔ | El proceso está en `analysis/` pero **las imágenes no están publicadas**. |
| Accesibilidad recalculada al validar (evento en el feed) | ❌ | El cálculo existe en el navegador (WASM); falta dispararlo y anunciarlo. |
| Modal «Órdenes preventivas» desde el pronóstico | 🟡 | Existe como pestaña Lluvia; pasarlo a modal como el prototipo. |
| Avisos (máx. 3), esqueleto de carga, vacíos, error con «Reintentar», banner de desconexión | 🟡 | Rehacer con la forma del prototipo. |
| Leyenda y pie | 🟡 | Igualar textos y símbolos. |

### Lo que **no** se porta (es solo de demostración)

- Menú «Estados de demo», reportes aleatorios, notas ciudadanas inventadas, curva de lluvia sintética, reloj fijo 16:45.
- Nombres de personas de las cuadrillas (Ramiro Choque, Gabriela Suárez, Wilfredo Añez) y códigos `OC-…`/`OP-…`: se muestran los nombres y códigos reales de la base.
- Fechas de escenas Sentinel: se muestra la fecha real de la imagen publicada.
- Textos «agrupación DBSCAN»: el agrupamiento real se describe como es (distancia y tiempo).
- Frases en tuteo del prototipo («Selecciona», «Asocia», «reconecta»): pasan a voseo («Seleccioná», «Asociá», «reconectá»).

Se conserva lo que el panel real tiene y el prototipo no: tema claro, versión para celular, órdenes de cuadrilla,
análisis, administración y enlace a la Mesa de escenarios.

## 3. Fases

Cada fase cierra con pruebas automáticas, revisión independiente cuando toca datos, seguridad o código compartido,
y comparación en el navegador contra el prototipo a 1600×1000.

### Fase 1 — Web: la forma exacta del prototipo (sin API nueva)

Dónde: `frontend/src/Presentation/Components/Alerta/Sala/*`, `Hooks/useSala.ts`, `Infrastructure/Maps/alertaLayers.ts`.

1. Bandeja con pestañas **Pendientes / Validados / Duplicados** y contadores; navegación ← →.
2. **Tarjeta del reporte activo** dentro de la bandeja: código, tipo, antigüedad, nota, foto o «Sin foto adjunta»,
   anónimo o cuenta, aviso de duplicado con «Fusionar F» (con la sugerencia que ya da el detalle).
3. **Tramos afectados** con casillas (sugeridos + agregados en el mapa), largo, índice y pastilla alta/media/baja.
4. **Vigencia** 2 h · 6 h · 12 h · Al resolver (teclas 1–4) con «vence a las HH:MM».
5. **Rechazar** con tres motivos (se envían en `motivo`). **Siguiente J / anterior K**.
6. **Validados**: tipo de restricción, tramo, «vigente hasta HH:MM», **Resolver**. Vacíos como el prototipo.
7. Cola «En cola · N pendientes» con el actual resaltado.
8. Mapa: **símbolo por tipo** de incidente, pulso de pendientes, caída al llegar, destello al seleccionar, dibujo de
   restricciones; **tooltip de tramo** al pasar el puntero; teclado sobre el mapa (flechas, + − 0).
9. Estado de conexión del hub: «En vivo · reloj» o «Desconectado · datos de HH:MM» con banner y «Reintentar ahora»;
   validar bloqueado sin conexión.
10. Avisos apilados (máx. 3, 8 s con acción), esqueleto de carga, overlay de carga del mapa, error con «Reintentar».
11. Panel de capas con las 9 filas del prototipo y sus descripciones; susceptibilidad, Gi* y accesibilidad se
    encienden desde ahí (sin salir de la Sala).
12. Modal **Órdenes preventivas** abierto desde el pronóstico, con los endpoints de lluvia que ya existen.
13. Paleta: grupos Acciones, Reportes, Restricciones, Calles, Barrios, Servicios, Cuadrillas, Capas.
14. Leyenda y pie iguales al prototipo; voseo en todos los textos.
15. **Accesibilidad recalculada** tras validar o resolver (WASM en el navegador) y anunciada en el feed.

Dónde quedan Órdenes, Análisis y Lluvia (hoy pestañas): ver decisión D3.

### Fase 2 — API: datos baratos que faltan (en paralelo con la fase 1)

Dónde: `backend/VisorDatosSig.Api/Application/Services/{Incidentes,Ruteo,Clima}`, `ScriptDatabase/`.

| # | Cambio | Contrato |
|---|---|---|
| 2a | **Tipo de restricción al validar**: campo opcional `tipoRestriccion` (`Bloqueo` o `Penalizacion`) en `POST /api/incidentes/{id}/validar`. Sin el campo, todo sigue como hoy. | Aditivo, compatible. |
| 2b | **Búsqueda de tramos por nombre**: `GET /api/tramos/buscar?q=&lat=&lon=` (hasta 8, por distancia). | Nuevo. |
| 2c | **Pares duplicados**: `GET /api/incidentes/duplicados` (pendientes a ≤ 400 m y ≤ 60 min, misma regla de la sugerencia de fusión). | Nuevo. |
| 2d | **Lluvia por hora**: guardar la serie horaria de Open-Meteo (pronóstico 12 h y observada 6 h) y servirla en `GET /api/public/clima/pronostico`. La isla toma su texto de esos datos. | Nuevo + tabla nueva. |
| 2e | **Historial de eventos**: tabla `EventosOperacion` escrita en el mismo punto donde hoy se publica al hub; `GET /api/sala/eventos?desde=` para llenar el feed al abrir (últimas 6 h). Retención configurable. | Nuevo + tabla nueva. |

Variables nuevas, si aparecen (por ejemplo retención de eventos), se documentan en `backend/README.md` y en el README raíz.

### Fase 3 — Línea de tiempo y «Repetir 6 h»

- API: `GET /api/sala/linea-tiempo?desde=&hasta=` devuelve incidentes con sus momentos (reportado, validado,
  cerrado), restricciones con su intervalo y geometría, cubetas de 10 min y lluvia observada por hora (de 2d).
- Web: histograma de 36 barras, curva de lluvia observada real, control deslizante, «Repetir 6 h», «En vivo G»,
  reportes pasados en gris, restricciones filtradas por hora.
- En repetición **todas** las acciones quedan en pausa (el prototipo deja «Validar» activo por error; no se copia).

### Fase 4 — Deshacer

Validar, rechazar y fusionar muestran «Deshacer» durante 8 s. Forma según la decisión D2.

### Fase 5 — Cuadrillas en turno y en el mapa (GPS en vivo)

- App `alerta-crusena/`: en modo Cuadrilla, con turno iniciado, envía su posición cada 15 s y la cantidad de
  ejecuciones en cola. Aviso claro a la persona y botón para terminar el turno.
- API: `POST /api/cuadrillas/posicion`, tabla `PosicionesCuadrilla` con retención corta, `GET /api/cuadrillas/en-turno`
  (última posición, hora, cola, orden en curso) y evento de hub `PosicionCuadrillaActualizada` solo para equipo.
- Estados reales: **En ruta** (posición reciente y orden asignada), **En turno** (posición reciente), **Sin conexión**
  (sin posición hace más de 2 min: «última posición HH:MM · N ejecuciones en cola»).
- Web: lista «Cuadrillas en turno» y marcadores que se mueven; clic vuela a la cuadrilla.
- Riesgo: datos personales (ubicación) y permisos. Lleva revisión independiente y texto de privacidad. Ver D1.

### Fase 6 — Pulido y equivalencia visual

Comparación lado a lado con el prototipo (escritorio 1600×1000 y 1366×768), tema claro, celular, lectores de
pantalla, movimiento y transparencia reducidos.

### Fase 7 — Capas Sentinel-1 y Sentinel-2

- Requiere imágenes reales procesadas con `analysis/` (cuenta Copernicus) y publicadas como PMTiles raster.
- Se publican en la carpeta de datos de `maps.devhooh.com` (D4), sin cambiar el código de `map-server/`. La leyenda muestra la fecha real de la escena.
- Sin imágenes reales, la capa no aparece (no se reemplaza por una textura, como hace el prototipo).

### Fase 8 — Despliegue y cierre

Pruebas completas (web, API, app), revisión independiente de las fases con riesgo, despliegue en Coolify,
comprobación en producción con sesión real y actualización de `docs/fair/AVANCE_IMPLEMENTACION.md`.

## 4. Orden y paralelismo

```
Fase 1 (web) ──────────────┐
Fase 2 (API 2a–2e) ────────┼─> Fase 3 (línea de tiempo) ─> Fase 4 (deshacer) ─> Fase 6 ─> Fase 8
Fase 5 (app + API GPS) ────┘                                   Fase 7 (Sentinel, cuando haya imágenes)
```

Cada fase se entrega en commits revisables en `feat/alerta-crucena` y se despliega al cerrar las fases 2, 3, 5 y 6.

## 5. Decisiones (tomadas el 2026-12-10)

| # | Decisión | Elegido |
|---|---|---|
| D1 | GPS de cuadrillas: ¿solo con la app abierta o todo el turno? | **Todo el turno**, también con la pantalla apagada: servicio en primer plano con notificación fija «Compartiendo ubicación del turno»; se apaga al terminar el turno. |
| D2 | Deshacer: ¿envío demorado o reversa en el servidor? | **Envío demorado 8 s**: la acción se manda al vencer los 8 s (o al cerrar la pestaña). No hay avisos push que revertir. |
| D3 | Órdenes, Análisis y Lluvia (hoy pestañas extra): ¿se integran a la forma del prototipo? | **Integrarlas**: Lluvia al modal del pronóstico, Análisis al panel de capas, Órdenes en «Cuadrillas en turno» y en la paleta. |
| D4 | Sentinel: ¿dónde se publican las imágenes? | **En `maps.devhooh.com`**: PMTiles raster en la carpeta de datos del servidor de mapas, sin cambiar el código de `map-server/`. |

## 6. Riesgos

| Riesgo | Mitigación |
|---|---|
| Ubicación de personas (fase 5) | Solo durante el turno, aviso en la app, retención corta, acceso solo del equipo, revisión independiente. |
| Cambio del contrato de validación (2a) | Campo opcional; sin él el comportamiento no cambia; prueba que lo fija. |
| Nuevas tablas (2d, 2e, 5) | Scripts SQL numerados y probados en CI; sin borrar datos existentes. |
| Carga del mapa con más capas y animaciones | Medir antes y después; animaciones apagadas con movimiento reducido. |
| CI bloqueada por facturación de GitHub | Las pruebas SQL se corren en el servidor antes de desplegar. |

## 7. Segunda etapa: cerrar las brechas de la auditoría

Fuente: `docs/fair/AUDITORIA_SALA.md` (2026-12-10, 89 funciones: 52 iguales, 25 parciales, 4 faltan, 5 sin dato en el
servidor, 3 solo demo) y el flujo que pidió el usuario (capturas del prototipo: tarjeta del reporte, tooltip de tramo y
las siete capas).

### Flujo de triaje que manda

1. Llega un reporte: la tarjeta muestra código, tipo, «hace N min», **calle · barrio**, nota, foto con «EXIF
   eliminado» y «Anónimo / con código de seguimiento».
2. El sistema **recomienda tramos** (solo el más cercano marcado), cada uno con nombre · barrio, distancia al punto,
   largo, índice de susceptibilidad y nivel.
3. El operador decide: **clic directo en cualquier calle del mapa** suma o quita el tramo; también por búsqueda.
4. Pasar o hacer clic sobre una calle muestra el **tooltip**: «Nombre · Barrio / Índice de susceptibilidad 0,35
   (baja) · 439 m / Clic para asociar o quitar del reporte actual».
5. **Validar** (Bloqueo o Penalización + vigencia) pasa al siguiente reporte y **el mapa vuela y acerca** a él.

### Fases

| Fase | Qué | Dónde | Depende de |
|---|---|---|---|
| 9 | **Flujo de triaje en la web**: volar y acercar al siguiente al validar, rechazar o fusionar; tras «Reintentar» con éxito volver a la tarjeta del siguiente; solo el sugerido más cercano marcado; «EXIF eliminado» y «Anónimo / con código de seguimiento»; Validar visiblemente deshabilitado en repetición (P1, P4 parcial, P7 de problemas, P14 de problemas) | web | — |
| 10 | **Datos de cada tramo en la API**: nombre, clase, largo, índice y nivel en `tramosSugeridosGeometria`, `/api/tramos` y un nuevo `GET /api/tramos/area?bbox=` (todos los tramos vigentes del área, para el clic y el tooltip), leídos de `RedVialTramos` y `SusceptibilidadTramo` (P2) | API | — |
| 11 | **Barrios reales** según D5: tabla de lugares OSM (`place=suburb/neighbourhood/quarter`) del mismo `.osm.pbf` del grafo, cargada por `alerta-build`; barrio de cada tramo y de cada reporte = lugar más cercano; se expone en las respuestas de la fase 10 y en el detalle del incidente (P3) | `alerta-build` + SQL + API | D5 |
| 12 | **Clic directo y tooltip en cualquier calle**: capa invisible de selección con los tramos del área (fase 10) a zoom ≥ 14; clic suma o quita del reporte activo sin botón extra; tooltip con nombre · barrio, índice (nivel), largo, restricción vigente y la pista (P5, P6) | web | 10, 11 |
| 13 | **Tarjeta, cola, Validados, eventos y paleta con «calle · barrio»**; textos de eventos legibles («Inundación», «Penalización», nombre del tramo en vez de «tramo 50108») (P4, P12 parcial) | web | 10, 11 |
| 14 | **Capas como el prototipo**: servicios con ícono (cruz para hospitales, bomberos) y nombre al acercar; accesibilidad con cortes <10 / 10–15 / 15–20 / >20 min; susceptibilidad en bajo / medio / alto según D7; Gi* con leyenda 95 % / 99 %; leyenda de una línea que suma una pastilla por capa activa; atribución única (P10, P11, P13 de problemas) | web | D7 |
| 15 | **Cargas de datos en producción**: `SusceptibilidadTramo` (`python -m alerta_analysis susceptibilidad` + `carga-sql susceptibilidad`) y población WorldPop por hexágono (`poblacion` + `carga-sql poblacion`); revisar el umbral de lluvia «3 mm · fuente 3.5» que muestra producción (P7) | operación en el servidor | acceso al servidor; insumos reales |
| 16 | **Pulido**: órdenes preventivas que no proponen cuadrillas sin conexión; isla de lluvia completa (enlaces de la barra a «Tu cuenta»); anuncios que se van solos; paleta con barrios reales (fase 11) y clases de vía en castellano; acción «Validar reporte actual»; animación de fusión y «×N»; clic en tramo restringido abre Validados; enlace «Saltar a la bandeja»; encuadre inicial de toda la ciudad (P8, P9, P12) | web | 11 |
| 17 | **Mapa oscuro más legible** según D6 (vías y barrios marcados como el prototipo) | web o datos del servidor de mapas | D6 |
| 18 | **Verificación visual** con el arnés local (`frontend/.sala-harness/`, ignorado por git) contra cada captura del prototipo, verificación independiente y despliegue | todo | 9–17 |
| 7 | Sentinel-1 y Sentinel-2 (sin cambios) | `analysis/` + servidor de mapas | imágenes de Copernicus |

Orden: 9 y 10 en paralelo; 11 después de 10; 12 y 13 después de 10 y 11; 14 y 16 en paralelo con 12; 15 cuando haya
acceso; 17 según D6; 18 al final. Se despliega al cerrar 9, después de 12–13 y al final.

### Decisiones de esta etapa (tomadas el 2026-12-10; se eligió la recomendación en las tres)

| # | Decisión | Elegido |
|---|---|---|
| D5 | Fuente del barrio | Lugares OSM (`place=suburb/neighbourhood/quarter`) del mismo extracto que el grafo: misma fecha y licencia que la red vial, sin depender de una consulta externa por reporte. |
| D6 | Mapa oscuro con vías marcadas | Ajustar en la Sala, al cargar, el grosor y color de las capas de vías y etiquetas de barrio del estilo `dark.json` (sin tocar el servidor de mapas). |
| D7 | Clases de susceptibilidad | Mostrar 3 niveles como el prototipo: Muy baja y Baja → bajo, Media → medio, Alta y Muy alta → alto; el índice numérico se muestra igual. |

### Definiciones adicionales (tomadas el 2026-12-10)

| # | Tema | Elegido | Fase |
|---|---|---|---|
| D8 | Orden de la cola de pendientes | **Por gravedad del tipo**; dentro de cada tipo, el más antiguo primero. Al validar, rechazar o fusionar se pasa al siguiente de ese orden. | 9 |
| D9 | Cómo se define la gravedad | Campo **«Prioridad»** por tipo de incidente (1 = más grave), editable en Administración. Arranca con calle bloqueada y canal desbordado arriba; el script de base no inventa otros valores y los tipos sin prioridad van al final. | 9 (API + Administración) |
| D10 | Etiqueta de las cuadrillas en el mapa | Campo **«Código de cuadrilla»** (p. ej. C-02) que carga el administrador en el panel; sin código se usan las iniciales. | 16 (API + Administración + Sala) |
| D11 | Cargas de susceptibilidad y población | Se preparan y prueban en local; el usuario corre en el servidor los comandos cortos que se le pasan, como con la cuenta del administrador. | 15 |
| D12 | Umbral de lluvia «3 mm · fuente 3.5» de producción | **Se deja sin calibrar**: se quita ese umbral y la isla dice «sin umbral calibrado» hasta tener una fuente real. | 15 |
| D13 | Enlaces de la barra superior (Mesa, Administración, Mapa público) | Pasan al menú **«Tu cuenta»** y a la paleta ⌘K; la barra queda como el prototipo. | 16 |
| D14 | Bloque «Restricciones» (resumen y re-mapeo) al final de la bandeja | Se **mueve a la pestaña Validados**. | 13 |
| D15 | Vista inicial del mapa | **Ciudad entera** entre los paneles, incluido Plan 3000. | 16 |
