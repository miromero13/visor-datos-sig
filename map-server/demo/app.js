// Map server demo: base map (PMTiles), Photon search and OSRM car routing.
// Every request is relative to the page origin; nothing is loaded from a CDN.
import * as maplibregl from './vendor/maplibre-gl.js';

/* global pmtiles */

const CONFIG = {
  center: [-63.1821, -17.7834], // Santa Cruz de la Sierra
  zoom: 12,
  minZoom: 4,
  maxZoom: 18, // data detail ends at z14; above that MapLibre overzooms
  dataMaxZoom: 14,
  // Loose box around Bolivia (lon/lat): SW, NE.
  maxBounds: [[-72.5, -25.5], [-55.0, -7.5]],
  styles: { bright: '/styles/bright.json', dark: '/styles/dark.json' },
  attribution: '© OpenMapTiles © OpenStreetMap contributors',
  searchDebounceMs: 300,
  searchMinChars: 3,
  searchLimit: 5,
  requestTimeoutMs: 15000,
};

const ROUTE_SOURCE = 'demo-route';
const ROUTE_LAYERS = ['demo-route-casing', 'demo-route-line'];
const EMPTY_FC = { type: 'FeatureCollection', features: [] };

// ---------------------------------------------------------------------------
// DOM helpers
// ---------------------------------------------------------------------------
const $ = (id) => document.getElementById(id);
const els = {
  panel: $('panel'),
  panelToggle: $('panel-toggle'),
  zoomValue: $('zoom-value'),
  zoomNote: $('zoom-note'),
  searchInput: $('search-input'),
  searchResults: $('search-results'),
  originLabel: $('origin-label'),
  destinationLabel: $('destination-label'),
  routeSummary: $('route-summary'),
  routeDistance: $('route-distance'),
  routeDuration: $('route-duration'),
  swapBtn: $('swap-btn'),
  clearBtn: $('clear-btn'),
  message: $('message'),
  statusRefresh: $('status-refresh'),
  statusList: $('status-list'),
};

let messageTimer = null;
function showMessage(text, kind = 'error', autoHideMs = 0) {
  clearTimeout(messageTimer);
  els.message.textContent = text;
  els.message.dataset.kind = kind;
  els.message.hidden = false;
  if (autoHideMs > 0) messageTimer = setTimeout(hideMessage, autoHideMs);
}
function hideMessage() {
  clearTimeout(messageTimer);
  els.message.hidden = true;
  els.message.textContent = '';
}

const numberFmt1 = new Intl.NumberFormat('es-BO', { maximumFractionDigits: 1, minimumFractionDigits: 1 });
const numberFmt0 = new Intl.NumberFormat('es-BO', { maximumFractionDigits: 0 });

// ---------------------------------------------------------------------------
// HTTP helpers with Spanish, user-readable errors
// ---------------------------------------------------------------------------
class ServiceError extends Error {
  constructor(message, status = 0) {
    super(message);
    this.status = status;
  }
}

function describeHttpError(service, status) {
  if (status === 429) return `Demasiadas solicitudes a ${service}. Espera unos segundos y vuelve a intentarlo.`;
  if (status === 502 || status === 503 || status === 504) return `El servicio de ${service} no está disponible en este momento. Inténtalo más tarde.`;
  if (status === 404) return `El servicio de ${service} no se encontró en este servidor (404).`;
  if (status === 400) return `La solicitud a ${service} no es válida (400).`;
  if (status >= 500) return `Error interno del servicio de ${service} (${status}).`;
  return `El servicio de ${service} respondió con un error (${status}).`;
}

async function fetchWithTimeout(url, { signal, timeoutMs = CONFIG.requestTimeoutMs, ...init } = {}) {
  const ctrl = new AbortController();
  const timer = setTimeout(() => ctrl.abort(new DOMException('timeout', 'TimeoutError')), timeoutMs);
  const onAbort = () => ctrl.abort(signal.reason);
  if (signal) {
    if (signal.aborted) ctrl.abort(signal.reason);
    else signal.addEventListener('abort', onAbort, { once: true });
  }
  try {
    return await fetch(url, { ...init, signal: ctrl.signal });
  } finally {
    clearTimeout(timer);
    if (signal) signal.removeEventListener('abort', onAbort);
  }
}

