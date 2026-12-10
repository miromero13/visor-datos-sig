# Auditoría: Sala de situación real frente al prototipo

Compara la Sala real de `/panel` (`frontend/src/Presentation/Components/Alerta/Sala/**`, en `HEAD` = `06bdd25`) con el
prototipo `design/alerta-crucena-web/01-sala-de-situacion.html`, función por función, en lo visual y en el
comportamiento. Es una auditoría: no se cambió código del producto.

Fecha: 2026-12-10.

## Cómo se hizo

- **Prototipo**: abierto en Chrome sin interfaz (headless) a 1600 × 1000 y manejado por el protocolo de DevTools
  (CDP) con un cliente propio. El MCP `chrome-devtools` no se pudo usar: su navegador ya estaba en uso por otra sesión
  («The browser is already running for …/chrome-devtools-mcp/chrome-profile»). Se ejercitó cada interacción: pestañas,
  acciones de la tarjeta, tramos, búsqueda, B/P, 1–4, avisos con «Deshacer», Resolver, Fusionar, filtros y pausa de
  eventos, cuadrillas, cada capa, paleta ⌘K, ayuda, pronóstico, órdenes preventivas, línea de tiempo, tooltip, clic en
  el mapa, teclado y los cinco «Estados de demo».
- **Sala real**: montada en un arnés descartable (`frontend/.sala-harness/`, fuera del producto) que carga la
  `PanelPage` real con `fetch` simulado y un hub SignalR falso, con datos de prueba: 6 reportes pendientes de 4 tipos
  (con y sin foto y nota), un par duplicado (118 m, 9 min), 3 validados con restricción, historial de eventos, órdenes,
  3 cuadrillas en turno (una «Sin conexión»), pronóstico horario y línea de tiempo. El mapa base vino del servidor de
  mapas real (`maps.devhooh.com`, estilos `dark.json` y `bright.json`). Se repitieron las mismas interacciones, en tema
  oscuro y claro.
- **Producción**: solo lecturas anónimas de endpoints públicos (`https://api-alerta.devhooh.com/api/public/*`).
- Capturas: `/tmp/sala-audit/proto-*.png` (prototipo) y `/tmp/sala-audit/real-*.png` (Sala real).
- Numeración: el inventario F1–F81 del explorador no está guardado en el repositorio; se rehízo desde el HTML del
  prototipo (líneas 325–990) y quedó en F1–F89.

Leyenda: ✅ igual · 🟡 parcial o distinto · ❌ falta · ⛔ falta el dato en el servidor · 🚫 solo de demostración, no se porta.
Una fila 🟡 con «no ejercitado» tiene el código, pero no se vio funcionar en el arnés.

### Conteo

| Estado | Funciones |
|---|---|
| ✅ igual | 52 |
| 🟡 parcial o distinto | 25 |
| ❌ falta | 4 |
| ⛔ falta el dato en el servidor | 5 |
| 🚫 solo demostración | 3 |
| **Total** | **89** |

## Flujo de triaje (prioridad del usuario)

El flujo que el usuario pidió (capturas `/tmp/sala-user/incidente.png` y `/tmp/sala-user/tooltip.png`): llega un
reporte, la tarjeta recomienda los tramos afectados, el operador suma o quita tramos (también con clic en el mapa),
valida con Bloqueo o Penalización y vigencia, y la Sala pasa sola al siguiente reporte. Al pasar o hacer clic sobre un
tramo de avenida aparece un tooltip con su detalle.

