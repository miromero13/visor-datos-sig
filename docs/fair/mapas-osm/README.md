# Mapas OSM para diseños (snapshot vectorial)

Mapas vectoriales de Santa Cruz de la Sierra (Bolivia) derivados de OpenStreetMap, listos para
**incrustar** en artboards HTML autocontenidos. No requieren ninguna URL externa al renderizar
(no se usan tiles de `tile.openstreetmap.org`).

> **Solo diseño.** Esto es un snapshot estático para maquetas. El script del generador produce
> únicamente estos assets de diseño; no forma parte del producto. En producción el mapa base sale
> del servidor de tiles propio descrito en `docs/fair/PLAN_IMPLEMENTACION_FERIA.md`.

## Atribución (obligatoria)

Datos © OpenStreetMap contributors, bajo licencia ODbL — https://www.openstreetmap.org/copyright

Todo artboard que muestre estos mapas debe mostrar visiblemente el texto
`© OpenStreetMap contributors` (puede incluir el enlace como texto). Los SVG ya lo llevan en
`<desc>` y los JSON en el campo `attribution`, pero eso no sustituye la atribución visible.

## Archivos

| Archivo | Contenido |
|---|---|
| `ciudad.svg` | Ciudad: anillos 1–8, centro y Plan 3000. Vías motorway/trunk/primary/secondary/tertiary (+ enlaces), ríos/canales/drenajes/arroyos, agua, parques grandes (≥ 4 ha). |
| `ciudad.json` | bbox, proyección, viewBox, conteos, POIs (hospitales y bomberos con nombre), barrios (`places`), anclas de etiquetas (anillos, Cristo Redentor, Grigotá, Santos Dumont, Virgen de Cotoca, Doble Vía La Guardia, Mutualista, Paurito, canales Isuto, Guapilo, Cotoca, Río Piraí, …) y `toXY`. |
| `piloto_plan3000.svg` | Zona piloto Plan 3000: además calles residential/unclassified/living_street/pedestrian (sin `service`), canales/drenajes y parques (≥ 0,2 ha). |
| `piloto_plan3000.json` | Igual que arriba; POIs hospital/clínica/bomberos/policía (incluye sin nombre, `name: ""`) y etiquetas para todas las vías tertiary+ y canales con nombre. |
| `map-osm-helper.js` | `OSM_EXTENTS` y `toXY(extent, lon, lat)`, más `toXY_ciudad` y `toXY_piloto_plan3000`. Script plano (sin módulos) para pegar dentro de `<script>`. |
| `generador/build_osm_maps.py` | Generador (Python stdlib). Solo produce estos assets de diseño. |

## Snapshot y extensiones

- Datos OSM: `timestamp_osm_base` 2026-12-08T03:31Z (consulta Overpass del 2026-12-07, hora de Bolivia).
- **ciudad**: S −17.86, O −63.24, N −17.72, E −63.10 → viewBox `0 0 14840 15480` (m).
- **piloto_plan3000**: S −17.852, O −63.148, N −17.812, E −63.103 → viewBox `0 0 4769 4423` (m).
  Se desplazó hacia el sur respecto a la propuesta inicial (S −17.835 … N −17.795) porque el nodo
  `place` "Plan 3000" de OSM está en −17.8367, −63.1257, justo en el borde sur de esa caja.
  Ahora queda dentro, con los barrios del Plan 3000 (San Martín, Mineros, 18 de Marzo, etc.).

## Proyección y simplificación

- Equirectangular local. Origen arriba‑izquierda = (oeste, norte); x hacia el este, y hacia el sur,
  en metros. Norte arriba.
- `x = (lon − west) · mx`, `y = (north − lat) · my`, con `mx = 111320 · cos(lat_centro)` y
  `my = 110574`. Los valores exactos están en cada JSON (`projection`) y en `map-osm-helper.js`.
- Recorte a la caja (Liang–Barsky para líneas, Sutherland–Hodgman para polígonos).
- Douglas–Peucker: 12 m en ciudad, 3 m en piloto. Coordenadas redondeadas a metros enteros,
  comandos de path relativos.

## Estructura del SVG

