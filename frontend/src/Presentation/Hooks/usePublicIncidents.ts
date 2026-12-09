import { useEffect, useState } from "react";
import type { Map as GLMap } from "maplibre-gl";
import { getIncidentesPublicos, type Bbox, type IncidentePublico } from "@/Application/Services/alertaPublic";

/** Wait after the map stops moving before asking the visible area again. */
export const PUBLIC_REFRESH_DEBOUNCE_MS = 350;

export function boundsOf(map: GLMap): Bbox {
  const b = map.getBounds();
  return [b.getWest(), b.getSouth(), b.getEast(), b.getNorth()];
}

/** Validated and derived incidents of the visible area (D24), refetched on `moveend` with a debounce. */
export function usePublicIncidents(map: GLMap | null, categoria: string | null) {
  const [items, setItems] = useState<IncidentePublico[]>([]);
  const [status, setStatus] = useState<"idle" | "loading" | "done" | "error">("idle");
  const [error, setError] = useState("");

  useEffect(() => {
    if (!map) return;
    let controller: AbortController | null = null;
    let timer: number | undefined;
    const load = () => {
      controller?.abort();
      const current = new AbortController();
      controller = current;
      setStatus("loading");
      getIncidentesPublicos(boundsOf(map), categoria, current.signal)
        .then((result) => { if (!current.signal.aborted) { setItems(result); setStatus("done"); } })
        .catch((cause) => {
          if (current.signal.aborted || cause?.name === "AbortError") return;
          setError(cause instanceof Error ? cause.message : "No pudimos cargar los incidentes.");
          setStatus("error");
        });
    };
    const onMoveEnd = () => {
      window.clearTimeout(timer);
      timer = window.setTimeout(load, PUBLIC_REFRESH_DEBOUNCE_MS);
    };
    load();
    map.on("moveend", onMoveEnd);
    return () => {
      map.off("moveend", onMoveEnd);
      window.clearTimeout(timer);
      controller?.abort();
    };
  }, [map, categoria]);

  return { items, status, error };
}