| # | Pregunta | Estado | Evidencia |
|---|---|---|---|
| 1 | ¿La tarjeta muestra código, tipo, «hace N min», «calle · barrio», nota, foto con «EXIF eliminado» y «Anónimo con código de seguimiento»? | 🟡 ⛔ | Código, tipo, «hace 4 min», nota y miniatura de la foto: sí (`real-01-inicio-dark.png`). La línea de lugar dice **«Tramo 50100 · barrio a verificar»** en vez de «Quinto Anillo · Malvinas» (`BandejaTarjeta.tsx:266`): el detalle no trae nombre ni barrio. La foto dice «Foto adjunta» sin «EXIF eliminado» (`BandejaTarjeta.tsx:299`), aunque el backend sí quita el EXIF (`IncidenteEndpoints.cs`, `EvidenceImage.cs`). En lugar de «Anónimo / con código de seguimiento» dice «Reporte ciudadano» (`BandejaTarjeta.tsx:302`, `bandejaFormato.ts:41`). Hay además «Corregir tipo» (función real que el prototipo no tiene). |
| 2 | ¿Tramos sugeridos con el primero marcado y «sugerido · a N m del punto · N m · índice 0,NN» + pastilla de nivel? | 🟡 ⛔ | La Sala muestra «**Tramo 50100** · sugerido · a 0 m del punto · 508 m», **sin nombre, sin índice y sin pastilla**, y marca **todos** los sugeridos (`BandejaTarjeta.tsx:107-109`; el prototipo marca solo el más cercano). Distancia y largo se calculan en el navegador con la geometría. Qué da la API: `GET /api/incidentes/{id}` → `tramosSugeridos` (solo ids) y `tramosSugeridosGeometria` con `properties: { idTramo }` (`IncidenteEndpoints.cs:343-353`, `RuteoEndpoints.cs:34`); `GET /api/tramos?ids=` → igual, solo geometría (`RuteoEndpoints.cs:307`); `GET /api/tramos/buscar` → `nombre`, `clase`, `longitudM`, `distanciaM`, `nivelSusceptibilidad`, `indiceSusceptibilidad` (SQL sobre `RedVialTramos.Nombre` + `SusceptibilidadTramo`, `BusquedaTramos.cs:87-99`). Por eso solo los tramos agregados por búsqueda muestran nombre e «índice 0,52 media» (`real-05-buscar-tramo.png`). El nombre existe en la base (`11_Red_Vial.sql:66`, `RedVialTramos.Nombre`), pero el grafo en memoria guarda solo geometría (`GrafoVigenteService.cs:20`). **La tabla `SusceptibilidadTramo` no está cargada en producción** (`AVANCE_IMPLEMENTACION.md`, PT-33: «falta cargarlo en producción»), así que en producción tampoco la búsqueda trae índice. Además la base tiene 5 clases (`Muy baja`…`Muy alta`, `18_Analisis.sql:81`) que la API reduce a 3. |
| 3 | ¿Clic directo en un tramo del mapa lo suma o quita del reporte actual, con resaltado del elegido y punteado del sugerido? | 🟡 | Sin «Elegir en el mapa», un clic en un tramo **no hace nada** (`real-21-tooltip.png`; `SalaDeSituacion.tsx:210`: el clic consulta solo capas de símbolos, órdenes y servicios). Con el botón «Elegir en el mapa» el clic se ajusta al tramo con alerta-core en WebAssembly, que necesita descargar el grafo vigente (`SalaDeSituacion.tsx:190`); en el arnés no hay grafo y dice «Todavía no hay un grafo vial publicado» (`real-22-elegir-en-mapa.png`), así que el ajuste no se pudo ver. El dibujo sí está: elegido en línea sólida clara y sugerido en punteado (`real-21-tooltip.png`). |
| 4 | ¿Tooltip al pasar o hacer clic sobre un tramo: «Nombre · Barrio / Índice de susceptibilidad 0,35 (baja) · 439 m / Clic para asociar o quitar del reporte actual»? | ❌ ⛔ | Solo aparece sobre las capas propias de la Sala (restricciones, sugeridos, remapeo, susceptibilidad), **no sobre las calles del mapa base** («(sin tooltip)» a 300 px del tramo). Sobre un tramo sugerido dice **«Calle sin nombre · tramo 50100 / 508 m»** (`real-21-tooltip.png`; `textoTramo.ts:52`): la Sala no pasa `infoTramo` al hook (`SalaDeSituacion.tsx:588-593`) y la geometría no trae nombre. La pista «Clic para asociar…» solo sale en modo «Elegir en el mapa» (`SalaDeSituacion.tsx:592`). No hay barrio en ningún dato. |
| 5 | ¿Al validar (Bloqueo/Penalización + vigencia) pasa al siguiente reporte y el mapa vuela a él? | 🟡 | Pasa al siguiente al instante (AC-7KQ2 → AC-3HT8) con aviso de 8 s y «Deshacer», y envía `{"tramos":[50111],"hastaResolver":true}` al vencer (`real-07-validado-toast.png`, `real-07b-tras-envio.png`). **El mapa no se mueve**: centro `-17.7833,-63.1821 z12` antes y después de V; con J sí vuela (`-17.8157,-63.1253`), pero sin acercar (sigue en z12; el prototipo acerca a nivel de calle). Causa: `programar` oculta el reporte y no llama a `abrir` (`SalaDeSituacion.tsx:387-392`). Si el envío falla y se reintenta con éxito, la Sala **se queda en el detalle del incidente ya validado** en vez de pasar al siguiente (`real-25b-tras-reintentar.png`; `volverAlReporte` fija `seleccionado`, `SalaDeSituacion.tsx:296, 382-386`). |
| 6 | ¿De dónde puede salir el barrio? | ⛔ | No hay barrios en la base ni en la API (`grep barrio` en `backend/` y `engine/`: nada). Opciones concretas, de la más rápida a la más formal: **(a)** Photon del servidor de mapas propio, sin tocarlo: `GET https://maps.devhooh.com/photon/reverse?lat=-17.8167&lon=-63.1258` respondió `name: "Avenida 8 de Septiembre"`, `locality: "15 de Septiembre"`; la web ya tiene `reverseGeocode` (`frontend/src/Infrastructure/Maps/photon.ts:48`). Sirve para calle y barrio del punto del reporte, guardándolo al crear el incidente para no consultar en cada vista. **(b)** Nodos OSM `place=suburb|neighbourhood|quarter` del mismo `.osm.pbf` que lee `alerta-build`: cargarlos en una tabla y asignar a cada tramo el barrio más cercano (es lo que hace el prototipo con `places` de `docs/fair/mapas-osm/ciudad.json`, generado con `node[place~suburb\|neighbourhood\|quarter]`, `docs/fair/mapas-osm/README.md:115`). **(c)** Límites oficiales de UV o distritos municipales: no están en el repositorio; fuente y licencia a verificar. |