function isAbort(err, signal) {
  return err && err.name === 'AbortError' && (!signal || signal.aborted);
}

async function fetchJson(service, url, { signal } = {}) {
  let res;
  try {
    res = await fetchWithTimeout(url, { signal, headers: { Accept: 'application/json' } });
  } catch (err) {
    if (isAbort(err, signal)) throw err;
    if (err && err.name === 'TimeoutError') throw new ServiceError(`El servicio de ${service} tardó demasiado en responder.`);
    throw new ServiceError(`No se pudo conectar con el servicio de ${service}. Revisa tu conexión o el estado del servidor.`);
  }
  if (!res.ok) {
    // OSRM returns JSON bodies with a code for 400 errors (e.g. NoRoute); surface them.
    let body = null;
    try { body = await res.json(); } catch { /* not JSON */ }
    const err = new ServiceError(describeHttpError(service, res.status), res.status);
    err.body = body;
    throw err;
  }
  try {
    return await res.json();
  } catch {
    throw new ServiceError(`La respuesta del servicio de ${service} no es válida.`, res.status);
  }
}

// ---------------------------------------------------------------------------
// Map setup
// ---------------------------------------------------------------------------
// The ES module build resolves its worker relative to its own file name (.mjs);
// we vendor it as .js so nginx serves it with a JavaScript MIME type.
maplibregl.setWorkerUrl(new URL('./vendor/maplibre-gl-worker.js', import.meta.url).href);

const protocol = new pmtiles.Protocol();
maplibregl.addProtocol('pmtiles', protocol.tile);

let currentStyle = 'bright';

const map = new maplibregl.Map({
  container: 'map',
  style: CONFIG.styles[currentStyle],
  center: CONFIG.center,
  zoom: CONFIG.zoom,
  minZoom: CONFIG.minZoom,
  maxZoom: CONFIG.maxZoom,
  maxBounds: CONFIG.maxBounds,
  attributionControl: false,
  locale: {
    'NavigationControl.ZoomIn': 'Acercar',
    'NavigationControl.ZoomOut': 'Alejar',
    'NavigationControl.ResetBearing': 'Restablecer orientación',
    'ScaleControl.Meters': 'm',
    'ScaleControl.Kilometers': 'km',
    'AttributionControl.ToggleAttribution': 'Mostrar atribución',
  },
});

map.addControl(new maplibregl.NavigationControl({ visualizePitch: false }), 'top-right');
map.addControl(new maplibregl.ScaleControl({ unit: 'metric' }), 'bottom-right');
map.addControl(new maplibregl.AttributionControl({ compact: false, customAttribution: CONFIG.attribution }), 'bottom-right');

function updateZoom() {
  const z = map.getZoom();
  els.zoomValue.textContent = numberFmt1.format(z);
  els.zoomNote.classList.toggle('zoom-note--over', z > CONFIG.dataMaxZoom);
}
map.on('zoom', updateZoom);
updateZoom();

let lastMapErrorAt = 0;
map.on('error', (ev) => {
  // Avoid flooding the UI when many tiles fail at once.
  const now = Date.now();
  if (now - lastMapErrorAt < 5000) return;
  lastMapErrorAt = now;
  const status = ev && ev.error && ev.error.status;
  let text = 'No se pudo cargar parte del mapa. Revisa el estado de los servicios.';
  if (status === 429) text = 'Demasiadas solicitudes de mapa. Espera unos segundos.';
  else if (status === 404) text = 'Falta un recurso del mapa en el servidor (404). Revisa el estado de los servicios.';
  console.warn('Map error:', ev && ev.error);
  showMessage(text, 'error', 8000);
});

// ---------------------------------------------------------------------------
// Route layers (re-added after every style change)
// ---------------------------------------------------------------------------
let routeGeoJSON = EMPTY_FC;

