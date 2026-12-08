import { useEffect, useImperativeHandle, useRef, useState, type Ref } from "react";
import type { Map as GLMap, MapMouseEvent, ErrorEvent, Marker } from "maplibre-gl";
import type { Extent, Feature, Layer, SearchResult } from "@/Application/Services/layers";
import { MAP_ATTRIBUTION, MAP_ATTRIBUTION_TEXT, basemapStyle, loadMapLibre, type BasemapId } from "@/Infrastructure/Maps/mapServer";
import { escapeHtml, type MapLibreModule } from "@/Infrastructure/Maps/overlays";
import { geometryBounds, syncMap3dLayers, type MapCamera, type MapCollections } from "./map3dStyle";
import "maplibre-gl/dist/maplibre-gl.css";

export interface Map3DHandle {
  capture: () => Promise<HTMLCanvasElement>;
  zoomIn: () => void;
  zoomOut: () => void;
  center: () => void;
  showAddress: (address: { lat: number; lon: number; label: string }) => void;
}
export interface Map3DProps {
  ref?: Ref<Map3DHandle>;
  /** 2D operation view: no pitch and no rotation. */
  flat?: boolean;
  camera: MapCamera | null;
  bearing: number;
  pitch?: number;
  basemap: BasemapId;
  layers: Layer[];
  data: MapCollections;
  palette: Record<string, string>;
  selected: { layer: Layer; feature: Feature } | null;
  target: SearchResult | null;
  extent: Extent | null;
  onSelect: (feature: Feature, layer: Layer) => void;
  onClear: () => void;
  onCameraChange: (camera: MapCamera) => void;
  onBearingChange: (bearing: number) => void;
  onPitchChange?: (pitch: number) => void;
  onFallback: () => void;
}

const MAX_ZOOM = 16;

