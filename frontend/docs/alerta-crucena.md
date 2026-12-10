# Alerta Cruceña en la web (Etapa 5: PT-21, PT-43, PT-50; Etapa 7: órdenes de cuadrilla; Etapa 9: PT-64 y alerta de lluvia; administración, T34)

Mapa público de solo lectura, rutas con Google y Sala de situación del equipo, en el
mismo frontend que el módulo de agua. Plan: Etapa 5, §5.2, §5.3 y §16 de
`docs/fair/PLAN_IMPLEMENTACION_FERIA.md`. Contratos de la API: `backend/docs/incidentes.md`,
`backend/docs/ruteo.md`, `backend/docs/cuentas.md`, `backend/docs/cuadrillas.md` y
`backend/docs/alerta-lluvia.md`.

## Rutas

| Ruta | Qué muestra | Sesión |
|---|---|---|
| `/` | Mapa público de Alerta Cruceña (D24); en un host de portada, la portada de VisorDatosSIG (ver «Ruteo por dominio»). | Ninguna; las rutas piden Google (D40). |
| `/privacidad`, `/condiciones` | Borradores legales sin revisión (D36). | Ninguna. |
| `/panel` | Ingreso del equipo y, con un rol del equipo, la Sala de situación (PT-21). | Cuenta de Alerta (Google o cuenta local vinculada, D30). |
| `/panel/escenarios` | Mesa de escenarios (PT-64), con el mismo ingreso y los mismos roles que `/panel`. | Cuenta de Alerta con rol del equipo. |
| `/panel/admin` | Administración de Alerta Cruceña (T34, T35): entidades, tipos de incidente, cuentas y roles, umbrales de lluvia, métricas. | Cuenta de Alerta con rol Administrador; otro rol del equipo ve un aviso; sin sesión, el ingreso de `/panel`. |
| `/sig` | Portada de VisorDatosSIG (antes en `/`). | Ninguna. |
| `/login`, `/dashboard`, `/map`, … | Módulo de agua, sin cambios (V10). | Sesión del agua. |

- Las rutas de Alerta Cruceña quedan **fuera** del `AuthProvider` del agua: el mapa
  público y `/panel` nunca consultan `/api/auth/session` ni redirigen a `/login`.
- El logo de VisorDatosSIG y "Volver al proyecto" llevan a `/sig`.
- Cualquier otra ruta desconocida sigue mostrando la portada de VisorDatosSIG, en todos
  los hosts.

### Ruteo por dominio (T12c)

El mismo bundle se sirve en `sig.devhooh.com` y `alerta.devhooh.com`. `App` decide qué
muestra `/` según `window.location.hostname` (`src/Application/Services/hostRouting.ts`):

- **Host de portada** (`sig.devhooh.com` y cualquier host que empiece con `sig.`): `/` y
  las rutas desconocidas muestran la portada de VisorDatosSIG.
- **Cualquier otro host** (`alerta.devhooh.com`, `localhost`, `127.0.0.1`, …): `/` es el
  mapa público de Alerta Cruceña.
- `/sig`, `/panel` y el resto de las rutas funcionan igual en todos los hosts.

| Variable | Valor por defecto | Uso |
|---|---|---|
| `VITE_SIG_LANDING_HOSTS` | `sig.devhooh.com,sig.*` | Hosts de portada, separados por comas. Cada entrada es un host exacto o un prefijo terminado en `.*` (`sig.*` = cualquier host que empiece con `sig.`). Sin mayúsculas/minúsculas. Vacía = valor por defecto. Se incorpora al bundle al compilar (`ARG` del `Dockerfile`). |

Para probar la portada en local: `http://sig.localhost:5173/` (los navegadores resuelven
`*.localhost` a la máquina local) o agregar `localhost` a la variable.

## Mapa público (`AlertaMapPage`)

- MapLibre con el estilo `bright` del servidor de mapas (`useBaseMap`, sin modificar el
  servidor de mapas, D11), centrado en la Plaza 24 de Septiembre.
- `GET /api/public/incidentes?bbox=minLon,minLat,maxLon,maxLat&categoria=` al cargar y
  350 ms después de cada `moveend` (`PUBLIC_REFRESH_DEBOUNCE_MS`); la solicitud anterior se
  cancela. Sin cookies.
- Filtro por categoría con los chips de `GET /api/public/tipos-incidente`.
- Cada incidente se lista con tipo, categoría y vigencia. Un `Derivado` muestra
  «Derivado a &lt;entidad&gt;» y el enlace oficial (solo `http(s)`), y avisa si el canal
  todavía no está verificado (V23).
- En la web no se reporta: el panel lo dice e indica la app Android. No hay botón de reporte.
- Estados vacíos honestos: «No hay incidentes validados en esta zona por ahora.»
- Alerta de lluvia (T34, ver abajo) y accesibilidad a emergencias (Etapa 9, a pedido).
- Pie: aviso de privacidad, condiciones de uso y panel del equipo.

### Borradores legales

`src/Presentation/Legal/*.md` son copias exactas de `docs/fair/legal/*.md`, porque la
imagen Docker del frontend solo recibe `frontend/` como contexto. `LegalPage.test.tsx`
falla si las copias difieren: al cambiar un borrador, copiarlo de nuevo. Se renderizan con
un subconjunto de Markdown propio (`markdown.ts`), sin HTML.

## Alerta de lluvia en el mapa público (`AlertaLluviaAviso`, E9.4, D8, T34)

En `/`, debajo de los incidentes:

- `GET /api/public/clima/alerta` sin cookies, una vez al abrir el mapa.
- Muestra lo que da la API, sin calcular nada: el nivel («Sin datos», «Sin umbral calibrado», «Sin
  alerta», «Alerta amarilla», «Alerta naranja», «Alerta roja»), el `mensaje`, la lluvia observada y
  el pronóstico en mm (con el máximo por hora) solo si vienen, el umbral con su fuente solo si hay
  uno calibrado, «Fuente: Open-Meteo … · pronóstico del dd/mm/aaaa hh:mm (hora de Santa Cruz)», la
  atribución P9 y que aplica solo a anegamientos (Agua y drenaje).
- Mientras ningún umbral esté calibrado, la API responde `SinUmbralCalibrado` y eso es lo que se
  ve: nunca se inventa un nivel. Con `desactualizado` (y lecturas) avisa «Los datos de Open-Meteo
  pueden estar desactualizados.».
- Error: el `detail` de la API (por ejemplo el 503 o el 429 del límite público) o «No pudimos cargar
  la alerta de lluvia. Volvé a intentar en unos minutos.».

## Rutas con Google (`RoutePlanner`, D40, V33)

- Solo dentro de `GoogleSessionGate`: sin sesión se ve «Ingresá con Google para pedir
  rutas.» y no aparece ninguna opción de ruta.
