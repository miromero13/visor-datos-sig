import { vi } from "vitest";

/** jsdom has no WebGL: a recording stand-in for the parts of maplibre-gl the app uses. */
export const engine = { maps: [] as FakeMap[], markers: [] as FakeMarker[], protocols: new Map<string, unknown>(), fail: false };

export function resetEngine() {
  engine.maps = [];
  engine.markers = [];
  engine.fail = false;
}

export class FakeMap {
  options: any;
  handlers = new Map<string, Set<(event?: any) => void>>();
  sources = new Map<string, any>();
  layers = new Map<string, any>();
  controls: any[] = [];
  addControl = vi.fn((control: unknown) => { this.controls.push(control); return this; });
  remove = vi.fn(); resize = vi.fn();
  setBearing = vi.fn(); setPitch = vi.fn(); setMinPitch = vi.fn(); setMaxPitch = vi.fn();
  fitBounds = vi.fn(); zoomIn = vi.fn(); zoomOut = vi.fn(); jumpTo = vi.fn(); easeTo = vi.fn(); flyTo = vi.fn();
  triggerRepaint = vi.fn();
  dragRotate = { enable: vi.fn(), disable: vi.fn() };
  touchPitch = { enable: vi.fn(), disable: vi.fn() };
  getCenter = () => ({ lng: -60.97, lat: -16.39 });
  bounds: [number, number, number, number] = [-63.25, -17.85, -63.1, -17.7];
  getBounds = () => ({ getWest: () => this.bounds[0], getSouth: () => this.bounds[1], getEast: () => this.bounds[2], getNorth: () => this.bounds[3] });
  getZoom = () => 13; getBearing = () => 22; getPitch = () => 60;
  areTilesLoaded = () => true; isMoving = () => false; isStyleLoaded = () => true;
  setStyle = vi.fn();
  getCanvas = () => document.createElement("canvas");
  hits: any[] = [];
  queryRenderedFeatures = (_geometry?: unknown, _options?: { layers?: string[] }) => this.hits;
  constructor(options: any) {
    if (engine.fail) throw new Error("WebGL unavailable");
    this.options = options;
    engine.maps.push(this);
  }
  on(name: string, handler: (event?: any) => void) {
    if (!this.handlers.has(name)) this.handlers.set(name, new Set());
    this.handlers.get(name)!.add(handler);
    return this;
  }
  off(name: string, handler: (event?: any) => void) { this.handlers.get(name)?.delete(handler); return this; }
  emit(name: string, event?: any) { this.handlers.get(name)?.forEach((handler) => handler(event)); }
  addSource(id: string, spec: any) { const source = { ...spec, setData: vi.fn((data: unknown) => { source.data = data; }) }; this.sources.set(id, source); }
  getSource(id: string) { return this.sources.get(id); }
  addLayer(layer: any) { this.layers.set(layer.id, layer); }
  getLayer(id: string) { return this.layers.get(id); }
  setPaintProperty = vi.fn(); setLayoutProperty = vi.fn();
}

export class FakePopup {
  html = ""; open = false;
  constructor(public options?: unknown) {}
  setHTML(html: string) { this.html = html; return this; }
  isOpen() { return this.open; }
}

export class FakeMarker {
  lngLat: [number, number] | null = null; popup: FakePopup | null = null; map: FakeMap | null = null;
  remove = vi.fn(() => { this.map = null; return this; });
  constructor(public options?: { element?: HTMLElement; color?: string }) { engine.markers.push(this); }
  setLngLat(lngLat: [number, number]) { this.lngLat = lngLat; return this; }
  setPopup(popup: FakePopup) { this.popup = popup; return this; }
  getPopup() { return this.popup; }
  togglePopup() { if (this.popup) this.popup.open = !this.popup.open; return this; }
  addTo(map: FakeMap) { this.map = map; return this; }
}

export const maplibreMock = {
  setWorkerUrl: vi.fn(),
  addProtocol: vi.fn((name: string, handler: unknown) => { engine.protocols.set(name, handler); }),
  Map: FakeMap,
  Marker: FakeMarker,
  Popup: FakePopup,
  NavigationControl: class { constructor(public options?: unknown) {} },
};

/** Markers currently on a map. */
export const liveMarkers = () => engine.markers.filter((marker) => marker.map);