**Resumen del flujo**: la mecánica está (tarjeta, B/P, 1–4, Validar con envío demorado, siguiente reporte), pero
faltan los **datos de los tramos** (nombre, barrio, índice) en el detalle y en `/api/tramos`, el **clic directo** en el
mapa, el **tooltip sobre cualquier calle** y el **vuelo al siguiente** reporte.

## Tabla por función

| F | Zona | Prototipo | Sala real | Estado | Evidencia |
|---|---|---|---|---|---|
| F1 | Barra | Marca y «Sala de situación» | Igual | ✅ | `real-01-inicio-dark.png` |
| F2 | Barra | «En vivo · HH:MM:SS» que avanza cada segundo | Igual, hora de Santa Cruz | ✅ | `real-01-inicio-dark.png` |
| F3 | Barra | «Desconectado · datos de HH:MM» en ámbar | Igual con el estado real del hub | ✅ | `real-24-estado-desconectado.png` |
| F4 | Barra | Isla «Alerta por lluvia naranja · 19:00 a 22:00 · hasta 12 mm/h · Ver pronóstico» | «Alerta naranja» en dos líneas y la píldora cortada en «Lluvia …»: la barra derecha (Mesa, Administración, Mapa público, tema, Tu cuenta) le quita espacio; no muestra la franja horaria | 🟡 | `real-01-inicio-dark.png`, `SalaDeSituacion.tsx:646-673` |
| F5 | Barra | Pronóstico por hora con barras y línea de umbral | Igual, con 6 h observadas (tenues) + 12 previstas. En producción `umbralMmHora` es `null`: no habrá línea | ✅ | `real-17-pronostico.png` |
| F6 | Barra | Texto de prioridad y «Revisar órdenes preventivas» | Igual, más «Ver la lista priorizada» | ✅ | `real-17-pronostico.png` |
| F7 | Barra | «Buscar o ejecutar… ⌘K» | Igual | ✅ | `real-14-paleta.png` |
| F8 | Barra | «Capas L» | Igual | ✅ | `real-11-capas.png` |
| F9 | Barra | «?» ayuda | Igual | ✅ | `real-16-ayuda.png` |
| F10 | Barra | Enlace «Saltar a la bandeja de reportes» | No existe | ❌ | `grep Saltar` sin resultados |
| F11 | Bandeja | Pestañas Pendientes/Validados/Duplicados con contador | Igual | ✅ | `real-02-validados.png` |
| F12 | Bandeja | ← → entre pestañas | Código presente (`BandejaPestanas.tsx:20`), no ejercitado | 🟡 | — |
| F13 | Bandeja | «Atajos activos» | Igual; «Atajos en pausa» al repetir | ✅ | `real-19-repetir.png` |
| F14 | Tarjeta | Código, tipo, «hace N min» | Igual | ✅ | `real-01-inicio-dark.png` |
| F15 | Tarjeta | «Calle · barrio» | «Tramo N · barrio a verificar» | ⛔ | Flujo de triaje 1 |
| F16 | Tarjeta | Nota entre comillas | Igual | ✅ | `real-01-inicio-dark.png` |
| F17 | Tarjeta | Miniatura «Foto adjunta · EXIF eliminado» | Foto real; falta «EXIF eliminado» | 🟡 | `BandejaTarjeta.tsx:299` |
| F18 | Tarjeta | «Anónimo / con código de seguimiento» | «Reporte ciudadano» | 🟡 | `BandejaTarjeta.tsx:302` |
| F19 | Tarjeta | «Posible duplicado de …: a N m, N min» + «Fusionar F» | Igual | ✅ | `real-01-inicio-dark.png` |
| F20 | Tarjeta | Sugeridos, solo el más cercano marcado | Todos marcados | 🟡 | `BandejaTarjeta.tsx:109` |
| F21 | Tarjeta | «Nombre · barrio» + «sugerido · a N m · N m · índice» + pastilla | «Tramo N» + «sugerido · a N m · N m» | ⛔ | Flujo de triaje 2 |
| F22 | Tarjeta | «Clic en el mapa para sumar o quitar» | Botón «Elegir en el mapa» que requiere el grafo en WebAssembly | 🟡 | `real-22-elegir-en-mapa.png` |
| F23 | Tarjeta | «Agregar tramo» por nombre o barrio, ↑ ↓ Enter Esc, 8 resultados | Igual por nombre (C2), con índice y pastilla; no busca por barrio | 🟡 | `real-05-buscar-tramo.png` |
| F24 | Tarjeta | «Asociá al menos un tramo» y foco al buscador | Igual | ✅ | registro de `r3` |
| F25 | Tarjeta | Bloqueo B / Penalización ×3 P | Igual (C1) | ✅ | `real-06-tarjeta-p-vig.png` |
| F26 | Tarjeta | Vigencia 1–4 y «vence a las HH:MM» / «se levanta al resolver» | Igual; «Al resolver» se deshabilita si el tipo no lo admite | ✅ | `real-06-tarjeta-p-vig.png` |
| F27 | Tarjeta | Validar V | Igual, con envío demorado 8 s (D2) | ✅ | `real-07-validado-toast.png` |
| F28 | Tarjeta | Rechazar R con 3 motivos | Igual | ✅ | `real-08-rechazar-motivos.png` |
| F29 | Tarjeta | Siguiente J / anterior K | Igual | ✅ | registro de `r3` |
| F30 | Tarjeta | Tras validar, pasa al siguiente y vuela a él | Pasa, no vuela | 🟡 | Flujo de triaje 5 |
| F31 | Avisos | «… validado … Deshacer» | Igual (8 s) y la acción no se envía | ✅ | `real-07-validado-toast.png` |
| F32 | Avisos | «Deshacer» tras rechazar | Igual (mismo envío demorado) | ✅ | registro de `r3` |
| F33 | Avisos | «Deshacer» tras fusionar | Igual | ✅ | `real-04-fusion.png` |
| F34 | Tarjeta | Error en línea «No se pudo validar … Reintentar» | Igual; pero tras reintentar con éxito queda en el detalle del validado | 🟡 | `real-25-error-validar.png`, `real-25b-tras-reintentar.png` |
| F35 | Tarjeta | Sin conexión: no valida y lo dice | Igual, Validar con `aria-disabled` | ✅ | `real-24b-validar-desconectado.png` |
| F36 | Cola | «En cola · N pendientes»: código, tipo · calle · barrio, edad | Código, tipo, ícono de foto, edad; sin calle ni barrio | 🟡 | `BandejaLista.tsx:25-27` |
| F37 | Cola | Clic en una fila la abre y acerca el mapa | Usa la misma función que J (vuela sin acercar); clic no ejercitado | 🟡 | `SalaDeSituacion.tsx:420-425` |
| F38 | Validados | Fila con Bloqueo/Penalización ×3, calle, «vigente hasta», Resolver | Igual con «Tramo N» en vez de la calle | 🟡 | `real-02-validados.png` |
| F39 | Validados | Resolver: aviso y evento «Restricción levantada · Resuelto» | Aviso «Incidente … resuelto.»; evento por el hub | 🟡 | `real-02b-resolver.png` |
| F40 | Duplicados | Pares con tipo, distancia, minutos, Fusionar | Igual (C3), sin «DBSCAN» | ✅ | `real-03-duplicados.png` |
| F41 | Duplicados | El símbolo se desliza al conservado y muestra «×N» | No hay animación ni «×N» | ❌ | `real-04-fusion.png` |
| F42 | Bandeja | «Bandeja al día» + «Ver N restricciones vigentes» | Igual | ✅ | `real-24-estado-vacio.png` |
| F43 | Bandeja | Vacíos de Validados y Duplicados | Igual | ✅ | `real-04-fusion.png` |
| F44 | Bandeja | Esqueleto de carga | Igual (`aria-busy`) | ✅ | `real-24-estado-cargando.png` |
| F45 | Bandeja | «hace N min» se actualiza | Cada 30 s | ✅ | 4 → 6 min en la misma sesión |
| F46 | Eventos | Hora, ícono, título, «código · calle · barrio» | Hora, ícono, título; detalle «AC-… · Inundacion» o «Penalizacion · tramo 50108» (texto crudo, sin calle) | 🟡 | `real-09-eventos-filtro.png` |
| F47 | Eventos | Filtros Todos/Reportes/Restricciones/Cuadrillas | Igual, más «Lluvia» | ✅ | `real-09-eventos-filtro.png` |
| F48 | Eventos | Pausar/Reanudar flujo | Igual, con «N eventos nuevos en pausa» | ✅ | registro de `r5` |
| F49 | Eventos | Clic en un evento: vuela y destella | Vuela | ✅ | centro `-17.7833` → `-17.7845` |
| F50 | Eventos | «Accesibilidad recalculada» tras validar | Código presente; necesita grafo y hospitales; no ejercitado | 🟡 | `SalaDeSituacion.tsx:357-377` |
| F51 | Eventos | Historial de 6 h al abrir | Igual (C5) | ✅ | `real-01-inicio-dark.png` |
| F52 | Eventos | Nuevo reporte en vivo: bandeja, mapa, evento, anuncio | Igual por el hub | ✅ | registro de `r12` |
| F53 | Cuadrillas | Código, nombre, estado, responsable, «GPS cada 15 s» | Iniciales y nombre de la cuenta, estado, órdenes abiertas | 🟡 | `real-10-cuadrilla-clic.png` |
| F54 | Cuadrillas | Sin conexión: última posición y ejecuciones en cola | Igual (C7) | ✅ | `real-10-cuadrilla-clic.png` |
| F55 | Cuadrillas | Clic: vuela y destella | Vuela a z16 | ✅ | registro de `r5` |
| F56 | Cuadrillas | Se mueven en el mapa | Se mueven con cada posición GPS real | ✅ | `r13`: marcador CG 1124,435 → 1182,374 |
| F57 | Mapa | Mapa base OSM con calles y nombres bien visibles | MapLibre con el estilo del servidor propio; calles muy tenues en oscuro a z12 | 🟡 | ver «Diferencias visuales» |
| F58 | Mapa | Forma por tipo; pendiente contorno, validado relleno | Igual | ✅ | `real-21-tooltip.png`, `real-01-inicio-light.png` |
| F59 | Mapa | Pulso en pendientes, anillo en el seleccionado | Anillo visible; pulso en código | ✅ | `real-21-tooltip.png` |
| F60 | Mapa | Sugeridos punteados, elegidos resaltados | Igual | ✅ | `real-21-tooltip.png` |
| F61 | Mapa | Bloqueo rojo sólido, Penalización ámbar punteada | Igual | ✅ | `real-01-inicio-dark.png` |
| F62 | Mapa | Tooltip en cualquier tramo con nombre, barrio, índice, largo, restricción y pista | Solo en capas de la Sala y sin nombre | ❌ | Flujo de triaje 4 |
| F63 | Mapa | Clic en tramo: lo suma o quita | Solo en modo «Elegir en el mapa» | 🟡 | Flujo de triaje 3 |
| F64 | Mapa | Clic en tramo restringido sin reporte: abre Validados | No hace nada | ❌ | `SalaDeSituacion.tsx:210` |
| F65 | Mapa | Clic en un símbolo: lo selecciona | Igual y vuela | ✅ | `real-23-clic-simbolo.png` |
| F66 | Mapa | Destello al validar, fusionar o elegir | Código presente; no se verificó en captura | 🟡 | `SalaDeSituacion.tsx:387-390` |
| F67 | Mapa | Zoom + − ⌖ | Igual, más norte, 3D, ubicación, pantalla completa | ✅ | `real-01-inicio-dark.png` |
| F68 | Mapa | ← ↑ → ↓ + − 0 con foco en el mapa | Igual | ✅ | `r4`: z16 → z17 → z12 |
| F69 | Mapa | Leyenda de una línea que suma una pastilla por capa activa | 9 a 12 pastillas en 3 filas aun con solo las capas base; sin pastilla de servicios | 🟡 | `real-12-capa-svc.png` |
| F70 | Capas | Reportes, Restricciones, Cuadrillas, Servicios | Igual; servicios por tipo con interruptores | ✅ | `real-11-capas.png` |
| F71 | Capas | Susceptibilidad por tramo | Se dibuja; en producción falta cargar la tabla | ⛔ | «Capas del mapa» |
| F72 | Capas | Gi* con 95 % y 99 % | Se dibuja; leyenda «alta / baja» | 🟡 | `real-12-capa-gi.png` |
| F73 | Capas | Accesibilidad a hospitales con restricciones | Se dibuja; cortes de minutos distintos | 🟡 | `real-12-capa-acc.png` |
| F74 | Capas | Sentinel-2 | No existe (T60, sin imágenes publicadas) | ⛔ | — |
| F75 | Capas | Sentinel-1 | No existe (T60) | ⛔ | — |
| F76 | Tiempo | Histograma cada 10 min, curva de lluvia, conteo | Igual (C6) | ✅ | `real-01-inicio-dark.png` |
| F77 | Tiempo | Repetir/Pausar, «Reproduciendo HH:MM · acciones en pausa», acciones bloqueadas | Igual; la bandeja se deshabilita con aviso | ✅ | `real-19-repetir.png` |
| F78 | Tiempo | Deslizador y «En vivo» / G | Igual | ✅ | `real-20-scrub.png` |
| F79 | Paleta | Grupos Acciones, Reportes, Restricciones, Calles, Barrios, Servicios, Cuadrillas, Capas | Faltan «Validar reporte actual» y la lista de servicios sin buscar; «Barrios» trae lugares de Photon (p. ej. «Planet Bike, Centro»); las calles muestran la clase en inglés («primary · a 1163 m»); los reportes muestran «Pendiente» en vez de la calle | 🟡 | `real-14-paleta.png`, `real-15-paleta-cuarto.png` |
| F80 | Ayuda | Atajos | Igual y más completo | ✅ | `real-16-ayuda.png` |
| F81 | Modal | Órdenes preventivas con cuadrilla por fila (la sin conexión deshabilitada), «Enviar N» | Igual, pero propone por defecto la cuadrilla con menos órdenes aunque esté sin conexión | 🟡 | `real-18-preventivas.png`, `OrdenesPreventivasModal.tsx:63-65` |
| F82 | Avisos | Hasta 3 avisos, se van a los 4,2 s (8 s con acción) | Avisos con acción iguales; los anuncios sin acción quedan fijos en la píldora inferior | 🟡 | `real-12-capa-acc.png` |
| F83 | Estados | Banner de desconexión con «Reintentar ahora» | Igual con el hub real | ✅ | `real-24-estado-desconectado.png` |
| F84 | Estados | Menú «Estados de demo» | No se porta | 🚫 | `proto-23-menu-estados.png` |
| F85 | Estados | «Cargando capas desde el servidor de mapas propio…» | Igual mientras carga el mapa | ✅ | `SalaDeSituacion.tsx` (`!map`) |
| F86 | Accesib. | Anuncios para lector de pantalla | Igual (`role=status`) | ✅ | registro de `r12` |
| F87 | General | Esc y clic afuera cierran los paneles | Igual | ✅ | registro de `r6` |
| F88 | Demo | Generador de reportes y órdenes aleatorias, reloj fijo 16:45 | No se porta | 🚫 | `01-sala-de-situacion.html:695-700, 870-873` |
| F89 | Demo | Nombres de responsables, códigos OC/OP, fechas de escenas de ejemplo | No se porta | 🚫 | `01-sala-de-situacion.html:758-761` |