- Origen y destino: búsqueda Photon (`AddressSearch`) o «Elegir … en el mapa».
- `pedirRuta` (§5.2):
  1. `GET {VITE_MAP_SERVER_URL}/osrm/route/v1/driving/{lon},{lat};{lon},{lat}?overview=full&geometries=geojson`
     desde el navegador (el límite por IP del servidor de mapas se aplica a cada persona).
  2. `POST /api/rutas` con `{ origen, destino, osrm: <LineString>, canal: "Web" }`.
  3. Si OSRM falla (429, 502, red o sin ruta), `POST /api/rutas` solo con `origen`,
     `destino` y `canal` (paso 4).
- Solo salen las coordenadas; la etiqueta del punto queda en el navegador.
- Resultado: `motor: "osrm"` dibuja la geometría de OSRM; `motor: "grafo"` dibuja la de la
  API. Se muestran distancia y duración, el motor, `SinRuta`, `FueraDeRed` (con la distancia
  a la calle más cercana si la API la da) y la fecha de la instantánea OSM (hora de Santa Cruz).
- `401`: se renueva la sesión una vez (`alertaFetch`); si sigue, se pide volver a ingresar.

## Mapa público (`/`, T43)

- Mismo diseño flotante que la Sala: mapa a pantalla completa, barra superior con la marca, el
  nivel de lluvia compacto, modo claro/oscuro y «Panel del equipo», y un panel flotante (hoja
  inferior debajo de `lg`) con categorías, incidentes, alerta de lluvia, accesibilidad, rutas y
  enlaces legales. La alerta de lluvia se pide una sola vez por página (`useAlertaLluvia`).

## Sala de situación (`/panel`, PT-21, diseño 01)

- Con un rol del equipo, `/panel` muestra la Sala; la caja de cuenta (sesión, vincular la
  cuenta local, eliminar la cuenta) queda en «Tu cuenta».
- Modo claro y oscuro (T42–T43): botón de sol y luna en el mapa público, la Sala, la Mesa, el
  ingreso al panel y Administración. Sin elección guardada sigue la preferencia del sistema
  (`prefers-color-scheme`); la elección se guarda en `localStorage` (`alerta-crucena.tema`) y vale
  para todas las páginas de Alerta. Los colores salen de variables CSS (`temaAlerta.ts`) y el
  mapa cambia entre `bright.json` y `dark.json` del servidor de mapas propio.
- Controles del mapa (T44): un solo grupo flotante (`ControlesMapaAlerta`) en el mapa público, la
  Sala y la Mesa: «Acercar», «Alejar», «Orientar al norte» (brújula que gira con el mapa y lo
  vuelve al norte y plano), «Vista inclinada (3D)», «Mi ubicación» (GPS del navegador; avisa si
  no hay permiso, si falla o si la ubicación está fuera de Bolivia), «Pantalla completa» (solo si
  el navegador la permite) y «Volver a Santa Cruz».
- Límites del mapa (T42): los mapas de Alerta (público, Sala, Mesa) no salen de la extensión de
  `bolivia.pmtiles` del servidor de mapas (`LIMITES_BOLIVIA`, leída de su cabecera PMTiles) ni se
  alejan más que el país entero (`ZOOM_MINIMO_BOLIVIA` = 5). Los mapas del módulo de agua no
  cambian.
- Distribución (diseño 01, T41): el mapa ocupa toda la pantalla con el estilo del tema activo
  del servidor de mapas propio y todo lo demás flota encima como paneles de vidrio: barra superior
  (marca, estado en vivo y hora de Santa Cruz; isla de lluvia con el estado real de
  `/api/public/clima/alerta`; «Buscar o ejecutar… ⌘K», «Capas», «?», enlaces y «Tu cuenta»),
  panel izquierdo de 360 px («Bandeja de reportes», ver abajo),
  panel derecho de 320 px («Eventos en vivo»), controles de zoom, leyenda y avisos. La cámara
  usa `setPadding` para centrar en el área visible entre los paneles. Debajo de `lg` los paneles
  pasan a una hoja inferior con el selector «Bandeja / Eventos».
- Eventos en vivo: cada evento del hub (reportes, restricciones, cuadrillas, lluvia), con
  filtros y «Pausar flujo». Para Validador y Administrador la lista arranca con las últimas 6 h
  de `GET /api/sala/eventos` (C5, T58) y se vuelve a pedir tras una reconexión; ver «Sala:
  fases 3–5» abajo. La cuadrilla ve solo los eventos de la sesión.
- Paleta ⌘K / Ctrl K o `/`: ver «Sala: fases 3–5» abajo. Atajos (la ayuda `?` lista
  exactamente estos): ⌘K / Ctrl K / `/` paleta, J/K siguiente y anterior, V valida, R abre los
  motivos de rechazo, F fusiona con el duplicado sugerido, B/P eligen bloqueo o penalización,
  1–4 la vigencia, ← → cambian de pestaña con el foco en las pestañas, G vuelve a en vivo en la
  línea de tiempo, L capas, Esc cierra, ? ayuda; con el foco en el mapa, flechas, + − y 0.
  «Vistas de la Sala» ya no existe (D3, T58): Órdenes, Análisis y Lluvia se abren desde las
  superficies del diseño 01 y desde la paleta.
- Velocidad: `precargarMapa` (`mapServer.ts`) abre la conexión con el servidor de mapas, carga
  MapLibre, el estilo y la cabecera del PMTiles mientras se verifica la sesión (`/panel`) o al
  entrar al mapa público (`/`).
- Parte del diseño 01 sin construir porque no hay datos reales: capas Sentinel-1 y Sentinel-2
  (fase 7 de `docs/fair/PLAN_SALA_SITUACION.md`; la fila aparece solo con una escena publicada).