function addRouteLayers() {
  if (!map.getSource(ROUTE_SOURCE)) {
    map.addSource(ROUTE_SOURCE, { type: 'geojson', data: routeGeoJSON });
  }
  const dark = currentStyle === 'dark';
  if (!map.getLayer(ROUTE_LAYERS[0])) {
    map.addLayer({
      id: ROUTE_LAYERS[0],
      type: 'line',
      source: ROUTE_SOURCE,
      layout: { 'line-join': 'round', 'line-cap': 'round' },
      paint: {
        'line-color': dark ? '#0b1020' : '#ffffff',
        'line-width': ['interpolate', ['linear'], ['zoom'], 8, 5, 14, 10, 18, 16],
        'line-opacity': 0.9,
      },
    });
  }
  if (!map.getLayer(ROUTE_LAYERS[1])) {
    map.addLayer({
      id: ROUTE_LAYERS[1],
      type: 'line',
      source: ROUTE_SOURCE,
      layout: { 'line-join': 'round', 'line-cap': 'round' },
      paint: {
        'line-color': dark ? '#4cc2ff' : '#1565d8',
        'line-width': ['interpolate', ['linear'], ['zoom'], 8, 3, 14, 6, 18, 10],
      },
    });
  }
}

function setRouteData(geojson) {
  routeGeoJSON = geojson;
  const src = map.getSource(ROUTE_SOURCE);
  if (src) src.setData(geojson);
}

map.on('load', addRouteLayers);

function switchStyle(name) {
  if (!CONFIG.styles[name] || name === currentStyle) return;
  currentStyle = name;
  const camera = {
    center: map.getCenter(),
    zoom: map.getZoom(),
    bearing: map.getBearing(),
    pitch: map.getPitch(),
  };
  document.documentElement.dataset.theme = name;
  map.once('style.load', () => {
    map.jumpTo(camera);
    addRouteLayers();
    refreshStyleStatus();
  });
  map.setStyle(CONFIG.styles[name], { diff: false });
}

document.querySelectorAll('input[name="map-style"]').forEach((input) => {
  input.addEventListener('change', () => { if (input.checked) switchStyle(input.value); });
});

// ---------------------------------------------------------------------------
// Origin / destination state
// ---------------------------------------------------------------------------
const points = {
  origin: { lngLat: null, label: '', marker: null },
  destination: { lngLat: null, label: '', marker: null },
};
const POINT_NAMES = { origin: 'Origen', destination: 'Destino' };

function getPickMode() {
  const checked = document.querySelector('input[name="pick-mode"]:checked');
  return checked ? checked.value : 'origin';
}
function setPickMode(mode) {
  const input = document.querySelector(`input[name="pick-mode"][value="${mode}"]`);
  if (input) input.checked = true;
}

function formatCoords(lngLat) {
  return `${lngLat.lat.toFixed(5)}, ${lngLat.lng.toFixed(5)}`;
}

function renderPointLabels() {
  for (const key of Object.keys(points)) {
    const p = points[key];
    const el = key === 'origin' ? els.originLabel : els.destinationLabel;
    if (!p.lngLat) {
      el.textContent = 'Sin fijar';
      el.classList.add('muted');
    } else {
      el.textContent = p.label || formatCoords(p.lngLat);
      el.classList.remove('muted');
      el.title = formatCoords(p.lngLat);
    }
  }
}

function createMarker(kind, lngLat) {
  const el = document.createElement('div');
  el.className = `marker marker--${kind}`;
  el.setAttribute('aria-label', POINT_NAMES[kind]);
  el.setAttribute('role', 'img');
  el.textContent = kind === 'origin' ? 'A' : 'B';
  const marker = new maplibregl.Marker({ element: el, draggable: true, anchor: 'bottom' })
    .setLngLat(lngLat)
    .addTo(map);
  marker.on('dragend', () => {
    const ll = marker.getLngLat();
    points[kind].lngLat = { lng: ll.lng, lat: ll.lat };
    points[kind].label = '';
    renderPointLabels();
    reverseGeocode(kind);
    computeRoute();
  });
  return marker;
}

/**
 * Sets origin or destination. When `label` is empty the point is labeled by
 * reverse geocoding. After setting the origin the mode advances to destination.
 */
function setPoint(kind, lngLat, label = '') {
  const p = points[kind];
  p.lngLat = { lng: lngLat.lng, lat: lngLat.lat };
  p.label = label;
  if (p.marker) p.marker.setLngLat(p.lngLat);
  else p.marker = createMarker(kind, p.lngLat);
  renderPointLabels();
  if (!label) reverseGeocode(kind);
  if (kind === 'origin' && !points.destination.lngLat) setPickMode('destination');
  computeRoute();
}