## Capas del mapa

Capturas del usuario: `/tmp/sala-user/s/capa-*.png`; del prototipo: `proto-12-capa-*.png`; reales: `real-12-capa-*.png`.
Datos de producción leídos el 2026-12-10 con `curl -A 'Mozilla/5.0'` (solo endpoints públicos; los de equipo
responden 401 sin sesión).

| Capa | Prototipo | Sala real (arnés) | Endpoint | Datos en producción | Estado |
|---|---|---|---|---|---|
| Reportes ciudadanos | Contorno pendiente, relleno validado, forma por tipo | Igual; las órdenes se ven como anillos encima de los validados | `GET /api/incidentes?estado=…` | Los reportes reales | ✅ |
| Restricciones vigentes | Bloqueo rojo sólido, Penalización ámbar punteada | Igual | `GET /api/restricciones/vigentes?geometria=1` | Las reales | ✅ |
| Cuadrillas | Punto con código, sin conexión punteado | Punto con iniciales («CG»), sin conexión punteado; se mueve con cada GPS | `GET /api/cuadrillas/en-turno` + hub | Depende de que las cuadrillas usen la app con turno (T57) | ✅ |
| Servicios de emergencia | Ícono de hospital (cruz) y bomberos con el nombre | Puntos de color por tipo, sin ícono ni nombre en el mapa; sin pastilla en la leyenda | `GET /api/public/servicios` | 236 servicios: 57 hospitales, 126 clínicas, 47 policías, 6 bomberos (OSM, 2026-12-08) | 🟡 |
| Índice de susceptibilidad por tramo | Tramos en 3 colores (bajo/medio/alto), «Evaluación multicriterio AHP · es un índice, no una predicción» | Se dibuja con 5 clases (muy baja…muy alta) y el mismo texto | `GET /api/analisis/susceptibilidad` (equipo) | **Sin datos**: `SusceptibilidadTramo` no está cargada. Hay proceso: `python -m alerta_analysis susceptibilidad` y `carga-sql susceptibilidad` (`analysis/README.md:46-48`) | ⛔ |
| Concentración Gi* | Hexágonos 95 % y 99 % | Polígonos con leyenda «alta / baja» | `GET /api/analisis/concentracion` (equipo) | Se calcula sobre los reportes reales; no se pudo leer sin sesión | 🟡 |
| Accesibilidad a hospitales | Minutos por hexágono, cortes <10, 10–15, 15–20, >20 | Hexágonos con cortes ≤5, ≤10, ≤15, ≤25, >25 | `GET /api/analisis/accesibilidad` (equipo) y `/api/public/accesibilidad?servicio=Hospital` | 2047 hexágonos con minutos (1979 < 10 min, 57 de 10–15, 2 de 15–20, 9 sin ruta). **Población 0 en los 2047** (fuente «Expansión manual desde panel»): falta `python -m alerta_analysis poblacion` + `carga-sql poblacion` (WorldPop) | 🟡 ⛔ |
| Sentinel-2 L2A | Mosaico de demostración | No existe | — | Imágenes no publicadas (T60) | ⛔ |
| Sentinel-1 GRD | Agua detectada de demostración | No existe | — | Imágenes no publicadas (T60) | ⛔ |
| Leyenda combinada | Una línea; suma una pastilla por capa activa | Varias filas fijas aun con las capas base | — | — | 🟡 |
| Varias capas a la vez | Sí | Sí (probado: susceptibilidad, Gi*, accesibilidad, servicios) | — | — | ✅ |