- «Bandeja de reportes» (diseño 01, T53): pestañas **Pendientes / Validados / Duplicados** con
  contadores (total de la bandeja, incidentes Validado o Derivado del mapa y pares de
  duplicados) y el aviso «Atajos activos». Carga con esqueleto; un error se muestra en línea con
  «Reintentar».
  - Pendientes: `GET /api/incidentes?estado=Pendiente&page=&pageSize=50`. Arriba, la **tarjeta
    del reporte activo** (el elegido o el primero de la cola): código, tipo, «hace N min», lugar
    («Tramo N · barrio a verificar», o «Lugar a verificar» sin tramo sugerido: la API no da el
    barrio), nota ciudadana entre comillas, foto (o «Sin foto adjunta»), origen («Reporte
    ciudadano», «Reporte de cuadrilla», «Cargado por el equipo»), aviso «Posible duplicado de X:
    a N m, N min de diferencia» con «Fusionar F» (la sugerencia del detalle) y «Corregir tipo».
    Si carga la foto del endpoint privado del incidente, la tarjeta indica «EXIF eliminado»
    para PNG y WebP, o «EXIF eliminado salvo la orientación» para JPEG. No lo afirma de otras
    fuentes. El detalle de equipo no informa si el reporte es anónimo: ni el origen ciudadano
    ni el código de seguimiento lo acreditan.
    Debajo, «En cola · N pendientes» con el actual resaltado y «Cargar más». Vacía: «Bandeja al
    día» con «Ver N restricciones vigentes».
  - Validados: código, tipo, la restricción realmente creada (Bloqueo o Penalización ×N, leída
    del detalle), el tramo, «vigente hasta HH:MM» u «hasta resolver», y «Resolver». Vacía: «Sin
    restricciones vigentes».
  - Duplicados (Validador o Administrador): `GET /api/incidentes/duplicados` (pares pendientes a
    ≤ 400 m y ≤ 60 min) con «Fusionar» (el más reciente se fusiona en el anterior, como la sugerencia del detalle). Vacía: «Sin
    duplicados sugeridos».
  - Debajo de las pestañas sigue el resumen de restricciones y las que hay que re-mapear.
- Mapa: `GET /api/incidentes?estado=Pendiente,Validado,Derivado&pageSize=200`, con los
  símbolos del diseño 01 (T54, conectados en T58): forma por tipo (○ calle anegada, □ sumidero
  tapado, ◇ canal desbordado, △ calle bloqueada; ○ para otros tipos) y relleno por estado
  (pendiente con contorno cian, validado rojo, derivado violeta). Animaciones: pulso de los
  pendientes, caída del reporte que llega, destello al elegir y al mandar una acción, trazo de
  la restricción nueva; nada se mueve con `prefers-reduced-motion`. Tocar un símbolo abre el
  incidente. Un reporte con envío demorado pendiente no se dibuja.
- Restricciones en el mapa: `GET /api/restricciones/vigentes?geometria=1` dibuja cada
  restricción sobre su tramo (debajo de los puntos): **bloqueo** en línea continua roja
  (`#ff6b6b`) y **penalización** en línea punteada ámbar (`#f59e0b`), los mismos colores de la
  Sala. Una restricción sin geometría en el grafo cargado (`geometria: null`) no se dibuja y el
  resumen lo cuenta («N tramos sin geometría en la red vial vigente»). El punto del incidente
  ya no lleva anillo.
- Tramos afectados de la tarjeta: los sugeridos (`tramosSugeridosGeometria`, con largo y
  distancia al punto calculados de la geometría), los elegidos en el mapa («Elegir en el mapa»,
  alerta-core en WebAssembly ajusta el toque al tramo) y los buscados por nombre con
  `GET /api/tramos/buscar?q=&lat=&lon=&limite=8` (combobox: 2 letras mínimo, ↑ ↓ Enter Esc;
  muestra largo, índice y nivel de susceptibilidad). Al abrir la tarjeta solo se marca el sugerido
  más cercano con distancia calculable (en empate, el menor ID); si no se conoce ninguna distancia,
  no se marca ninguno. Las actualizaciones del reporte no pisan lo que marcaste. Los marcados se
  dibujan en el mapa (línea punteada cian). Sin ninguno marcado: «Asociá al menos un tramo antes de validar.»
- Tiempo real: `@microsoft/signalr` contra `/hubs/operacion` con `withCredentials`. La web
  usa la cookie `alerta-crucena.access`, que el hub acepta en el negotiate y en el WebSocket;
  el token nunca queda en JavaScript. Si el primer intento falla se renueva la sesión una vez
  (`/api/auth/alerta/refresh`). `IncidenteReportado` entra a la bandeja en el momento con la
  marca «Nuevo» y un aviso (y se vuelven a pedir los duplicados); los demás eventos recargan las
  listas (300 ms de espera) y el detalle abierto. Estado visible en la barra (T58,
  `IndicadorEnVivo` con `useConexionHub`): «En vivo · HH:MM:SS» o «Desconectado · datos de
  HH:MM»; sin conexión, el banner «Sin conexión en tiempo real desde las HH:MM…» con
  «Reintentar ahora».
- Detalle: foto privada pedida con la sesión y mostrada como `blob:` (solo equipo),
  descripción, derivación, restricciones del incidente.
- Acciones según estado y rol:
  - Pendiente (Validador o Administrador), en la tarjeta: **validar** con «Restricción para el
    ruteo» Bloqueo B / Penalización ×N P (por defecto `tipoRestriccionSugerido`; se manda
    `tipoRestriccion` solo si se cambia), «Vigencia» 2 h / 6 h / 12 h / Al resolver (teclas 1–4,
    «vence a las HH:MM» en hora de Santa Cruz; sin elegir rige la del tipo y «Al resolver» solo
    en los tipos que lo admiten) y los tramos marcados; **fusionar** con la sugerencia de la API
    (o desde «Duplicados») y **rechazar** con uno de tres motivos, que se manda en `motivo`:
    «Falso o broma», «Fuera de zona» o «Sin información». «Siguiente J» pasa al próximo. Sin
    conexión en tiempo real (`useConexionHub().estado` distinto de «conectado», o
    `conectado={false}`) «Validar» queda deshabilitado (`aria-disabled`) y al tocarlo dice «Sin
    conexión en tiempo real: reconectá antes de validar. No se guardó nada.» Validar, rechazar y
    fusionar usan el envío demorado de 8 s (D2, abajo).
  - Validado (Validador o Administrador): **derivar** a una entidad activa de
    `GET /api/entidades/activas` (validadores y administradores por igual). Sin entidades:
    «Todavía no hay entidades responsables cargadas. Una persona administradora tiene que
    cargarlas con su canal oficial.»; con 403: «Tu rol no tiene permiso para ver las entidades
    responsables. Pedile a una persona administradora que revise tus roles.» Nunca se inventan
    entidades.
  - Validado o Derivado (todo el equipo, también Cuadrilla): **resolver**.
- Restricciones: total vigente (`GET /api/restricciones/vigentes?geometria=1`) y las que no se
  pudieron re-mapear (`GET /api/restricciones/sin-remapear`, L22), con acceso a su incidente.
  Sin grafo cargado (503) se dice así.