```
<svg id="osm-<extent>" class="osm-map" viewBox="0 0 W H">
  <style>…estilos por defecto con :where() (especificidad 0)…</style>
  <g id="<extent>-parks"           class="parks">
  <g id="<extent>-water"           class="water">
  <g id="<extent>-canals"          class="canals">           paths .river .canal .drain .stream
  <g id="<extent>-roads-minor"     class="roads-minor">      paths .residential .unclassified …
  <g id="<extent>-roads-tertiary"  class="roads-tertiary">   paths .tertiary .tertiary-link
  <g id="<extent>-roads-secondary" class="roads-secondary">
  <g id="<extent>-roads-primary"   class="roads-primary">    primary + trunk + motorway (+ links)
```

- Los ids llevan el prefijo del extent para que ambos mapas puedan convivir en una misma página;
  las clases son las genéricas (`water`, `canals`, `roads-*`).
- Los `<path>` no tienen colores ni grosores: todo viene de clases. El `<style>` por defecto usa
  `:where(.osm-map)`, así que cualquier regla del diseño lo sobreescribe.
- Todos los paths llevan `vector-effect="non-scaling-stroke"`: el grosor se expresa en px de
  pantalla aunque el viewBox esté en metros.

## Cómo incrustar

Definir el mapa una sola vez como `<symbol>` y reutilizarlo con `<use>`:

```html
<svg width="0" height="0" style="position:absolute" aria-hidden="true">
  <symbol id="osm-ciudad-sym" viewBox="0 0 14840 15480">
    <!-- pegar aquí el contenido interior de ciudad.svg (los <g>; el <style> va al CSS de la página) -->
  </symbol>
</svg>

<svg class="osm-map mapa-hero" viewBox="0 0 14840 15480">
  <use href="#osm-ciudad-sym"/>
  <!-- capas propias encima, en las mismas unidades: -->
  <circle cx="12116" cy="12904" r="120" class="poi"/>  <!-- toXY_ciudad(-63.125691, -17.8367037): Plan 3000 -->
</svg>
<p class="attr">© OpenStreetMap contributors</p>
```

```css
.mapa-hero .roads-primary path { stroke: var(--brand-ink); stroke-width: 2.5px; }
.mapa-hero .canals path        { stroke: var(--water); }
```

Nota: el contenido dentro de `<use>` vive en un shadow tree; los selectores descendientes desde
la página no lo alcanzan en todos los navegadores. Si un artboard necesita estilar capas por clase,
pegar el SVG en línea (no vía `<use>`) o fijar los estilos dentro del `<symbol>`. Las propiedades
heredables (`stroke`, `fill`, `color`) sí pueden fijarse en el `<use>`.

Para posicionar elementos propios (pins, etiquetas) usar los `x,y` de los JSON o `toXY` de
`map-osm-helper.js`. Las etiquetas traen `angle` en grados (−90…90, legible) para
`transform="rotate(angle x y)"`.

## Regenerar

```sh
TMP=$(mktemp -d)   # descargas fuera del repo; datos no confiables
# guardar ahí las respuestas JSON de Overpass (out geom), luego:
python3 -I docs/fair/mapas-osm/generador/build_osm_maps.py docs/fair/mapas-osm "$TMP"/r1.json "$TMP"/r2.json "$TMP"/r3.json
```

Consultas usadas (User-Agent `visor-datos-sig-design/1.0`):

1. Caja ciudad: `way[highway~motorway|trunk|primary|secondary|tertiary(_link)?]`,
   `way[waterway~river|canal|drain|stream]`, `way/relation[natural=water]`, `way[leisure=park]`,
   `nwr[amenity~hospital|clinic|fire_station|police]`, `node[place~suburb|neighbourhood|quarter]`.
2. Caja (−17.845, −63.155, −17.785, −63.095): `way[highway~residential|unclassified|living_street|pedestrian]`.
3. Franja (−17.856, −63.155, −17.845, −63.095): igual que 2, para cubrir el piloto desplazado al sur.

## Variables de entorno

```bash
# Este componente no lee variables de entorno: generador/build_osm_maps.py recibe la carpeta de salida y los JSON de
# Overpass como argumentos. TMP de «Regenerar» es solo una variable del shell para la carpeta temporal de descargas.
export TMP="$(mktemp -d)"
```