## Diferencias visuales

- **Mapa base**. El prototipo dibuja un SVG de OpenStreetMap incrustado (`01-sala-de-situacion.html:329-386`) con
  avenidas y anillos gruesos, nombres de barrios en blanco y POIs con nombre: se lee la ciudad a primera vista
  (`proto-01-inicio.png`). La Sala usa MapLibre con el estilo `dark.json` del servidor propio: a zoom 12 las calles casi
  no se ven y los barrios salen en mayúsculas grises tenues (`real-01-inicio-dark.png`); a zoom 16 se ven calles
  finas (`real-21-tooltip.png`). En tema claro (`bright.json`) la red se ve bien (`real-01-inicio-light.png`). Para
  parecerse al prototipo en oscuro hace falta otro estilo oscuro con vías más marcadas; el servidor de mapas no se
  modifica, así que sería un estilo nuevo publicado en su carpeta de datos (a decidir).
- **Encuadre inicial**. El prototipo arranca con la ciudad entera entre los paneles; la Sala, en z12 centrada en
  `-17.7833,-63.1821`, deja Plan 3000 en el borde.
- **Barra superior**. La Sala agrega enlaces (Mesa de escenarios, Administración, Mapa público), botón de tema y «Tu
  cuenta»; el grupo derecho ocupa ~900 px y aplasta la isla de lluvia (F4).