- **Re-validar** una restricción sin re-mapear (Validador o Administrador; la cuadrilla solo
  la ve), con `POST /api/restricciones/{id}/revalidar`:
  - «Dar por vencida» pide confirmación y manda `{ "accion": "expirar" }`.
  - «Re-mapear» abre un formulario: dice si el tramo viejo sigue en la red vigente
    (`GET /api/tramos?ids=`, `desconocidos`); se agregan tramos por ID (se consultan con
    `GET /api/tramos`; los `desconocidos` se avisan y no se agregan) o con «Elegir en el
    mapa». Elegir en el mapa carga alerta-core en WebAssembly con el mismo grafo verificado y
    en caché que la Mesa (`useMotorSala`, solo al tocar el botón): cada toque ajusta al tramo
    más cercano a 50 m o menos y lo marca o desmarca, y se sugiere el tramo más cercano al
    incidente («Aceptar sugerencia»). Los tramos elegidos se dibujan en cian con su geometría
    de `GET /api/tramos`. Manda `{ "accion": "remapear", "tramos": [...] }`.
  - `GET /api/tramos` acepta hasta 200 ids por consulta (`Ruteo__MaxTramosPorConsulta` por
    defecto); `obtenerTramos` parte la lista en lotes de 200 y junta `features` y
    `desconocidos`.
  - Los errores de la API (400, 404 «La restricción no existe o ya no está pendiente de
    re-validar.», 503) se muestran tal cual. Al terminar, la Sala recarga las listas.
  - Tiempo real: `RestriccionActivada` y `RestriccionLevantada` recargan las restricciones
    vigentes y sin re-mapear. Si otra persona re-validó la restricción que estás re-mapeando,
    el formulario se cierra y se avisa «Otra persona ya re-validó la restricción del tramo N.».

## Sala: fases 3–5 del diseño 01 (T58, S29, S30 C5–C7, D2, D3)

- **Envío demorado con «Deshacer» (D2, `useEnvioDemorado`).** Validar, Rechazar y Fusionar (en
  la tarjeta y en «Duplicados») no se mandan al momento: aparece un aviso de 8 s con «Deshacer»
  y «Cerrar aviso» (por ejemplo «AC-… validado con Bloqueo en 1 tramo. Se envía en 8 s; podés
  deshacerlo.») y el reporte sale de la bandeja, del mapa y de los pares de duplicados. El
  pedido sale cuando el aviso vence, se cierra o lo empuja uno nuevo (máximo 3), cuando la Sala
  se desmonta, o enseguida con `fetch` `keepalive` al ocultar o cerrar la página (`pagehide`,
  `visibilitychange` oculto). «Deshacer» no manda nada, vuelve a mostrar el reporte en su
  tarjeta y anuncia «Validación de AC-… deshecha.». Los envíos pendientes siguen al pasar a otro
  reporte. Confirmado por la API: el aviso flotante de siempre («Incidente AC-… validado y
  publicado.») y la recarga. Desde la tarjeta, al preparar una decisión la Sala pasa al siguiente
  pendiente en el orden actual, salta los que ya tienen un envío en curso y acerca el mapa a nivel
  de calle (sin animación con movimiento reducido). Si no queda ninguno, la cámara no se mueve.
  Si falla, el error en línea queda en la tarjeta («No se pudo validar AC-…» y el mensaje de la API)
  y la Sala vuelve ahí si no cambiaste de selección. «Reintentar» programa otros 8 s; al confirmarse,
  la cámara va al siguiente reporte si seguís en el mismo contexto. No podés reintentar una
  validación sin conexión en tiempo real.
- **Eventos de las últimas 6 h (C5).** `GET /api/sala/eventos` llena «Eventos en vivo» con la
  hora real de cada evento; después siguen los del hub. Como el hub no manda un id, una
  publicación se reconoce por nombre y contenido: la misma no se lista dos veces (la copia
  guardada y la entrega en vivo). Error: «No pudimos cargar los eventos de las últimas 6 horas.»
  Vacía: «Sin eventos en las últimas 6 horas. Los nuevos aparecen acá en el momento.»
- **Línea de tiempo (C6, `useLineaTiempo` + `LineaTiempoSala`).** Abajo entre los paneles
  (oculta debajo de `lg`): `GET /api/sala/linea-tiempo` (últimas 6 h) con 36 barras de 10 min,
  la curva punteada de lluvia observada de Open-Meteo (`lluviaObservada`; sin datos no hay
  curva ni leyenda), el control deslizante de 0 a 360 min, «Repetir 6 h» (3 min cada 120 ms;
  400 ms con movimiento reducido; «Pausar») y «En vivo G». Fuera de en vivo dice «Reproduciendo
  HH:MM · acciones en pausa»: el mapa muestra en gris los reportes de ese momento y las
  restricciones vigentes entonces, sin cuadrillas, y **todas** las acciones quedan en pausa
  (los controles de la bandeja, incluido «Validar», se ven deshabilitados; los atajos V R F B P
  1–4 J K no hacen nada y el mapa no elige tramos ni abre reportes). En vivo se vuelve a pedir con cada recarga.
- **Cuadrillas en turno (C7, `useCuadrillasEnTurno`).** Debajo de los eventos:
  `GET /api/cuadrillas/en-turno` y los eventos del hub `PosicionCuadrillaActualizada` (mueve o
  suma) y `TurnoCuadrillaTerminado` (quita). Cada fila: iniciales y nombre real, «En ruta»,
  «En turno» o «Sin conexión» (cuando el último punto tiene más de 120 s, también sin evento
  nuevo), «N órdenes abiertas · posición de las HH:MM» o «última posición HH:MM · N ejecuciones
  en cola». Tocarla vuela a la cuadrilla. Debajo de cada una, sus órdenes abiertas (abren el
  detalle con reasignar y cancelar) y al final «Ver todas las órdenes» (con «· N observadas»).
  En el mapa, un marcador por cuadrilla con sus iniciales (punteado sin conexión); la capa
  «Cuadrillas» los oculta junto con los anillos de órdenes y los puntos de ejecuciones.
- **Órdenes, Análisis y Lluvia (D3).** Ya no hay pestañas: «Ver todas las órdenes» (cuadrillas
  en turno), «Abrir el análisis detallado: escenarios, cálculos y fuentes» (panel «Capas») y
  «Ver pronóstico» de la isla de lluvia, con «Revisar órdenes preventivas» (modal) y «Ver la
  lista priorizada». Las tres vistas también están en la paleta y vuelven con «Volver a la
  bandeja».
- **Capas** (panel del diseño 01): Reportes ciudadanos, Restricciones vigentes, Cuadrillas,
  Servicios de emergencia (todas las categorías; abajo siguen las categorías una por una),
  Índice de susceptibilidad por tramo, Concentración de reportes (Gi*) y Accesibilidad a
  hospitales (estas tres se piden al encenderlas con `cargarCapaAnalisisSala`, con «Cargando…»,
  la nota de la API o el error; una respuesta que llega después de apagarlas se descarta).
  Sentinel solo con una escena publicada.