function clearAll() {
  for (const key of Object.keys(points)) {
    const p = points[key];
    if (p.marker) p.marker.remove();
    p.marker = null;
    p.lngLat = null;
    p.label = '';
  }
  routeController && routeController.abort();
  setRouteData(EMPTY_FC);
  els.routeSummary.hidden = true;
  setPickMode('origin');
  renderPointLabels();
  hideMessage();
  els.searchInput.value = '';
  closeResults();
}

function swapPoints() {
  const o = points.origin;
  const d = points.destination;
  [o.lngLat, d.lngLat] = [d.lngLat, o.lngLat];
  [o.label, d.label] = [d.label, o.label];
  for (const key of Object.keys(points)) {
    const p = points[key];
    if (p.lngLat) {
      if (p.marker) p.marker.setLngLat(p.lngLat);
      else p.marker = createMarker(key, p.lngLat);
    } else if (p.marker) {
      p.marker.remove();
      p.marker = null;
    }
  }
  renderPointLabels();
  computeRoute();
}

els.clearBtn.addEventListener('click', clearAll);
els.swapBtn.addEventListener('click', swapPoints);

map.on('click', (ev) => {
  // Clicking an existing marker must not move the active point.
  const target = ev.originalEvent && ev.originalEvent.target;
  if (target instanceof Element && target.closest('.marker')) return;
  closeResults();
  setPoint(getPickMode(), ev.lngLat);
});

// ---------------------------------------------------------------------------
// Reverse geocoding (Photon /reverse)
// ---------------------------------------------------------------------------
const reverseControllers = { origin: null, destination: null };

function photonLabel(props) {
  const parts = [];
  const name = props.name || '';
  const street = props.street ? `${props.street}${props.housenumber ? ' ' + props.housenumber : ''}` : '';
  if (name) parts.push(name);
  if (street && street !== name) parts.push(street);
  const place = props.district || props.locality || props.city || props.county || props.state;
  if (place && !parts.includes(place)) parts.push(place);
  return parts.join(', ');
}

async function reverseGeocode(kind) {
  const p = points[kind];
  if (!p.lngLat) return;
  reverseControllers[kind] && reverseControllers[kind].abort();
  const ctrl = new AbortController();
  reverseControllers[kind] = ctrl;
  const target = { ...p.lngLat };
  const url = `/photon/reverse?lon=${target.lng.toFixed(6)}&lat=${target.lat.toFixed(6)}&lang=es&limit=1`;
  try {
    const data = await fetchJson('búsqueda (Photon)', url, { signal: ctrl.signal });
    const feature = data && Array.isArray(data.features) ? data.features[0] : null;
    // Ignore stale answers if the point moved in the meantime.
    if (!feature || !p.lngLat || p.lngLat.lng !== target.lng || p.lngLat.lat !== target.lat) return;
    const label = photonLabel(feature.properties || {});
    if (label) {
      p.label = label;
      renderPointLabels();
    }
  } catch (err) {
    // Reverse geocoding is optional: keep coordinates as label, only log.
    if (!isAbort(err, ctrl.signal)) console.warn('Reverse geocoding failed:', err.message);
  }
}

// ---------------------------------------------------------------------------
// Routing (OSRM car profile)
// ---------------------------------------------------------------------------
let routeController = null;

function osrmErrorMessage(err) {
  const code = err.body && err.body.code;
  if (code === 'NoRoute') return 'No se encontró una ruta en auto entre esos puntos.';
  if (code === 'NoSegment') return 'Uno de los puntos está demasiado lejos de una vía transitable. Elige un punto más cercano a una calle.';
  if (code === 'TooBig') return 'La consulta de ruta es demasiado grande.';
  return err.message;
}