- **Leyenda**. La del prototipo es una sola línea; la real ocupa tres filas de pastillas sobre el mapa.
- **Tipografía y medidas**. Paneles de 360 px a la izquierda y 320 px a la derecha, vidrio y radios iguales. Los
  eventos reales ocupan más alto por título (dos líneas) y el panel derecho tiene una fila extra de filtros («Lluvia»).
- **Bandeja**. La real agrega al final el bloque «Restricciones» (resumen y re-mapeo), que el prototipo no tiene.
- **Cuadrillas**. Iniciales («CG», «CN», «CP3») en lugar de códigos «C-02»; nombres de cuentas en lugar de responsables
  de demostración.
- **Atribución**. Sale dos veces: «© OpenMapTiles | © OpenStreetMap contributors | © OpenMapTiles © OpenStreetMap
  contributors» (`useBaseMap.ts:42` agrega `customAttribution` además de la del estilo).

## Problemas encontrados

Ordenados por impacto en el uso.

1. **Al validar no vuela al siguiente reporte** (`SalaDeSituacion.tsx:387-392`). La tarjeta cambia, el mapa no.
2. **Tras un error de envío y «Reintentar» con éxito, la Sala queda en el detalle del incidente validado** en vez de la
   tarjeta del siguiente (`SalaDeSituacion.tsx:296, 382-386`; `real-25b-tras-reintentar.png`).