- **Estilo de las capas (T66, fase 14, D7).** Un solo dueño del dibujo (`useAnalisisMapaSala`)
  usa los estilos de la Sala (`salaCapasAnalisis.ts`) con los mismos ID `analisis-*`, para las
  capas rápidas y para el análisis detallado (el detalle reemplaza solo su propia capa mientras
  está abierto; «Diferencia vs base» y «Hexágonos H3» siguen con el estilo compartido).
  Servicios: cruz de hospital y llama de bomberos con nombre desde zoom 15, el resto como
  puntos del color del catálogo; un clic en el punto, el ícono o el nombre abre el detalle.
  Accesibilidad en <10, 10–<15, 15–20 y >20 min, más «Sin ruta» y «Sin dato»; susceptibilidad en
  bajo, medio y alto; Gi* en 95 % y 99 %. Las capas analíticas quedan debajo de las operativas
  y se vuelven a dibujar sin pedir de nuevo los datos al cambiar de modo claro u oscuro.
- **Paleta** (⌘K, Ctrl K o `/`): Acciones (volver a en vivo, repetir 6 h, órdenes preventivas,
  pronóstico, vistas, capas…), Reportes pendientes, **Otros reportes** (al abrir pide
  `GET /api/incidentes?estado=Resuelto,Expirado,Rechazado,Fusionado&pageSize=200`; se buscan
  también por estado, por ejemplo «rechazado»), Restricciones vigentes, Calles
  (`GET /api/tramos/buscar` cerca del centro del mapa, cliente `buscarTramos` de
  `alertaEquipo.ts`; sin grafo, sin resultados), Barrios (Photon), Servicios
  (`GET /api/public/servicios`), Cuadrillas en turno, Órdenes y Capas.
- **Accesibilidad recalculada.** Después de validar o resolver, alerta-core en WebAssembly
  (`useAccesibilidadSala`, mismo grafo en caché que la Mesa) compara la accesibilidad a los
  hospitales de `GET /api/public/servicios?tipos=Hospital` con y sin las restricciones vigentes
  y lo anuncia en el feed («Accesibilidad recalculada»). Sin hospitales cargados o sin motor no
  se muestra ninguna cifra.
- **Mapa:** «Cargando capas desde el servidor de mapas propio…» hasta que carga; con el foco en
  el mapa, flechas (8 % del mapa), + − y 0 (Santa Cruz); tooltip del tramo bajo el puntero
  (nombre solo de la API, índice, clase, largo y restricción vigente). Leyenda en una sola línea
  con una pastilla por capa activa (formas por tipo, restricciones, cuadrillas, las categorías de
  servicios encendidas, clases de susceptibilidad, Gi* y minutos a hospital). Atribución del
  mapa una sola vez, dibujada por la Sala («© OpenStreetMap contributors · © OpenMapTiles»; el
  mapa se crea sin el control de atribución de MapLibre). Pie de la línea de tiempo: «Datos: ©
  OpenStreetMap contributors · reportes de Alerta Cruceña · lluvia: Open-Meteo».
- **Mapa oscuro de la Sala (T68, fase 17, D6).** Solo en la Sala, `ajustarEstiloOscuroSala`
  ensancha y aclara avenidas y anillos y marca los nombres de barrio de `dark.json` al cargarlo
  (`transformStyle` de `useBaseMap`, opcional y apagado en los demás mapas); `bright.json` y el
  servidor de mapas no cambian. Al cambiar de modo, la Sala recarga el estilo entero para que
  el ajuste corra de nuevo.
- Sin variables de entorno nuevas.

## Órdenes de cuadrilla en la Sala (Etapa 7, T23)

Solo para Validador y Administrador (la API responde 403 a Ciudadano y Cuadrilla; la Sala de
una cuenta con rol Cuadrilla no pide `/api/cuadrillas/*`, no muestra «Cuadrillas en turno» ni
el formulario). Contratos y mensajes: `backend/docs/cuadrillas.md`.

- **Crear desde el incidente.** En el detalle de un incidente `Validado` cuyo tipo genera
  órdenes (`generaOrdenCuadrilla: true` en el catálogo `GET /api/public/tipos-incidente`, el
  interruptor «Genera orden de cuadrilla» de Administración, T74; sin el campo no se ofrece;
  ningún otro estado) aparece «Orden de cuadrilla»
  con el formulario «Crear orden de cuadrilla»:
  - cuadrilla: `GET /api/cuadrillas/cuentas` (cuentas activas con rol Cuadrilla; cada opción
    dice cuántas órdenes abiertas tiene). Sin cuadrillas: «Todavía no hay cuentas activas con
    rol Cuadrilla. Una persona administradora tiene que asignar el rol desde las cuentas.»; con
    403: «Tu rol no tiene permiso para ver las cuadrillas. Pedile a una persona administradora
    que revise tus roles.» Nunca se inventan cuadrillas;
  - prioridad Alta, Media (por defecto) o Baja; indicaciones opcionales de hasta 500
    caracteres (se mandan sin espacios de más);
  - `POST /api/cuadrillas/ordenes` con `{ idIncidente, idCuenta, prioridad, indicaciones? }`.
    Los 400, 404, 409 y 422 se muestran tal cual los da la API (por ejemplo «El incidente ya
    tiene una orden abierta. Reasignala o cancelala antes de crear otra.»).
  - Si el incidente ya tiene una orden abierta (`Asignada` u `Observada`), en lugar del
    formulario se ve «Este incidente ya tiene una orden abierta: …» con «Ver orden».
- **«Ver todas las órdenes»** (en «Cuadrillas en turno» y en la paleta; si hay órdenes
  observadas dice «Ver todas las órdenes · N observadas»): `GET /api/cuadrillas/ordenes` con filtros de estado (varios;
  por defecto `Asignada` y `Observada`), cuadrilla, «Desde» y «Hasta» (días de Santa Cruz,
  UTC−4: `desde` = 00:00 del día, incluido; `hasta` = 00:00 del día siguiente, excluido) y
  páginas de 20 («Anterior», «Siguiente», «Página N de M · T órdenes»). Una orden `Observada`
  se resalta en naranja con «Necesita atención». Una orden de una cuenta eliminada dice «Sin
  cuadrilla (cuenta eliminada)».
- **Detalle de la orden** (`GET /api/cuadrillas/ordenes/{id}`): estado, prioridad, cuadrilla,
  fechas, indicaciones, enlace al incidente y las ejecuciones (de la más antigua a la más
  nueva) con resultado, observación, fecha del teléfono y de recepción, «Ver en el mapa» si
  tiene GPS (o «Sin ubicación GPS») y la foto, pedida con la sesión a
  `GET /api/cuadrillas/ejecuciones/{id}/foto` y mostrada como `blob:`. Los puntos GPS de las
  ejecuciones de la orden abierta se dibujan en el mapa.
- **Acciones** (solo con la orden abierta): «Reasignar a» otra cuadrilla activa (la actual no
  se ofrece; `POST …/reasignar`) y «Cancelar orden» con motivo opcional, que pide confirmar
  («Sí, cancelar la orden» / «No, volver») antes de `POST …/cancelar`. Los errores de la API se
  muestran tal cual.