async function computeRoute() {
  const o = points.origin.lngLat;
  const d = points.destination.lngLat;
  if (!o || !d) {
    setRouteData(EMPTY_FC);
    els.routeSummary.hidden = true;
    return;
  }
  routeController && routeController.abort();
  const ctrl = new AbortController();
  routeController = ctrl;
  const coords = `${o.lng.toFixed(6)},${o.lat.toFixed(6)};${d.lng.toFixed(6)},${d.lat.toFixed(6)}`;
  const url = `/osrm/route/v1/driving/${coords}?overview=full&geometries=geojson`;
  els.routeSummary.hidden = false;
  els.routeSummary.setAttribute('aria-busy', 'true');
  els.routeDistance.textContent = '…';
  els.routeDuration.textContent = '…';
  try {
    const data = await fetchJson('rutas (OSRM)', url, { signal: ctrl.signal });
    if (ctrl !== routeController) return;
    if (!data || data.code !== 'Ok' || !Array.isArray(data.routes) || data.routes.length === 0) {
      const err = new ServiceError('No se encontró una ruta en auto entre esos puntos.');
      err.body = data;
      throw err;
    }
    const route = data.routes[0];
    setRouteData({ type: 'FeatureCollection', features: [{ type: 'Feature', properties: {}, geometry: route.geometry }] });
    els.routeDistance.textContent = numberFmt1.format(route.distance / 1000);
    els.routeDuration.textContent = numberFmt0.format(Math.max(1, Math.round(route.duration / 60)));
    hideMessage();
    fitRoute(route.geometry.coordinates);
  } catch (err) {
    if (isAbort(err, ctrl.signal)) return;
    setRouteData(EMPTY_FC);
    els.routeSummary.hidden = true;
    showMessage(osrmErrorMessage(err), 'error');
  } finally {
    if (ctrl === routeController) els.routeSummary.removeAttribute('aria-busy');
  }
}

function fitRoute(coordinates) {
  if (!coordinates || coordinates.length < 2) return;
  const bounds = coordinates.reduce(
    (b, c) => b.extend(c),
    new maplibregl.LngLatBounds(coordinates[0], coordinates[0]),
  );
  const canvas = map.getCanvas().getBoundingClientRect();
  const panelRect = els.panel.getBoundingClientRect();
  const wide = window.matchMedia('(min-width: 760px)').matches;
  const padding = wide
    ? { top: 60, bottom: 60, right: 60, left: Math.min(panelRect.right + 40, canvas.width / 2) }
    : { right: 40, left: 40, bottom: 50, top: Math.min(panelRect.bottom + 30, canvas.height / 2) };
  // Only move the camera if the route is not already comfortably visible.
  const view = map.getBounds();
  if (view.contains(bounds.getSouthWest()) && view.contains(bounds.getNorthEast()) && map.getZoom() > 11) return;
  map.fitBounds(bounds, { padding, maxZoom: 16, duration: 600 });
}

// ---------------------------------------------------------------------------
// Search with debounced autocomplete (Photon /api) — ARIA combobox pattern
// ---------------------------------------------------------------------------
let searchTimer = null;
let searchController = null;
let results = [];
let activeIndex = -1;

function closeResults() {
  els.searchResults.hidden = true;
  els.searchResults.replaceChildren();
  els.searchInput.setAttribute('aria-expanded', 'false');
  els.searchInput.removeAttribute('aria-activedescendant');
  results = [];
  activeIndex = -1;
}

function renderResults(features, emptyText = '') {
  els.searchResults.replaceChildren();
  results = features;
  activeIndex = -1;
  if (features.length === 0) {
    if (!emptyText) { closeResults(); return; }
    const li = document.createElement('li');
    li.className = 'search__empty';
    li.setAttribute('role', 'option');
    li.setAttribute('aria-disabled', 'true');
    li.textContent = emptyText;
    els.searchResults.append(li);
  } else {
    features.forEach((f, i) => {
      const props = f.properties || {};
      const li = document.createElement('li');
      li.id = `search-option-${i}`;
      li.className = 'search__option';
      li.setAttribute('role', 'option');
      li.setAttribute('aria-selected', 'false');
      const title = document.createElement('span');
      title.className = 'search__option-title';
      title.textContent = props.name || photonLabel(props) || 'Sin nombre';
      const sub = document.createElement('span');
      sub.className = 'search__option-sub';
      const subParts = [];
      if (props.street && props.street !== props.name) subParts.push(`${props.street}${props.housenumber ? ' ' + props.housenumber : ''}`);
      for (const k of ['district', 'city', 'state']) {
        if (props[k] && !subParts.includes(props[k]) && props[k] !== props.name) subParts.push(props[k]);
      }
      sub.textContent = subParts.join(', ');
      li.append(title, sub);
      // mousedown keeps focus handling simple (fires before input blur).
      li.addEventListener('mousedown', (ev) => { ev.preventDefault(); chooseResult(i); });
      els.searchResults.append(li);
    });
  }
  els.searchResults.hidden = false;
  els.searchInput.setAttribute('aria-expanded', 'true');
}