export function Map3D(props: Map3DProps) {
  const container = useRef<HTMLDivElement>(null);
  const mapRef = useRef<GLMap | null>(null);
  const libRef = useRef<MapLibreModule | null>(null);
  const addressMarker = useRef<Marker | null>(null);
  const latest = useRef(props);
  latest.current = props;
  const [ready, setReady] = useState(false);
  const loaded = useRef(false);
  const styleReady = useRef(false);
  const [error, setError] = useState("");
  const initialFit = useRef(false);
  const handledTarget = useRef(props.camera ? props.target : null);
  const basemapKey = useRef<BasemapId | null>(null);
  const pendingCaptures = useRef(new Set<() => void>());
  const flat = props.flat ?? false;

  const fitOverview = () => {
    const map = mapRef.current;
    const { extent, target } = latest.current;
    if (!map || !loaded.current) return;
    const bounds = geometryBounds(target?.geometry ?? null) ?? (extent ? [[extent.west, extent.south], [extent.east, extent.north]] as [[number, number], [number, number]] : null);
    if (bounds) map.fitBounds(bounds, { padding: 60, maxZoom: MAX_ZOOM, duration: 0 });
  };
  useImperativeHandle(props.ref, () => ({
    zoomIn: () => mapRef.current?.zoomIn(),
    zoomOut: () => mapRef.current?.zoomOut(),
    center: fitOverview,
    showAddress: ({ lat, lon, label }) => {
      const map = mapRef.current;
      const lib = libRef.current;
      if (!map || !lib) return;
      addressMarker.current?.remove();
      addressMarker.current = new lib.Marker({ color: "#2563eb" })
        .setLngLat([lon, lat])
        .setPopup(new lib.Popup({ offset: 24 }).setHTML(`<strong>${escapeHtml(label)}</strong>`))
        .addTo(map);
      map.jumpTo({ center: [lon, lat], zoom: Math.max(map.getZoom(), 15) });
    },
    capture: async () => {
      const map = mapRef.current;
      if (!map || !loaded.current) throw new Error("El mapa debe terminar de cargar antes de capturar.");
      return new Promise<HTMLCanvasElement>((resolve, reject) => {
        const finish = () => { clearTimeout(timer); map.off("render", captureFrame); pendingCaptures.current.delete(cancel); };
        const cancel = () => { finish(); reject(new Error("Se canceló la captura al cerrar el mapa.")); };
        const captureFrame = () => {
          if (map.isMoving() || !map.areTilesLoaded()) return;
          try {
            const source = map.getCanvas();
            if (!source.width || !source.height) throw new Error("El mapa no tiene un tamaño válido.");
            const canvas = document.createElement("canvas");
            const ratio = source.width / Math.max(1, container.current?.clientWidth ?? source.width);
            const font = Math.max(10, Math.round(11 * ratio));
            const ctx = canvas.getContext("2d");
            if (!ctx) throw new Error("No se pudo crear la imagen del mapa.");
            canvas.width = source.width;
            ctx.font = `${font}px sans-serif`;
            const lines: string[] = []; let line = "";
            for (const word of MAP_ATTRIBUTION_TEXT.split(/\s+/)) {
              if (line && ctx.measureText(`${line} ${word}`).width > canvas.width - 16) { lines.push(line); line = word; }
              else line = line ? `${line} ${word}` : word;
            }
            if (line) lines.push(line);
            canvas.height = source.height + (lines.length + 1) * (font + 4);
            ctx.fillStyle = "#fff"; ctx.fillRect(0, 0, canvas.width, canvas.height);
            ctx.drawImage(source, 0, 0);
            ctx.font = `${font}px sans-serif`; ctx.fillStyle = "#334155";
            lines.forEach((text, index) => ctx.fillText(text, 8, source.height + (index + 1) * (font + 4)));
            finish(); resolve(canvas);
          } catch (cause) { finish(); reject(cause); }
        };
        const timer = window.setTimeout(() => { finish(); reject(new Error("El mapa no terminó de cargar las teselas para la captura.")); }, 10000);
        pendingCaptures.current.add(cancel);
        map.on("render", captureFrame);
        map.triggerRepaint();
      });
    },
  }));

  useEffect(() => {
    let disposed = false;
    let observer: ResizeObserver | undefined;
    let localMap: GLMap | undefined;
    const publishCamera = () => {
      if (disposed || !localMap) return;
      const center = localMap.getCenter();
      // Leaflet-era cameras use 256px tiles; MapLibre's camera uses a 512px world at zoom 0.
      latest.current.onCameraChange({ longitude: center.lng, latitude: center.lat, zoom: localMap.getZoom() + 1 });
      latest.current.onBearingChange(localMap.getBearing());
      latest.current.onPitchChange?.(localMap.getPitch());
    };
    void loadMapLibre().then((lib) => {
      if (disposed || !container.current) return;
      libRef.current = lib;
      const p = latest.current;
      const isFlat = p.flat ?? false;
      localMap = new lib.Map({
        container: container.current,
        center: p.camera ? [p.camera.longitude, p.camera.latitude] : [-60.97, -16.39],
        zoom: (p.camera?.zoom ?? 14) - 1,
        pitch: isFlat ? 0 : p.pitch ?? 60,
        bearing: isFlat ? 0 : p.bearing,
        minPitch: isFlat ? 0 : 35,
        maxPitch: isFlat ? 0 : 65,
        minZoom: 0,
        maxZoom: MAX_ZOOM,
        dragRotate: !isFlat,
        touchPitch: !isFlat,
        canvasContextAttributes: { preserveDrawingBuffer: true },
        style: basemapStyle(p.basemap),
        attributionControl: { compact: false, customAttribution: MAP_ATTRIBUTION },
      });
      mapRef.current = localMap;
      basemapKey.current = p.basemap;
      const sync = () => {
        if (disposed || !localMap) return;
        styleReady.current = true;
        const current = latest.current;
        syncMap3dLayers(localMap, current.layers, current.data, current.palette, current.selected);
      };
      localMap.on("load", () => {
        if (disposed) return;
        loaded.current = true; sync(); setReady(true);
      });
      localMap.on("style.load", sync);
      localMap.on("moveend", publishCamera);
      localMap.on("pitch", () => {
        if (!localMap || disposed) return;
        latest.current.onPitchChange?.(localMap.getPitch());
      });
      localMap.on("click", (event: MapMouseEvent) => {
        if (!localMap || !loaded.current) return;
        const current = latest.current;
        const ids = current.layers.flatMap((layer) => ["fill", "line", "points"].map((part) => `${layer.id}-${part}`)).filter((id) => localMap!.getLayer(id));
        const hit = ids.length ? localMap.queryRenderedFeatures(event.point, { layers: ids })[0] : undefined;
        const layer = current.layers.find((item) => item.id === hit?.source);
        const feature = layer && current.data[layer.id]?.features.find((item) => item.id === hit?.id);
        if (feature && layer) current.onSelect(feature as Feature, layer);
        else current.onClear();
      });
      localMap.on("error", (event: ErrorEvent & { sourceId?: string }) => {
        if (disposed || !localMap) return;
        console.warn("MapLibre resource error", event.sourceId, event.error);
        if (!loaded.current && !localMap.isStyleLoaded() && latest.current.basemap !== "none") {
          // Without the base map style the SIG layers would never draw: keep them on a blank background.
          localMap.setStyle(basemapStyle("none"));
          setError("No se pudo cargar el mapa base. Las capas del sistema siguen visibles sobre un fondo liso.");
        } else setError("No se pudo cargar parte del mapa. Revisá la conexión.");
      });
      localMap.getCanvas().addEventListener("webglcontextlost", (event) => {
        event.preventDefault();
        if (!disposed) { loaded.current = false; setError("Se perdió el contexto WebGL. Recargá la página para volver a ver el mapa."); }
      });
      if (typeof ResizeObserver !== "undefined") {
        observer = new ResizeObserver(() => localMap?.resize());
        observer.observe(container.current);
      }
    }).catch(() => { if (!disposed) setError("No se pudo iniciar el mapa. Tu navegador necesita WebGL."); });
    return () => {
      publishCamera(); disposed = true; loaded.current = false;
      for (const cancel of [...pendingCaptures.current]) cancel();
      addressMarker.current?.remove(); addressMarker.current = null;
      observer?.disconnect(); localMap?.remove(); mapRef.current = null;
    };
  }, []);

  useEffect(() => {
    const map = mapRef.current;
    if (!ready || !map) return;
    if (flat) {
      map.setMinPitch(0); map.setPitch(0); map.setMaxPitch(0); map.setBearing(0);
      map.dragRotate.disable(); map.touchPitch.disable();
    } else {
      map.setMaxPitch(65); map.setMinPitch(35); map.setPitch(latest.current.pitch ?? 60);
      map.dragRotate.enable(); map.touchPitch.enable();
    }
  }, [flat, ready]);
  useEffect(() => {
    const map = mapRef.current;
    if (!ready || !map || flat) return;
    // Camera notifications are observations, not new rotation commands.
    const delta = ((map.getBearing() - props.bearing + 540) % 360) - 180;
    if (Math.abs(delta) > 1e-7) map.setBearing(props.bearing);
  }, [props.bearing, ready, flat]);
  useEffect(() => {
    const map = mapRef.current;
    if (!ready || !map || flat || props.pitch == null) return;
    if (Math.abs(map.getPitch() - props.pitch) > 0.5) {
      map.setPitch(props.pitch);
    }
  }, [props.pitch, ready, flat]);
  useEffect(() => {
    const map = mapRef.current;
    if (!ready || !map) return;
    if (basemapKey.current !== props.basemap) { styleReady.current = false; basemapKey.current = props.basemap; setError(""); map.setStyle(basemapStyle(props.basemap)); }
    else if (styleReady.current) syncMap3dLayers(map, props.layers, props.data, props.palette, props.selected);
  }, [ready, props.basemap, props.layers, props.data, props.palette, props.selected]);
  useEffect(() => {
    if (!ready || !mapRef.current) return;
    const bounds = geometryBounds(props.target?.geometry ?? null);
    if (bounds && handledTarget.current !== props.target) {
      handledTarget.current = props.target;
      mapRef.current.fitBounds(bounds, { padding: 60, maxZoom: MAX_ZOOM, duration: 0 });
    }
    else if (!props.camera && props.extent && !initialFit.current) { initialFit.current = true; fitOverview(); }
  }, [ready, props.target, props.extent]);

  return <>
    <div ref={container} aria-label={flat ? "Mapa 2D interactivo" : "Mapa 3D interactivo"} className="h-full w-full" />
    {!ready && !error && <p role="status" className="absolute bottom-10 left-3 z-10 rounded bg-white p-2 text-xs">{flat ? "Cargando mapa…" : "Cargando mapa 3D…"}</p>}
    {error && <div role="alert" className="absolute bottom-10 left-3 right-3 z-10 rounded border border-amber-300 bg-amber-50 p-3 text-xs text-amber-950">
      {error}
      {!flat && <button type="button" onClick={props.onFallback} className="ml-2 cursor-pointer underline">Volver a vista 2D</button>}
    </div>}
  </>;
}