- **Mapa:** todas las órdenes abiertas (`GET /api/cuadrillas/ordenes?estado=Asignada,Observada`,
  de a 200 páginas hasta completar) se dibujan como un **anillo** alrededor del punto de su
  incidente: verde (`#62d69e`) asignada, naranja más grueso (`#ff8a3d`) observada. Tocar el
  anillo abre la orden (el punto del incidente tiene prioridad). La leyenda suma «Orden de
  cuadrilla abierta», «Orden observada: necesita atención» y «Punto GPS de una ejecución».
- **Tiempo real:** `OrdenCuadrillaActualizada` (alta, cancelación, reasignación) y
  `EjecucionCuadrillaRegistrada` recargan las órdenes del mapa, la página de «Órdenes» y el
  detalle abierto de esa orden o de su incidente. Una ejecución se anuncia: «&lt;cuadrilla&gt;
  resolvió la orden de AC-…» o, con `NoResuelto`/`Observado`, «&lt;cuadrilla&gt; registró «No
  resuelto» en la orden de AC-…: necesita atención.»
- Sin variables de entorno nuevas.

## Lluvia en la Sala (E9.4, T34)

«Ver la lista priorizada» (desde «Ver pronóstico» de la isla de lluvia o la paleta, T58) y el modal
«Órdenes preventivas antes de la lluvia» («Revisar órdenes preventivas»), solo para Validador y
Administrador (la cuadrilla ve el pronóstico público, sin estas acciones, y no pide nada):

- `GET /api/clima/alerta/prioridades`: resumen de la alerta (nivel, mensaje, lluvia, fuente y fecha) y
  el `mensaje` de la lista tal cual (por ejemplo «Sin umbral calibrado: configurá los umbrales…» o
  «No hay alerta de lluvia activa en este momento.»). Con alerta activa, la lista «Elementos
  priorizados» en el orden de la API: nombre, tipo, origen («red de drenaje» o «incidente abierto»),
  susceptibilidad con su índice, distancia al tramo y prioridad sugerida. «Ver en el mapa» centra el
  mapa en el elemento.
- «Orden preventiva» abre el formulario: cuadrilla activa (`GET /api/cuadrillas/cuentas`, con los
  mismos avisos sin cuadrillas o sin permiso que las órdenes), prioridad (la sugerida por defecto) e
  indicaciones opcionales (hasta 500). Manda `POST /api/clima/alerta/ordenes-preventivas` con
  `{ idCuenta, prioridad, idElemento, tipoElemento, nombreElemento, indicaciones? }`; los 400/409 se
  muestran tal cual (por ejemplo «No hay una alerta de lluvia activa para crear órdenes
  preventivas.»). La orden creada aparece en «Órdenes» como preventiva.
- Tiempo real: el hub suma `AlertaLluviaActualizada`; la Sala anuncia «Alerta de lluvia: &lt;mensaje&gt;» y
  recarga la lista.

## Administración (`/panel/admin`, T34)

Solo con rol Administrador; la página va en su propio chunk (`AdminAlerta-*.js`, carga diferida desde
`PanelPage`). La Sala muestra el enlace «Administración» solo a administradores. Con otro rol del
equipo, la URL directa dice «La administración de Alerta Cruceña es solo para personas con rol
Administrador…» con «Volver a la Sala», sin pedir nada a `/api/admin/*`. Cinco pestañas (flechas
izquierda/derecha para moverse entre ellas); todos los mensajes de error de la API se muestran tal cual.

- **Entidades responsables** (`GET/POST /api/admin/entidades`, `PUT /api/admin/entidades/{id}`):
  lista con estado, verificación (con su fuente) y canal oficial (enlace solo `http(s)`); «Editar»,
  «Activar»/«Desactivar» (manda la entidad completa con `activa` cambiada) y «Nueva entidad» con
  todos los campos vacíos. Sin entidades: «Todavía no hay entidades responsables cargadas. Cargá cada
  una con su nombre y su canal oficial: Alerta Cruceña no sugiere entidades ni contactos.».
- **Tipos de incidente** (`GET /api/admin/tipos-incidente`, `PUT /api/admin/tipos-incidente/{id}`; T35): todos los
  tipos con los valores guardados, agrupados por categoría; un formulario por tipo con la vigencia por defecto y, en los
  tipos que penalizan, el factor (milésimas: 1000 = sin recargo) y el radio en metros, que empiezan con lo guardado.
  Debajo del nombre, «Guardado: factor 3000 (×3), radio 150 m, vigencia 12 h.» (o «factor sin cargar»). Explica que
  canal desbordado y sumidero tapado no se validan hasta tener factor y radio. Solo se mandan los campos cambiados y no
  vacíos (vaciar un campo no borra el valor guardado); sin cambios: «Indicá al menos un valor para cambiar.».
  Al lado de «Prioridad», la casilla «Genera orden de cuadrilla» (T74, S34; solo si la API devuelve
  `generaOrdenCuadrilla`): «Si está activado, la Sala ofrece «Crear orden de cuadrilla» en los incidentes validados de
  este tipo.». Se manda solo si cambió, y «Guardado: …» termina en «genera orden de cuadrilla» o «no genera orden de
  cuadrilla».
- **Cuentas y roles** (`/api/admin/cuentas*`): búsqueda, «Filtrar por rol» (Todas las cuentas,
  Cuadrillas, Validadores, Administradores, Ciudadanos; manda `rol`, T51) y páginas de 20; al abrir una
  cuenta, roles con casillas («Guardar roles»; el 409 de la última persona administradora se muestra tal
  cual), historial de roles (quién: «la configuración inicial», «el sistema», vos u otra persona
  administradora) y «Vincular usuario local». Abajo, «Nuevo integrante del equipo» (T51, S27;
  `POST /api/admin/cuentas/equipo`): correo, nombre y apellido, usuario local opcional (vacío: el correo),
  contraseña inicial (al menos 16 caracteres con mayúscula, minúscula, número y símbolo) y roles del equipo,
  con Cuadrilla marcada. Explica que la persona entra al panel o a la app con ese usuario y contraseña, o con
  Google usando el mismo correo (la misma cuenta y roles), y que a quien ya entró con Google se le asigna el
  rol desde su cuenta. Al crear: «Listo: &lt;nombre&gt; (&lt;roles&gt;) ya puede entrar con el usuario &lt;usuario&gt; y
  la contraseña inicial, o con Google usando &lt;correo&gt;.», vacía el formulario y recarga la lista; un rechazo
  de la API (400/409) se muestra tal cual y conserva lo escrito. Al final, «Crear cuenta local del equipo»
  (un usuario local que ya existe y al menos un rol del equipo).