3. **Tramos sin nombre, barrio ni índice** en la tarjeta, la cola, Validados, eventos y tooltip: la API del detalle y
   de `/api/tramos` no los da (`RuteoEndpoints.cs:34`), y la Sala no pasa `infoTramo` al tooltip
   (`SalaDeSituacion.tsx:588`).
4. **Tooltip solo sobre capas de la Sala**, nunca sobre las calles del mapa base (`useTooltipTramo.ts`, capas en
   `SalaDeSituacion.tsx:590`).
5. **Clic en el mapa no suma tramos** sin el botón «Elegir en el mapa», que además depende de descargar el grafo en el
   navegador.
6. **Órdenes preventivas: propone por defecto una cuadrilla sin conexión** (la de menos órdenes abiertas, sin mirar
   `en-turno`). En el arnés el envío fue `{"idCuenta":"c-07", …}` con C-07 «Sin conexión»
   (`OrdenesPreventivasModal.tsx:63-65`).
7. **Todos los tramos sugeridos vienen marcados**; con Penalización por radio pueden ser muchos.
8. **Anuncios fijos**: «Nuevo reporte: Calle anegada (AC-NEW1).» siguió en pantalla más de 2 minutos (`useSala.ts:135`,
   sin vencimiento).
9. **Isla de lluvia cortada** («Lluvia …») por la barra superior.
10. **Paleta**: «Barrios» muestra comercios de Photon; calles con la clase en inglés; falta «Validar reporte actual».
11. **Textos crudos de la API** en eventos: «Inundacion», «Penalizacion» sin tilde, «tramo 50108».
12. **Leyenda** sin pastilla de servicios y con clases distintas a las del prototipo.
13. **Atribución duplicada** del mapa.
14. Repetir 6 h: el botón Validar se ve habilitado aunque el `fieldset` está deshabilitado (`real-19-repetir.png`).
15. Sin enlace para saltar a la bandeja (F10).

