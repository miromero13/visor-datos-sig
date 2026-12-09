# Alerta Cruceña en la web (Etapa 5: PT-21, PT-43, PT-50)

Mapa público de solo lectura, rutas con Google y Sala de situación del equipo, en el
mismo frontend que el módulo de agua. Plan: Etapa 5, §5.2, §5.3 y §16 de
`docs/fair/PLAN_IMPLEMENTACION_FERIA.md`. Contratos de la API: `backend/docs/incidentes.md`,
`backend/docs/ruteo.md` y `backend/docs/cuentas.md`.

## Rutas

| Ruta | Qué muestra | Sesión |
|---|---|---|
| `/` | Mapa público de Alerta Cruceña (D24). | Ninguna; las rutas piden Google (D40). |
| `/feria` | El mismo mapa, ya en Modo feria. | Ninguna. |
| `/privacidad`, `/condiciones` | Borradores legales sin revisión (D36). | Ninguna. |
| `/panel` | Ingreso del equipo y, con un rol del equipo, la Sala de situación (PT-21). | Cuenta de Alerta (Google o cuenta local vinculada, D30). |
| `/sig` | Portada de VisorDatosSIG (antes en `/`). | Ninguna. |
| `/login`, `/dashboard`, `/map`, … | Módulo de agua, sin cambios (V10). | Sesión del agua. |

- Las rutas de Alerta Cruceña quedan **fuera** del `AuthProvider` del agua: el mapa
  público y `/panel` nunca consultan `/api/auth/session` ni redirigen a `/login`.
- El logo de VisorDatosSIG y "Volver al proyecto" llevan a `/sig`.
- Cualquier otra ruta desconocida sigue mostrando la portada de VisorDatosSIG.
- El mismo bundle se sirve en `sig.devhooh.com` y `alerta.devhooh.com`; en ambos la raíz
  es el mapa de Alerta Cruceña (ver «Pendientes»).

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
- Estados vacíos honestos: «No hay incidentes validados en esta zona por ahora.» La alerta
  de lluvia y la accesibilidad (Etapa 9) se anuncian como todavía no publicadas.
- Pie: aviso de privacidad, condiciones de uso y panel del equipo.

### Borradores legales

`src/Presentation/Legal/*.md` son copias exactas de `docs/fair/legal/*.md`, porque la
imagen Docker del frontend solo recibe `frontend/` como contexto. `LegalPage.test.tsx`
falla si las copias difieren: al cambiar un borrador, copiarlo de nuevo. Se renderizan con
un subconjunto de Markdown propio (`markdown.ts`), sin HTML.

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

## Modo feria (diseño 03)

- Botón «Modo feria» en el mapa público, o `/feria`. Cambia al estilo `dark` del servidor
  de mapas (`setStyle`; las capas se vuelven a agregar en `style.load`).
- Solo lectura: oculta las rutas, el ingreso y el enlace al panel; muestra conteos por
  categoría con letra más grande.
- Textos sobre fondos lisos: no hay textura de lluvia detrás de ningún texto (corrección
  pendiente de §16.2).

## Sala de situación (`/panel`, PT-21, diseño 01)

- Con un rol del equipo, `/panel` muestra la Sala; la caja de cuenta (sesión, vincular la
  cuenta local, eliminar la cuenta) queda en «Tu cuenta».
- Bandeja: `GET /api/incidentes?estado=&categoria=&idTipo=&page=&pageSize=50`, filtros por
  estados (varios), categoría y tipo; «Cargar más» pide la página siguiente.
- Mapa: `GET /api/incidentes?estado=Pendiente,Validado,Derivado&pageSize=200`; color por
  estado y anillo rojo (bloqueo) o ámbar (penalización) cuando el tipo restringe el ruteo.
  Tocar un punto abre el incidente.
- Tiempo real: `@microsoft/signalr` contra `/hubs/operacion` con `withCredentials`. La web
  usa la cookie `alerta-crucena.access`, que el hub acepta en el negotiate y en el WebSocket;
  el token nunca queda en JavaScript. Si el primer intento falla se renueva la sesión una vez
  (`/api/auth/alerta/refresh`). `IncidenteReportado` entra a la bandeja en el momento con la
  marca «Nuevo» y un aviso; los demás eventos recargan las listas (300 ms de espera) y el
  detalle abierto. Estado visible: «En vivo», «Reconectando…», «Sin conexión en vivo» (con
  «Reconectar»).
- Detalle: foto privada pedida con la sesión y mostrada como `blob:` (solo equipo),
  descripción, derivación, restricciones del incidente.
- Acciones según estado y rol:
  - Pendiente (Validador o Administrador): **validar** (tipo, vigencia «la del tipo»,
    «otra duración» en horas o «hasta que se resuelva» solo en los tipos que lo permiten;
    tramos sugeridos para confirmar), **fusionar** (sugerencia de la API u otro incidente
    de la bandeja o del mapa) y **rechazar** (motivo opcional).
  - Validado (Validador o Administrador): **derivar** a una entidad activa.
  - Validado o Derivado (todo el equipo, también Cuadrilla): **resolver**.
- Restricciones: total vigente (`GET /api/restricciones/vigentes`) y las que no se pudieron
  re-mapear (`GET /api/restricciones/sin-remapear`, L22), con acceso a su incidente. Sin
  grafo cargado (503) se dice así.

## Pruebas

Vitest y Testing Library, con `fetch`, `maplibre-gl` (`src/test/maplibreMock.ts`), el script
de Google (`src/test/googleIdentityMock.ts`) y `@microsoft/signalr`
(`src/test/signalrMock.ts`) simulados: `alertaPublic.test.ts`, `alertaRutas.test.ts`,
`alertaEquipo.test.ts`, `operacionHub.test.ts`, `AlertaMapPage.test.tsx`,
`LegalPage.test.tsx` y `SalaDeSituacion.test.tsx`.

## Pendientes y huecos de la API

- **Entidades para validadores:** `GET /api/admin/entidades` es solo de Administrador. Una
  persona validadora no puede elegir entidad para derivar; la Sala se lo dice. Falta un
  listado de entidades activas para `AlertaValidador`.
- **Geometría de tramos:** `GET /api/restricciones/vigentes` y el detalle dan `idTramo` sin
  geometría, así que el mapa marca las restricciones en el punto de su incidente y no dibuja
  los tramos. Falta un endpoint GeoJSON de tramos (o de restricciones con geometría).
- **Re-validar restricciones sin re-mapear:** no hay acción en la API todavía (L25-7).
- **Dominio:** el mismo frontend responde en `sig.devhooh.com`; si se quiere la portada de
  VisorDatosSIG en la raíz de ese dominio hace falta separar por dominio (decisión pendiente).
- Alerta de lluvia y accesibilidad del mapa público: Etapa 9.