- **Umbrales de lluvia** (`GET/PUT /api/admin/clima/umbrales`, `POST /api/admin/clima/sondear`):
  Amarilla, Naranja y Roja con umbral (mm), ventana (horas), fuente histórica y fecha de calibración;
  se guardan los tres juntos y un umbral vacío deja ese nivel sin calibrar. La API exige la fuente y el
  orden creciente. «Consultar Open-Meteo ahora» muestra «Lectura nueva: &lt;nivel&gt;. &lt;mensaje&gt;» o el error.
- **Métricas** (`GET /api/admin/metricas?desde&hasta`; T35, D37, D41): período «Últimos 7/30/90/365 días» (30 por
  defecto). Incidentes reportados en el período, por estado y por categoría; tabla «Tiempo observado por tipo» con
  reportes, vigencia por defecto y horas hasta validar, derivar y resolver (p50 · p90 y la cantidad de muestras; «Sin
  datos» sin muestras, nunca un número inventado); rutas pedidas por canal, motor y resultado («No se pidieron rutas en
  el período.»); órdenes de cuadrilla por estado y por tipo. Sin datos personales ni analítica de terceros.
- Sin variables de entorno nuevas.

## Mesa de escenarios (`/panel/escenarios`, PT-64, V40, diseño 02)

- Distribución (T43): mismo diseño flotante que la Sala. El mapa ocupa toda la pantalla y flotan
  la barra superior (marca, enlaces, «Tu cuenta», modo claro/oscuro), «Herramientas» a la
  izquierda, «Resultados del escenario» a la derecha, zoom, leyenda y avisos; debajo de `lg`, una
  hoja inferior con el selector «Herramientas / Resultados». Partes del diseño 02 sin datos ni API
  reales no se construyeron (comparador deslizante, umbral, KPI de población por bandas,
  hexágonos más afectados, casos predefinidos, franja de lluvia, órdenes preventivas).

Simulación de cortes en el navegador con `alerta-core` en WebAssembly (D43). La Sala
enlaza a la Mesa y la Mesa vuelve a la Sala. El guardia es el de `/panel` (`PanelPage`,
`vista="escenarios"`): sin sesión pide el ingreso, sin rol del equipo lo dice.

**Carga (en paralelo, `useMesaEscenarios`)**

1. `GET /api/grafo/vigente` (metadatos: `sha256`, fecha OSM, …). 503 → «Todavía no hay un
   grafo vial publicado…», sin mapa ni datos de ejemplo.
2. `GET /api/grafo/vigente/archivo`. Si IndexedDB (`alerta-crucena` / `grafos`, clave
   `sha256`) tiene una copia, se manda `If-None-Match: "<sha256>"`: con 304 se usa la copia.
   Siempre se verifica la suma con SubtleCrypto (`crypto.subtle.digest("SHA-256")`); si no
   coincide no se carga («La suma SHA-256 del grafo descargado no coincide…»). Una copia local
   dañada se descarga de nuevo. La caché guarda solo el último grafo; si falla (modo privado,
   cuota) se sigue sin caché.
3. `GET /api/restricciones/vigentes`. Si falla, la Mesa sigue con la red libre y lo dice; si
   su `sha256` no es el del grafo cargado, avisa que son de otra versión.
4. `import("alerta-wasm")` (`src/Infrastructure/Engine/alertaCore.ts`): import dinámico, así
   que el paquete y su `.wasm` quedan en su propio chunk y solo se descargan en la Mesa o al
   «Elegir en el mapa» de la Sala; el mapa público nunca los pide.

Un grafo sin aristas muestra «El grafo vigente no tiene calles cargadas…».

**Uso**

- Herramientas: «Elegir origen», «Elegir destino», «Cortar tramo» (Bloqueo) y «Penalizar
  tramo» (Penalización con el factor del campo «Factor de penalización (×)», ≥ 1; 2 = el
  doble de tiempo). Tocar el mapa ajusta el punto al tramo más cercano a 50 m o menos
  (`snap` de alerta-core); otro toque con el mismo tipo lo quita. También se puede cortar o
  penalizar escribiendo el ID del tramo («Cortar por ID», «Penalizar por ID»).
- La ruta entre origen y destino se recalcula en el navegador en cada cambio, **sin llamar a
  la API** (V40): A* y ajuste de 250 m, lo mismo que `POST /api/rutas`
  (`Ruteo__MaxAjusteMetros` por defecto). Se dibuja la polilínea que devuelve alerta-core y se
  muestra «Recalculada en tu navegador en N ms» (`performance.now()`). `SinRuta` y un extremo
  fuera de la red se dicen tal cual.
- «Tramos en el escenario» separa los que vienen de **restricciones vigentes** (línea
  continua; conservan su vigencia, y una que todavía no empieza no se aplica) de los
  **agregados a mano** (línea punteada; valen mientras dure el escenario). Cada uno se puede
  quitar; «Restablecer restricciones vigentes» las vuelve a poner. Los tramos se dibujan con
  `Graph.segmentGeometry` del paquete WebAssembly.
- **Accesibilidad a servicios de emergencia:** la Mesa recibe una `FuenteServicios`
  (`serviciosEmergencia.ts`). La API todavía no tiene un endpoint público de `Servicios`, así
  que la fuente por defecto dice «Todavía no hay un listado de hospitales y bomberos en la
  API…» y no calcula nada. Con una fuente real, calcula en vivo los hexágonos H3 (res. 9)
  alcanzados y los que quedan sin ruta, base contra escenario, con fuente y fecha.
- **Guardar:** `POST /api/analisis/escenarios` no existe todavía; la Mesa lo dice y ofrece
  «Exportar JSON» (`alerta-crucena/escenario`, versión 1: grafo con `sha256`, tramos con su
  origen, ruta).

**Paquete WebAssembly (build reproducible, sin artefactos versionados)**

- `engine/alerta-wasm/pkg/` (`wasm-pack build --release --target web`) está en `.gitignore`.
  Vite lo importa como `alerta-wasm` (alias en `vite.config.ts`; tipos por `paths` en
  `tsconfig.json`).
- `npm run wasm` lo compila (`scripts/wasm.mjs`, que agrega `/opt/homebrew/opt/rustup/bin` y
  `~/.cargo/bin` al `PATH`). `npm run dev` lo compila si falta o es más viejo que las fuentes
  de Rust (sin wasm-pack solo avisa). `npm run build` hace lo mismo y **falla** si no hay
  paquete ni wasm-pack (`vite.config.ts` también se niega a compilar sin él).
- Sin paquete, `npm run dev` y Vitest resuelven `alerta-wasm` a
  `src/Infrastructure/Engine/alertaWasmAusente.ts`: cargarlo falla con «El paquete
  alerta-wasm no está compilado: corré `npm run wasm`…» y la Mesa muestra su error de motor,
  en vez de un error del empaquetador. Las pruebas con el motor simulado corren igual.