Datos de producción a verificar (no son errores de código):

- `GET /api/public/clima/alerta` dice «Alerta Roja» con `umbralMm: 3` y `fuenteUmbral: "3.5"` (no parece una fuente),
  y `precipitacionMaxHorariaMm: 0.8`; `GET /api/public/clima/pronostico` tiene `umbralMmHora: null`. El umbral y su
  fuente quedan «a verificar».
- Población de los hexágonos en 0 y susceptibilidad sin cargar (ver «Capas del mapa»).

Consola del navegador en el arnés: sin errores ni avisos en las corridas a `localhost:5173`. En la primera corrida
(puerto 5199) el estilo del mapa falló por CORS: el servidor de mapas solo permite el origen `localhost:5173`; es del
entorno local, no de la Sala.

## Lo que no se pudo ejercitar

- Ajuste del clic al tramo con alerta-core y el recálculo de accesibilidad tras validar: necesitan el archivo del grafo
  vigente (`/api/grafo/vigente/archivo`), que el arnés no tiene.
- Destello y pulso: son animaciones; las capturas fijas no las muestran.
- Clic en una fila de la cola y ← → entre pestañas: no se probaron (el código está).
- Concentración Gi* y susceptibilidad con datos reales: son endpoints de equipo; no se usó una sesión de producción.
- Versión para celular: se tomó `real-26-movil.png` (390 × 844) sin analizarla; el prototipo no tiene versión móvil.

## Plan de lo que falta

Por impacto en el flujo de triaje primero.

| # | Qué | Dónde | Depende de |
|---|---|---|---|
| P1 | Volar al siguiente reporte al validar, rechazar o fusionar (y acercar a nivel de calle), y volver a la tarjeta del siguiente tras «Reintentar» con éxito | web `SalaDeSituacion.tsx` | — |
| P2 | Nombre, clase, largo, índice y nivel de cada tramo en `tramosSugeridosGeometria` y en `/api/tramos` (propiedades del GeoJSON), leídos de `RedVialTramos` y `SusceptibilidadTramo` | API `IncidenteEndpoints.cs`, `RuteoEndpoints.cs` | — |
| P3 | Barrio: guardar calle y barrio del punto al crear el incidente (Photon `reverse` del servidor propio) y, para tramos, una tabla de lugares OSM (`place=suburb\|neighbourhood\|quarter`) del mismo `.osm.pbf` | API + SQL + `alerta-build` | decisión de fuente (a/b/c del flujo 6) |
| P4 | Tarjeta, cola, Validados, eventos y paleta con «calle · barrio»; solo el sugerido más cercano marcado; «EXIF eliminado» y «Anónimo / con código de seguimiento» | web | P2, P3 |
| P5 | Capa de toda la red vial vigente (vector tiles o GeoJSON por bbox) para tooltip y clic directo en cualquier calle, sin el botón «Elegir en el mapa» | API + web | P2 |
| P6 | Tooltip con nombre · barrio, índice, largo, restricción y la pista cuando hay un reporte activo | web `useTooltipTramo` | P2, P5 |
| P7 | Cargar en producción `SusceptibilidadTramo` y la población WorldPop (`alerta_analysis susceptibilidad`, `poblacion`, `carga-sql`) | operación | acceso al servidor SQL |
| P8 | Órdenes preventivas: no proponer ni permitir por defecto cuadrillas sin conexión | web | — |
| P9 | Barra superior: mover enlaces a «Tu cuenta» para que la isla muestre «Alerta por lluvia <nivel> · <franja> · hasta N mm/h» | web | — |
| P10 | Leyenda de una línea por capa activa, con servicios; clases y cortes como el prototipo (o documentar por qué cambian) | web | — |
| P11 | Servicios con ícono y nombre al acercar | web `analisisLayers.ts` | — |
| P12 | Animación de fusión y «×N»; clic en tramo restringido abre Validados; anuncios que se van solos; textos legibles en eventos; atribución única; enlace «Saltar a la bandeja» | web | — |
| P13 | Estilo oscuro con vías más marcadas publicado en el servidor de mapas (sin cambiar su código) | datos del servidor de mapas | decisión del usuario |
| P14 | Sentinel-1 y Sentinel-2 | `analysis/` + servidor de mapas | T60 (imágenes de Copernicus) |