function setActive(index) {
  const options = els.searchResults.querySelectorAll('.search__option');
  if (options.length === 0) return;
  activeIndex = (index + options.length) % options.length;
  options.forEach((opt, i) => opt.setAttribute('aria-selected', String(i === activeIndex)));
  const active = options[activeIndex];
  els.searchInput.setAttribute('aria-activedescendant', active.id);
  active.scrollIntoView({ block: 'nearest' });
}

function chooseResult(index) {
  const f = results[index];
  if (!f || !f.geometry || !Array.isArray(f.geometry.coordinates)) return;
  const [lng, lat] = f.geometry.coordinates;
  const props = f.properties || {};
  const label = photonLabel(props) || props.name || '';
  const kind = getPickMode();
  els.searchInput.value = '';
  closeResults();
  setPoint(kind, { lng, lat }, label);
  if (!points.origin.lngLat || !points.destination.lngLat) {
    map.flyTo({ center: [lng, lat], zoom: Math.max(map.getZoom(), 15), duration: 800 });
  }
  showMessage(`${POINT_NAMES[kind]} fijado: ${label || formatCoords({ lng, lat })}`, 'info', 3000);
}

async function runSearch(query) {
  searchController && searchController.abort();
  const ctrl = new AbortController();
  searchController = ctrl;
  const c = map.getCenter();
  const params = new URLSearchParams({
    q: query,
    limit: String(CONFIG.searchLimit),
    lang: 'es',
    lat: c.lat.toFixed(5),
    lon: c.lng.toFixed(5),
  });
  try {
    const data = await fetchJson('búsqueda (Photon)', `/photon/api?${params}`, { signal: ctrl.signal });
    if (ctrl !== searchController) return;
    const features = data && Array.isArray(data.features) ? data.features : [];
    renderResults(features, 'Sin resultados para esa búsqueda.');
  } catch (err) {
    if (isAbort(err, ctrl.signal)) return;
    renderResults([], err.message || 'No se pudo completar la búsqueda.');
  }
}

els.searchInput.addEventListener('input', () => {
  clearTimeout(searchTimer);
  const q = els.searchInput.value.trim();
  if (q.length < CONFIG.searchMinChars) {
    searchController && searchController.abort();
    closeResults();
    return;
  }
  searchTimer = setTimeout(() => runSearch(q), CONFIG.searchDebounceMs);
});

els.searchInput.addEventListener('keydown', (ev) => {
  const open = !els.searchResults.hidden && results.length > 0;
  switch (ev.key) {
    case 'ArrowDown':
      if (open) { ev.preventDefault(); setActive(activeIndex + 1); }
      break;
    case 'ArrowUp':
      if (open) { ev.preventDefault(); setActive(activeIndex - 1); }
      break;
    case 'Enter':
      if (open) {
        ev.preventDefault();
        chooseResult(activeIndex >= 0 ? activeIndex : 0);
      } else {
        const q = els.searchInput.value.trim();
        if (q.length >= CONFIG.searchMinChars) { ev.preventDefault(); clearTimeout(searchTimer); runSearch(q); }
      }
      break;
    case 'Escape':
      if (!els.searchResults.hidden) { ev.preventDefault(); closeResults(); }
      break;
    default:
      break;
  }
});

els.searchInput.addEventListener('blur', () => { setTimeout(closeResults, 150); });

// ---------------------------------------------------------------------------
// Service status panel
// ---------------------------------------------------------------------------
function setStatus(check, state, text) {
  const li = els.statusList.querySelector(`[data-check="${check}"]`);
  if (!li) return;
  li.dataset.state = state;
  li.querySelector('.status__text').textContent = text;
}