- Docker: el `Dockerfile` tiene una etapa `wasm` (Rust + wasm-pack 0.15.1) que compila el
  paquete antes de `npm run build`; por eso el contexto de la imagen es la raíz del
  repositorio (ver `docs/deployment.md`).
- Tamaños (build del 2026-12-09): el chunk principal pasó de 780,79 kB (229,87 kB gzip) a
  781,77 kB (230,28 kB gzip); con la re-validación de la Sala (T21), que comparte la carga del
  grafo y el adaptador del motor con la Mesa, quedó en 797,30 kB (235,04 kB gzip) y
  `MesaDeEscenarios-*.js` en 19,7 kB (6,7 kB gzip). Solo en `/panel/escenarios`: `MesaDeEscenarios-*.js` 24,2 kB
  (8,4 kB gzip), `alerta_wasm-*.js` 10,6 kB (3,7 kB gzip) y `alerta_wasm_bg-*.wasm` 220,8 kB
  (96,6 kB gzip).
- Medición real (Node 24, mismo paquete `--target web` y el mismo adaptador
  `motorEscenarios.ts`, grafo de Santa Cruz 2,78 MB, 30.056 nodos / 74.871 aristas): carga del
  grafo con índice de ajuste 97,9 ms; Plaza 24 de Septiembre → Plan 3000 libre 9,856 km /
  870 s en 3,9 ms; con un tramo de la ruta bloqueado, 10,427 km / 960 s, mediana 1,87 ms
  (21 recálculos, mín. 1,82 ms, máx. 2,39 ms).
- Con las órdenes de cuadrilla de la Sala (T23) el chunk principal quedó en 817,52 kB
  (239,71 kB gzip).
- Con la alerta de lluvia y la pestaña «Lluvia» de la Sala (T34) el chunk principal quedó en
  823,91 kB (241,44 kB gzip); la administración va aparte en `AdminAlerta-*.js` (27,20 kB, 7,77 kB
  gzip), que solo se descarga en `/panel/admin`.

## Pruebas

Vitest y Testing Library, con `fetch`, `maplibre-gl` (`src/test/maplibreMock.ts`), el script
de Google (`src/test/googleIdentityMock.ts`) y `@microsoft/signalr`
(`src/test/signalrMock.ts`) simulados: `alertaPublic.test.ts`, `alertaRutas.test.ts`,
`alertaEquipo.test.ts` (entidades activas con 403 y lista vacía, tramos por lotes con
`desconocidos`, re-validación), `operacionHub.test.ts`, `AlertaMapPage.test.tsx`,
`LegalPage.test.tsx` y `SalaDeSituacion.test.tsx` (líneas de restricciones y de tramos
sugeridos, derivar, re-mapear por ID y en el mapa con `alerta-wasm` simulado, dar por vencida,
evento del hub).

- Órdenes de cuadrilla (T23): `alertaCuadrillas.test.ts` (rutas, cuerpos, filtros, rango de
  fechas de Santa Cruz, todas las órdenes abiertas por páginas, mensajes 409/422 tal cual) y
  `SalaOrdenes.test.tsx` (crear desde sumidero y canal, ningún otro tipo ni estado, sin
  cuadrillas, orden abierta en vez del formulario, lista con filtros y páginas, observada
  resaltada, ejecuciones con foto y GPS, cancelar con confirmación, reasignar, mapa y leyenda,
  eventos del hub, la cuadrilla no ve nada de esto).

- T58: `alertaSala.test.ts`, `alertaCuadrillasEnTurno.test.ts` (C7 y `keepalive`),
  `useEnvioDemorado.test.tsx`, `useCuadrillasEnTurno.test.tsx`, `useLineaTiempo.test.tsx`,
  `useSalaHistorial.test.tsx`, `LineaTiempoSala.test.tsx`, `CuadrillasEnTurno.test.tsx` y
  `SalaT58.test.tsx` (deshacer, envíos pendientes al navegar, `keepalive`, error tras la demora
  con «Reintentar», duplicados, conexión del hub, historial, cuadrillas en lista y mapa,
  repetición con acciones en pausa, paleta, teclado del mapa, accesibilidad recalculada).
- Ruteo por dominio: `AppHostRouting.test.tsx`.
- T34: `alertaClima.test.ts`, `alertaAdmin.test.ts`, la alerta de lluvia en `AlertaMapPage.test.tsx`
  (`/`, sin umbral calibrado, nivel activo con umbral, sin datos, error),
  `SalaLluvia.test.tsx` (lista priorizada, orden preventiva, 409 tal cual, evento del hub, la cuadrilla
  no la ve, enlace «Administración» solo para administradores) y `AdminAlerta.test.tsx` (guardia de
  rol, y por pantalla: lista, guardar, error de la API).
- Mesa de escenarios, con `alerta-wasm` simulado (`src/test/alertaCoreMock.ts`):
  `alertaGrafo.test.ts`, `escenarios.test.ts`, `motorEscenarios.test.ts`,
  `MesaDeEscenarios.test.tsx` y `AppMesaRoute.test.tsx`.
- `motorEscenarios.wasm.test.mjs` usa el paquete **real** (`--target web`) con los casos de
  `engine/fixtures/equivalence`: compila el paquete si falta o está viejo y, si no hay
  wasm-pack ni paquete, se salta con el mensaje `[motorEscenarios.wasm] SKIPPED: …`. CI
  tiene que instalar Rust (target `wasm32-unknown-unknown`) y wasm-pack en el job web para
  que no se salte y para que `npm run build` funcione.

## Pendientes y huecos de la API

- **Servicios de emergencia:** no hay endpoint público de `Servicios` (hospitales, bomberos);
  la accesibilidad de la Mesa queda detrás de `FuenteServicios` hasta que exista.
- **Guardar escenarios:** falta `POST /api/analisis/escenarios`; por ahora, exportación JSON
  local.
- **V40 contra la API:** la Mesa usa las mismas opciones que `POST /api/rutas`, y el
  adaptador reproduce los resultados de referencia de alerta-core
  (`motorEscenarios.wasm.test.mjs`), pero falta comparar contra la API en vivo con el mismo
  escenario (la API no recibe tramos simulados).
- **CORS del archivo de grafo:** la Mesa verifica la suma contra los metadatos, así que no
  necesita leer el encabezado `ETag`; si se quiere leerlo desde otro origen, la API debe
  exponerlo (`Access-Control-Expose-Headers: ETag`).
- **Tipos de incidente:** la API no tiene un `GET` de administración con `factorPenalizacion` y
  `radioPenalizacionM`; el catálogo público no los trae, así que la pantalla no puede mostrar los
  valores ya cargados (los campos empiezan vacíos y un campo vacío no cambia nada).
