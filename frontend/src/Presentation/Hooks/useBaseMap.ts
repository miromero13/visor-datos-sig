import { useEffect, useRef, useState, type RefObject } from "react";
import type { Map as GLMap } from "maplibre-gl";
import { MAP_ATTRIBUTION, basemapStyle, loadMapLibre, mapStyleUrl } from "@/Infrastructure/Maps/mapServer";
import type { MapLibreModule } from "@/Infrastructure/Maps/overlays";

export interface BaseMapOptions {
  /** [longitude, latitude] */
  center: [number, number];
  /** MapLibre zoom (512 px tiles: Leaflet zoom - 1). */
  zoom: number;
  maxZoom?: number;
  onClick?: (point: { lat: number; lon: number }) => void;
}
export interface BaseMapState { map: GLMap | null; lib: MapLibreModule | null; error: string }

/** Operation map on the map server's bright style, with zoom controls and the mandatory attribution. */
export function useBaseMap(containerRef: RefObject<HTMLDivElement | null>, options: BaseMapOptions): BaseMapState {
  const latest = useRef(options);
  latest.current = options;
  const [state, setState] = useState<BaseMapState>({ map: null, lib: null, error: "" });

  useEffect(() => {
    let disposed = false;
    let observer: ResizeObserver | undefined;
    let map: GLMap | undefined;
    loadMapLibre()
      .then((lib) => {
        const container = containerRef.current;
        if (disposed || !container) return;
        const { center, zoom, maxZoom = 18 } = latest.current;
        map = new lib.Map({ container, style: mapStyleUrl("bright"), center, zoom, maxZoom, attributionControl: { compact: false, customAttribution: MAP_ATTRIBUTION } });
        const localMap = map;
        localMap.addControl(new lib.NavigationControl({ showCompass: false }), "top-left");
        localMap.on("click", (event) => latest.current.onClick?.({ lat: event.lngLat.lat, lon: event.lngLat.lng }));
        localMap.on("load", () => { if (!disposed) setState((previous) => ({ ...previous, map: localMap, lib })); });
        localMap.on("error", (event: { error?: unknown }) => {
          if (disposed) return;
          console.warn("MapLibre resource error", event.error);
          // Without the style the overlays never draw; keep the operation usable on a blank background.
          if (!localMap.isStyleLoaded()) {
            localMap.setStyle(basemapStyle("none"));
            setState((previous) => ({ ...previous, error: "No se pudo cargar el mapa base. Se muestran solo los datos operativos." }));
          }
        });
        if (typeof ResizeObserver !== "undefined") {
          observer = new ResizeObserver(() => localMap.resize());
          observer.observe(container);
        }
      })
      .catch(() => { if (!disposed) setState((previous) => ({ ...previous, error: "No se pudo iniciar el mapa. Tu navegador necesita WebGL." })); });
    return () => {
      disposed = true;
      observer?.disconnect();
      map?.remove();
    };
  }, [containerRef]);

  return state;
}