function statusErrorText(err) {
  if (err instanceof ServiceError) {
    if (err.status === 429) return 'ERROR · límite de solicitudes (429)';
    if (err.status) return `ERROR · HTTP ${err.status}`;
    return 'ERROR · sin conexión';
  }
  if (err && err.name === 'TimeoutError') return 'ERROR · tiempo agotado';
  return `ERROR · ${err && err.message ? err.message : 'desconocido'}`;
}

async function checkHealth() {
  const res = await fetchWithTimeout('/health', { cache: 'no-store' });
  if (!res.ok) throw new ServiceError('health', res.status);
  const body = (await res.text()).trim();
  if (body !== 'ok') throw new Error('respuesta inesperada');
  return 'OK';
}

async function checkStyle() {
  const url = CONFIG.styles[currentStyle];
  const res = await fetchWithTimeout(url, { cache: 'no-store' });
  if (!res.ok) throw new ServiceError('style', res.status);
  const style = await res.json();
  const raw = JSON.stringify(style);
  if (style.version !== 8) throw new Error('versión de estilo no válida');
  if (raw.includes('{{MAP_BASE_URL}}')) throw new Error('estilo sin renderizar');
  const hasPmtiles = Object.values(style.sources || {}).some((s) => typeof s.url === 'string' && s.url.startsWith('pmtiles://'));
  if (!hasPmtiles) throw new Error('sin fuente PMTiles');
  return `OK · ${currentStyle === 'dark' ? 'oscuro' : 'claro'}`;
}

async function checkTiles() {
  // Read the fixed 127-byte PMTiles v3 header with an HTTP Range request.
  const res = await fetchWithTimeout('/tiles/bolivia.pmtiles', { headers: { Range: 'bytes=0-126' }, cache: 'no-store' });
  if (res.status !== 206 && !res.ok) throw new ServiceError('tiles', res.status);
  if (res.status !== 206) throw new Error(`sin soporte Range (HTTP ${res.status})`);
  const buf = new Uint8Array(await res.arrayBuffer());
  const magic = String.fromCharCode(...buf.slice(0, 7));
  if (magic !== 'PMTiles') throw new Error('cabecera PMTiles no válida');
  const version = buf[7];
  const maxZoom = buf.length > 101 ? buf[101] : undefined; // offset of max_zoom in v3 header
  return `OK · v${version}${maxZoom !== undefined ? ` · z${buf[100]}–z${maxZoom}` : ''}`;
}

async function checkOsrm() {
  const url = '/osrm/route/v1/driving/-63.1821,-17.7834;-63.1650,-17.7700?overview=false';
  const data = await fetchJson('rutas (OSRM)', url);
  if (!data || data.code !== 'Ok') throw new Error(data && data.code ? data.code : 'respuesta inesperada');
  return 'OK';
}

async function checkPhoton() {
  const data = await fetchJson('búsqueda (Photon)', '/photon/api?q=santa%20cruz&limit=1&lang=es');
  if (!data || !Array.isArray(data.features)) throw new Error('respuesta inesperada');
  return `OK · ${data.features.length > 0 ? 'con resultados' : 'sin resultados'}`;
}

const CHECKS = { health: checkHealth, style: checkStyle, tiles: checkTiles, osrm: checkOsrm, photon: checkPhoton };

async function runStatusChecks() {
  els.statusRefresh.disabled = true;
  await Promise.all(Object.entries(CHECKS).map(async ([name, fn]) => {
    setStatus(name, 'pending', 'Comprobando…');
    try {
      setStatus(name, 'ok', await fn());
    } catch (err) {
      setStatus(name, 'error', statusErrorText(err));
    }
  }));
  els.statusRefresh.disabled = false;
}

// Re-check only the style row after switching bright/dark.
async function refreshStyleStatus() {
  setStatus('style', 'pending', 'Comprobando…');
  try {
    setStatus('style', 'ok', await checkStyle());
  } catch (err) {
    setStatus('style', 'error', statusErrorText(err));
  }
}

els.statusRefresh.addEventListener('click', runStatusChecks);
runStatusChecks();

// ---------------------------------------------------------------------------
// Responsive panel toggle
// ---------------------------------------------------------------------------
els.panelToggle.addEventListener('click', () => {
  const collapsed = els.panel.classList.toggle('panel--collapsed');
  els.panelToggle.setAttribute('aria-expanded', String(!collapsed));
});

renderPointLabels();
