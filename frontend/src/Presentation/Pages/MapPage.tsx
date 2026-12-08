import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { useSearchParams } from "react-router-dom";
import { Camera, Compass, Crosshair, Maximize, Printer, Plus, Minus, ChevronDown, MapPin, ExternalLink, X } from "lucide-react";
import { Skeleton } from "@/Presentation/Components/ui/skeleton";
import { InfoTooltip } from "@/Presentation/Components/ui/info-tooltip";
import { AddressSearch } from "@/Presentation/Components/AddressSearch";
import { AuthenticatedLayout } from "@/Presentation/Layouts/AuthenticatedLayout";
import { getLayerExtent, getLayerFeatures, getAllFixedCodeFeatures, getLayerDetail, getLayers, searchLayer, type Extent, type Feature, type FeatureCollection, type Layer, type LayerId, type SearchResult } from "@/Application/Services/layers";
import type { BasemapId } from "@/Infrastructure/Maps/mapServer";
import { Map3D, type Map3DHandle } from "./Map3D";
import { geometryBounds, type MapCamera, type MapCollections } from "./map3dStyle";

const colors: Record<LayerId, string> = { CodigosFijos: "#e11d48", Lotes: "#0ea5e9", Manzanas: "#7c3aed", Vias: "#f59e0b" };
const fixedStates = [
  { value: 1, label: "Normal", color: "#16a34a" },
  { value: 2, label: "Para corte", color: "#f97316" },
  { value: 3, label: "Cortado", color: "#dc2626" },
  { value: 4, label: "Baja parcial", color: "#8b5cf6" },
  { value: 5, label: "Baja total", color: "#6b7280" },
];
const defaultPalette: Record<string, string> = {
  ...colors,
  ...Object.fromEntries(fixedStates.map((state) => [`state-${state.value}`, state.color])),
  "state-unknown": "#64748b",
};
const paletteStorageKey = "sig.map-colors.v1";
const fixedStateColor = (value: unknown, palette: Record<string, string>) =>
  palette[fixedStates.some((state) => Number(value) === state.value) ? `state-${Number(value)}` : "state-unknown"];
function loadPalette(): Record<string, string> {
  try {
    const saved: unknown = JSON.parse(localStorage.getItem(paletteStorageKey) ?? "null");
    if (!saved || typeof saved !== "object" || Array.isArray(saved)) return { ...defaultPalette };
    return Object.fromEntries(Object.entries(defaultPalette).map(([key, fallback]) => {
      const value = (saved as Record<string, unknown>)[key];
      return [key, typeof value === "string" && /^#[0-9a-f]{6}$/i.test(value) ? value : fallback];
    }));
  } catch {
    return { ...defaultPalette };
  }
}
/* Base maps come only from the self-hosted map server (bright for operation, dark for the fair mode). */
const basemapOptions: Array<{ id: BasemapId; label: string }> = [
  { id: "none", label: "Sin mapa base" },
  { id: "bright", label: "Claro · operación" },
  { id: "dark", label: "Oscuro · Modo feria" },
];
const allowedLayerIds = new Set<LayerId>(["CodigosFijos", "Lotes", "Manzanas", "Vias"]);
const layerMenuOrder: LayerId[] = ["Vias", "Manzanas", "Lotes", "CodigosFijos"];
const layerRenderOrder: LayerId[] = ["Vias", "Manzanas", "Lotes", "CodigosFijos"];

const ui = {
  alert: "mb-3.5 rounded-lg border border-red-200 bg-red-50 px-3.5 py-2.5 text-[13px] text-red-800",
  section: "mb-4 min-w-0 pb-4",
  heading: "m-0 text-sm font-bold",
  label: "mb-1.5 mt-2.5 block text-xs font-semibold text-slate-600",
  muted: "text-xs leading-relaxed text-slate-500",
  select: "block h-11 w-full cursor-pointer appearance-none rounded-lg border border-slate-300 bg-white px-3 pr-10 text-sm font-medium text-slate-800 outline-none transition focus:border-blue-600 focus:ring-2 focus:ring-blue-600/20 disabled:cursor-not-allowed disabled:bg-slate-100 disabled:text-slate-500 [&>option]:cursor-pointer",
  filterError: "text-xs text-red-800",
  toolbarButton: "grid size-[30px] cursor-pointer place-items-center border-0 border-b border-slate-200 bg-white text-slate-700 last:border-b-0 hover:bg-slate-50 focus-visible:relative focus-visible:z-10 focus-visible:outline-3 focus-visible:outline-offset-2 focus-visible:outline-blue-200 disabled:cursor-not-allowed disabled:text-slate-400",
  slider: "h-1.5 w-full cursor-pointer accent-blue-600",
  legendRow: "my-2 flex items-center gap-2 text-xs text-slate-600",
};

export function MapPage() {
  const [palette, setPalette] = useState(loadPalette);
  const [paletteStorageError, setPaletteStorageError] = useState(false);
  const changeColor = (key: string, color: string) => {
    const next = { ...palette, [key]: color };
    setPalette(next);
    try {
      localStorage.setItem(paletteStorageKey, JSON.stringify(next));
      setPaletteStorageError(false);
    } catch {
      setPaletteStorageError(true);
    }
  };
  const colorPicker = (key: string, label: string) => (
    <input
      type="color"
      value={palette[key]}
      aria-label={`Color de ${label}`}
      title={`Cambiar color de ${label}`}
      className="h-8 w-10 shrink-0 cursor-pointer rounded border border-slate-300 bg-white p-0.5"
      onChange={(event) => changeColor(key, event.target.value)}
    />
  );
  const [searchParams] = useSearchParams();
  const requestedLayer = searchParams.get("layer");
  const requestedId = searchParams.get("id");
  const selectedRouteLayer = requestedLayer && allowedLayerIds.has(requestedLayer as LayerId) ? (requestedLayer as LayerId) : null;
  const selectedRouteId = requestedId && /^\d+$/.test(requestedId) && Number.isSafeInteger(Number(requestedId)) ? Number(requestedId) : null;
  const [basemapId, setBasemapId] = useState<BasemapId>("none");
  const [sidebarTab, setSidebarTab] = useState("search");
  const sidebarTabs = [
    { id: "search", label: "Buscar" },
    { id: "layers", label: "Capas" },
    { id: "legend", label: "Leyenda" },
  ];
  const workspaceRef = useRef<HTMLDivElement>(null);
  const [fullscreen, setFullscreen] = useState(false);
  const [exportError, setExportError] = useState("");
  const [layers, setLayers] = useState<Layer[]>([]);
  const [visible, setVisible] = useState<Set<LayerId>>(new Set());
  const [data, setData] = useState<Partial<Record<LayerId, FeatureCollection>>>({});
  const [fixedData, setFixedData] = useState<FeatureCollection | null>(null);
  const [fixedPages, setFixedPages] = useState<Feature[][]>([]);
  const [fixedDownloaded, setFixedDownloaded] = useState(0);
  const [fixedAttempt, setFixedAttempt] = useState(0);
  const fixedGeneration = useRef(0);

  const [fixedEstado, setFixedEstado] = useState("");
  const [fixedNombreInput, setFixedNombreInput] = useState("");
  const [fixedNombre, setFixedNombre] = useState("");
  const [fixedLoading, setFixedLoading] = useState(false);
  const [fixedError, setFixedError] = useState("");
  const autoSelectOnSingleMatchRef = useRef(false);
  const [selected, setSelected] = useState<{ layer: Layer; feature: Feature } | null>(null);
  const [detail, setDetail] = useState<{ layerId: LayerId; featureId: number; feature: Feature } | null>(null);
  const [detailLoading, setDetailLoading] = useState(false);
  const [detailError, setDetailError] = useState("");
  const [detailAttempt, setDetailAttempt] = useState(0);
  const [extent, setExtent] = useState<Extent | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState("");
  const [target, setTarget] = useState<SearchResult | null>(null);

  const [viewMode, setViewMode] = useState<"2D" | "3D">("2D");
  const viewModeRef = useRef(viewMode);
  viewModeRef.current = viewMode;
  const [bearing, setBearing] = useState<number>(0);
  const [pitch, setPitch] = useState<number>(60);
  const [camera, setCamera] = useState<MapCamera | null>(null);
  const mapRef = useRef<Map3DHandle | null>(null);

  const switchView = (mode: "2D" | "3D") => {
    setViewMode(mode);
  };

  const mapCollections: MapCollections = useMemo(
    () => ({
      ...data,
      CodigosFijos: (fixedData ?? {
        type: "FeatureCollection",
        features: fixedPages.flatMap((p) => p),
      }) as unknown as GeoJSON.FeatureCollection,
    }) as MapCollections,
    [data, fixedData, fixedPages],
  );
  useEffect(() => {
    let cancelled = false;
    getLayers()
      .then(async (items) => {
        if (cancelled) return;
        setLayers(items);
        setVisible(new Set());
        if (items.length) {
          const results = await Promise.allSettled(items.map((item) => getLayerExtent(item.id)));
          // A stable reference keeps layer visibility and remote features from changing the overview.
          const overviewExtent = (["Lotes", "Manzanas", "CodigosFijos", "Vias"] as LayerId[]).flatMap((id) => {
            const result = results[items.findIndex((item) => item.id === id)];
            if (result?.status !== "fulfilled") return [];
            const value = result.value;
            return [value.west, value.south, value.east, value.north].every(Number.isFinite)
              && value.west <= value.east && value.south <= value.north ? [value] : [];
          })[0];
          if (!cancelled) {
            if (overviewExtent) {
              setExtent(overviewExtent);
            } else {
              const failure = results.find((result) => result.status === "rejected");
              setError(failure?.status === "rejected" && failure.reason instanceof Error ? failure.reason.message : "No se pudo obtener la extensión.");
            }
          }
        }
      })
      .catch((e) => {
        if (!cancelled) setError(e instanceof Error ? e.message : "No se pudieron cargar las capas.");
      })
      .finally(() => {
        if (!cancelled) setLoading(false);
      });
    return () => {
      cancelled = true;
    };
  }, []);
  useEffect(() => {
    const missing = [...visible].filter((id) => id !== "CodigosFijos" && !data[id]);
    if (!missing.length) return;
    let cancelled = false;
    Promise.all(missing.map(async (id) => [id, await getLayerFeatures(id, {}, { minimal: true })] as const))
      .then((results) => {
        if (!cancelled) setData((previous) => ({ ...previous, ...Object.fromEntries(results) }));
      })
      .catch((e) => {
        if (!cancelled) setError(e.message);
      });
    return () => {
      cancelled = true;
    };
  }, [visible, data]);
  useEffect(() => {
    const timer = window.setTimeout(() => setFixedNombre(fixedNombreInput.trim()), 300);
    return () => window.clearTimeout(timer);
  }, [fixedNombreInput]);
  useEffect(() => {
    if (!visible.has("CodigosFijos")) return;
    let cancelled = false;
    const controller = new AbortController();
    const generation = ++fixedGeneration.current;
    const stale = () => cancelled || generation !== fixedGeneration.current || controller.signal.aborted;
    setFixedPages([]); setFixedDownloaded(0);
    setFixedLoading(true); setFixedError(""); setFixedData(null);
    if (selected?.layer.id === "CodigosFijos") { setSelected(null); setTarget(null); }
    // Each validated page goes straight to the WebGL source; MapLibre draws it off the main thread.
    getAllFixedCodeFeatures({ estado: fixedEstado ? Number(fixedEstado) : undefined, nombre: fixedNombre }, controller.signal, { minimal: true, pageSize: 5000, onPage: (page, cumulativeCount) => {
      if (stale()) return;
      setFixedPages((previous) => [...previous, page.features]); setFixedDownloaded(cumulativeCount);
      setFixedData((prev) => ({
        ...prev,
        type: "FeatureCollection",
        features: [...(prev?.features ?? []), ...page.features],
        limit: 5000,
        numberReturned: cumulativeCount,
      } as FeatureCollection));
    } })
      .then((result) => {
        if (!cancelled && generation === fixedGeneration.current) {
          setFixedData(result);
          if (autoSelectOnSingleMatchRef.current && result.features.length === 1) {
            autoSelectOnSingleMatchRef.current = false;
            const singleFeature = result.features[0];
            const fixedLayer = layers.find((candidate) => candidate.id === "CodigosFijos");
            if (fixedLayer) {
              setSelected({ layer: fixedLayer, feature: singleFeature });
              setTarget({ ...singleFeature, layer: "CodigosFijos" });
            }
          }
        }
      })
      .catch((e) => { if (!cancelled && e?.name !== "AbortError") setFixedError(e instanceof Error ? e.message : "No se pudieron cargar los códigos fijos."); })
      .finally(() => { if (!cancelled && generation === fixedGeneration.current) setFixedLoading(false); });
    return () => { cancelled = true; controller.abort(); };
  }, [fixedEstado, fixedNombre, fixedAttempt, visible.has("CodigosFijos"), layers]);
  useEffect(() => {
    if (!selectedRouteLayer || selectedRouteId === null) return;
    let cancelled = false;
    setError("");
    setTarget(null);
    setSelected(null);
    const idField: Record<LayerId, string> = { CodigosFijos: "IdCodigo", Lotes: "IdLote", Manzanas: "IdManzana", Vias: "IdVia" };
    searchLayer(selectedRouteLayer, "", { [idField[selectedRouteLayer]]: String(selectedRouteId) }, 1)
      .then((result) => {
        if (cancelled) return;
        const item = result.data.items.find((candidate) => candidate.id === selectedRouteId);
        if (!item) {
          setError("No se encontró la entidad solicitada en esta capa.");
          return;
        }
        const layer = layers.find((candidate) => candidate.id === selectedRouteLayer);
        if (layer) {
          setTarget(item);
          setSelected({ layer, feature: item as Feature });
        }
      })
      .catch((e) => {
        if (!cancelled) setError(e instanceof Error ? e.message : "No se pudo cargar la entidad.");
      });
    return () => {
      cancelled = true;
    };
  }, [selectedRouteLayer, selectedRouteId, layers]);
  useEffect(() => {
    if (!selected) { setDetail(null); setDetailError(""); setDetailLoading(false); return; }
    const controller = new AbortController();
    setDetail(null); setDetailError(""); setDetailLoading(true);
    getLayerDetail(selected.layer.id, selected.feature.id, controller.signal)
      .then((result) => { if (!controller.signal.aborted) setDetail({ layerId: selected.layer.id, featureId: selected.feature.id, feature: result }); })
      .catch((e) => { if (!controller.signal.aborted) setDetailError(e instanceof Error ? e.message : "No se pudo cargar el detalle."); })
      .finally(() => { if (!controller.signal.aborted) setDetailLoading(false); });
    return () => controller.abort();
  }, [selected?.layer.id, selected?.feature.id, detailAttempt]);
  const retryDetail = () => setDetailAttempt((attempt) => attempt + 1);
  const setLayerVisible = useCallback((id: LayerId, checked: boolean) => {
    setVisible((previous) => {
      const next = new Set(previous);
      checked ? next.add(id) : next.delete(id);
      return next;
    });
  }, []);
  const activeLayers = useMemo(() => layerRenderOrder.flatMap((id) => layers.filter((layer) => layer.id === id && visible.has(id))), [layers, visible]);
  const orderedLayers = useMemo(() => layerMenuOrder.flatMap((id) => layers.filter((layer) => layer.id === id)), [layers]);
  const shownLayers = useMemo(() => orderedLayers.filter((layer) => visible.has(layer.id)), [orderedLayers, visible]);
  useEffect(() => {
    const updateFullscreen = () => setFullscreen(document.fullscreenElement === workspaceRef.current);
    document.addEventListener("fullscreenchange", updateFullscreen);
    return () => document.removeEventListener("fullscreenchange", updateFullscreen);
  }, []);
  const toggleFullscreen = async () => {
    try {
      if (document.fullscreenElement === workspaceRef.current) await document.exitFullscreen();
      else await workspaceRef.current?.requestFullscreen();
    } catch {
      setExportError("No se pudo activar la pantalla completa en este navegador.");
    }
  };
  const captureMap = async () => {
    if (!mapRef.current) throw new Error("No se encontró el mapa para capturar.");
    return await mapRef.current.capture();
  };
  const exportPng = async () => {
    setExportError("");
    try {
      const canvas = await captureMap();
      const link = document.createElement("a");
      link.download = "visor-mapa.png";
      link.href = canvas.toDataURL("image/png");
      link.click();
    } catch {
      setExportError("No se pudo exportar el mapa. Esperá a que termine de cargar y probá de nuevo.");
    }
  };
  const printMap = async () => {
    setExportError("");
    try {
      const canvas = await captureMap();
      // Print only the captured view from an isolated frame, so the page needs no global print styles.
      const frame = document.createElement("iframe");
      frame.setAttribute("aria-hidden", "true");
      frame.setAttribute("tabindex", "-1");
      Object.assign(frame.style, { position: "fixed", right: "0", bottom: "0", width: "0", height: "0", border: "0" });
      document.body.append(frame);
      const frameWindow = frame.contentWindow;
      const frameDocument = frame.contentDocument;
      if (!frameWindow || !frameDocument) { frame.remove(); throw new Error("print frame unavailable"); }
      const style = frameDocument.createElement("style");
      style.textContent = "@page{margin:0}html,body{margin:0}img{display:block;width:100%;height:auto;max-height:100vh;object-fit:contain}";
      const image = frameDocument.createElement("img");
      image.alt = "Vista actual del mapa";
      image.src = canvas.toDataURL("image/png");
      frameDocument.head.append(style);
      frameDocument.body.append(image);
      await image.decode().catch(() => undefined);
      const cleanup = () => frame.remove();
      frameWindow.addEventListener("afterprint", cleanup, { once: true });
      window.setTimeout(cleanup, 60_000);
      frameWindow.focus();
      frameWindow.print();
    } catch {
      setExportError("No se pudo preparar la captura del mapa para imprimir.");
    }
  };
  const selectMap = (feature: Feature, layer: Layer) => {
    setSelected({ layer, feature });
    setTarget(null);
  };
  const clearSelection = useCallback(() => {
    setSelected(null);
    setTarget(null);
  }, []);
  const selectedMapsUrl = useMemo(() => {
    const bounds = geometryBounds(selected?.feature.geometry ?? null);
    if (!bounds) return null;
    // Points keep their exact location; other geometries use their bounds center.
    const lng = (bounds[0][0] + bounds[1][0]) / 2;
    const lat = (bounds[0][1] + bounds[1][1]) / 2;
    return `https://www.google.com/maps/search/?api=1&query=${encodeURIComponent(`${lat},${lng}`)}`;
  }, [selected]);
  const toolbar = [
    { label: "Acercar mapa", icon: <Plus size={18} aria-hidden="true" />, action: () => mapRef.current?.zoomIn() },
    { label: "Alejar mapa", icon: <Minus size={18} aria-hidden="true" />, action: () => mapRef.current?.zoomOut() },
    { label: "Centrar mapa", icon: <Crosshair size={18} aria-hidden="true" />, action: () => mapRef.current?.center() },
    { label: fullscreen ? "Salir de pantalla completa" : "Pantalla completa", icon: <Maximize size={17} aria-hidden="true" />, action: () => void toggleFullscreen() },
    { label: "Imprimir vista actual", icon: <Printer size={17} aria-hidden="true" />, action: () => void printMap() },
    { label: "Exportar vista actual como PNG", icon: <Camera size={17} aria-hidden="true" />, action: () => void exportPng() },
  ];
  return (
    <AuthenticatedLayout activeItem="Visor de mapa">
      <main className="box-border flex h-[calc(100vh-56px)] min-w-0 flex-col overflow-hidden px-3 py-[18px] md:px-6">
        <header className="mb-3.5 flex shrink-0 items-center justify-between gap-4">
          <div className="flex flex-col gap-1">
            <h1 className="text-xl font-bold tracking-tight text-slate-900 sm:text-2xl">Visor de mapa</h1>
            <p className="m-0 text-xs text-slate-500">Explorá las capas geográficas disponibles en el sistema.</p>
          </div>
          <div className="shrink-0">
            <span className="hidden rounded-full border border-slate-200 bg-white px-3 py-1.5 text-xs text-slate-600 md:inline-block">Sistema de coordenadas · WGS 84</span>
          </div>
        </header>
        {error && (
          <div className={ui.alert} role="alert">
            {error}
          </div>
        )}
        {exportError && (
          <div className={ui.alert} role="alert">
            {exportError}
          </div>
        )}
        <div className="flex min-h-0 flex-1 flex-col overflow-hidden rounded-xl border border-slate-200 bg-white shadow-[0_8px_24px_#0f172a0a] md:grid md:grid-cols-[minmax(0,1fr)_320px] xl:grid-cols-[minmax(0,1fr)_minmax(320px,360px)] [&:fullscreen]:h-screen [&:fullscreen]:w-screen [&:fullscreen]:rounded-none [&:fullscreen]:border-0" ref={workspaceRef}>
          <section className="relative min-h-[58vh] flex-1 bg-white md:min-h-[560px]" aria-label="Mapa interactivo">
            <Map3D
              ref={mapRef}
              flat={viewMode === "2D"}
              camera={camera}
              bearing={viewMode === "2D" ? 0 : bearing}
              pitch={pitch}
              basemap={basemapId}
              layers={shownLayers}
              data={mapCollections}
              palette={palette}
              selected={selected}
              target={target}
              extent={extent}
              onSelect={selectMap}
              onClear={clearSelection}
              onCameraChange={setCamera}
              onBearingChange={(value) => { if (viewModeRef.current === "3D") setBearing(value); }}
              onPitchChange={(value) => { if (viewModeRef.current === "3D") setPitch(value); }}
              onFallback={() => switchView("2D")}
            />
            <div className="absolute left-3 top-3 z-10 flex flex-col overflow-hidden rounded-md border border-slate-300 bg-white shadow-sm" role="toolbar" aria-label="Herramientas del mapa">
              {toolbar.map((tool) => (
                <button key={tool.label} type="button" aria-label={tool.label} title={tool.label} className={ui.toolbarButton} onClick={tool.action}>
                  {tool.icon}
                </button>
              ))}
            </div>
            {viewMode === "3D" && (
              <div
                className="absolute left-16 top-3 z-10 flex items-center gap-2 rounded-lg border border-slate-200/90 bg-white/95 px-2.5 py-1.5 text-xs font-medium text-slate-700 shadow-xs backdrop-blur-xs"
                role="status"
                aria-label="Orientación e inclinación de la vista 3D"
              >
                <button
                  type="button"
                  title="Hacé clic para orientar al norte"
                  aria-label="Orientar vista al norte"
                  onClick={() => setBearing(0)}
                  className="flex cursor-pointer items-center gap-1.5 font-semibold text-slate-800 transition hover:text-blue-600"
                >
                  <Compass
                    size={15}
                    className="text-blue-600 transition-transform duration-200"
                    style={{ transform: `rotate(${-bearing}deg)` }}
                    aria-hidden="true"
                  />
                  <span className="font-mono">{Math.round(bearing)}° N</span>
                </button>
                <span className="text-slate-300" aria-hidden="true">·</span>
                <span className="font-mono text-[11px] text-slate-500">{Math.round(pitch)}° incl.</span>
              </div>
            )}
            {!loading && activeLayers.length > 0 && activeLayers.every((layer) => (layer.id === "CodigosFijos" ? fixedData : data[layer.id])?.features.length === 0) && <div className="absolute left-1/2 top-4 z-10 -translate-x-1/2 rounded-md bg-white px-3 py-2 text-xs shadow">No hay elementos geográficos para mostrar.</div>}
            {selected && (
              <aside className="absolute right-3 top-3 z-20 flex max-h-[calc(100%-24px)] w-[320px] max-w-[calc(100%-24px)] flex-col overflow-hidden rounded-xl border border-slate-200 bg-white text-slate-800 shadow-lg shadow-slate-900/10 sm:right-4 sm:top-4" aria-label="Atributos del elemento seleccionado">
                <div className="flex shrink-0 items-start justify-between gap-3 border-b border-slate-100 px-4 py-3">
                  <div className="flex min-w-0 items-start gap-2.5">
                    <MapPin size={18} className="mt-0.5 shrink-0 text-slate-500" aria-hidden="true" />
                    <div className="min-w-0">
                      <h2 className="m-0 text-sm font-semibold">Detalle del elemento</h2>
                      <p className="mt-1 mb-0 text-xs text-slate-600">{selected.layer.label}</p>
                    </div>
                  </div>
                  <button
                    type="button"
                    className="flex h-9 w-9 shrink-0 cursor-pointer items-center justify-center rounded-lg border-0 bg-transparent text-slate-500 hover:bg-slate-100 hover:text-slate-800 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-blue-600"
                    aria-label="Cerrar detalle del elemento"
                    onClick={clearSelection}
                  >
                    <X size={18} aria-hidden="true" />
                  </button>
                </div>
                <div className="min-h-0 flex-1 overflow-y-auto overscroll-contain px-4 py-2">
                  {detailLoading && (
                    <div role="status" aria-label="Cargando detalle del elemento" className="space-y-3 py-3">
                      <div className="space-y-2">
                        <Skeleton className="h-3 w-20" />
                        <Skeleton className="h-4 w-40" />
                      </div>
                      <div className="space-y-2">
                        <Skeleton className="h-3 w-16" />
                        <Skeleton className="h-4 w-32" />
                      </div>
                      <div className="space-y-2">
                        <Skeleton className="h-3 w-24" />
                        <Skeleton className="h-4 w-48" />
                      </div>
                    </div>
                  )}
                  {detailError && <div role="alert" className="py-3 text-xs text-red-700">{detailError} <button type="button" onClick={retryDetail} className="underline">Reintentar</button></div>}
                  <dl className="m-0">
                    {Object.entries(detail?.layerId === selected.layer.id && detail.featureId === selected.feature.id ? detail.feature.properties : {}).map(([key, value]) => (
                      <div key={key} className="grid grid-cols-[minmax(0,1fr)_minmax(0,1.3fr)] items-start gap-3 py-2">
                        <dt className="text-xs leading-5 break-words text-slate-600">{key.replace(/_/g, " ").replace(/([a-z])([A-Z])/g, "$1 $2")}</dt>
                        <dd className="m-0 text-right text-xs font-medium leading-5 [overflow-wrap:anywhere]">{value == null || value === "" ? "—" : String(value)}</dd>
                      </div>
                    ))}
                  </dl>
                </div>
                <div className="shrink-0 border-t border-slate-100 bg-slate-50/60 px-4 py-3">
                  {selectedMapsUrl ? (
                    <a
                      href={selectedMapsUrl}
                      target="_blank"
                      rel="noopener noreferrer"
                      className="flex min-h-10 items-center justify-center gap-2 rounded-lg border border-slate-300 bg-white px-3 text-xs font-semibold text-slate-700 no-underline hover:border-slate-400 hover:bg-slate-50 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-blue-600"
                      aria-label="Abrir ubicación en Google Maps (nueva pestaña)"
                    >
                      Abrir en Google Maps
                      <ExternalLink size={14} aria-hidden="true" />
                    </a>
                  ) : (
                    <p className="m-0 text-xs text-slate-600">Sin ubicación disponible para abrir en Google Maps.</p>
                  )}
                </div>
              </aside>
            )}
          </section>
          <aside className="max-h-[min(68vh,620px)] min-w-0 overflow-y-auto border-t border-slate-200 bg-white px-[18px] py-5 md:h-full md:max-h-none md:border-l md:border-t-0" aria-label="Controles del mapa">
            <div role="tablist" aria-label="Secciones del panel" className="mb-4 grid grid-cols-3 gap-1 rounded-lg border border-slate-200/80 bg-slate-100/90 p-1">
              {sidebarTabs.map((tab, index) => (
                <button
                  key={tab.id}
                  id={`map-tab-${tab.id}`}
                  type="button"
                  role="tab"
                  aria-selected={sidebarTab === tab.id}
                  aria-controls={`map-panel-${tab.id}`}
                  tabIndex={sidebarTab === tab.id ? 0 : -1}
                  className={`flex h-8.5 cursor-pointer items-center justify-center rounded-md px-3 text-xs font-medium transition-all focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-slate-900 ${
                    sidebarTab === tab.id
                      ? "bg-white text-slate-900 shadow-2xs font-semibold"
                      : "text-slate-500 hover:text-slate-900 hover:bg-slate-200/60"
                  }`}
                  onClick={() => setSidebarTab(tab.id)}
                  onKeyDown={(event) => {
                    let next = index;
                    if (event.key === "ArrowRight") next = (index + 1) % sidebarTabs.length;
                    else if (event.key === "ArrowLeft") next = (index + sidebarTabs.length - 1) % sidebarTabs.length;
                    else if (event.key === "Home") next = 0;
                    else if (event.key === "End") next = sidebarTabs.length - 1;
                    else return;
                    event.preventDefault();
                    setSidebarTab(sidebarTabs[next].id);
                    document.getElementById(`map-tab-${sidebarTabs[next].id}`)?.focus();
                  }}
                >
                  {tab.label}
                </button>
              ))}
            </div>
            <div id="map-panel-search" role="tabpanel" aria-labelledby="map-tab-search" hidden={sidebarTab !== "search"}>
              <section className={`${ui.section} border-b border-slate-200`} aria-labelledby="map-address-heading">
                <div className="mb-2 flex items-center gap-1.5">
                  <h2 id="map-address-heading" className={ui.heading}>Buscar dirección</h2>
                  <InfoTooltip text="Buscá calles, barrios y lugares de Santa Cruz en el servidor de mapas propio." />
                </div>
                <AddressSearch onSelect={(address) => mapRef.current?.showAddress(address)} />
              </section>
              <section className={ui.section} aria-labelledby="map-search-heading">
                <div className="mb-2 flex items-center gap-1.5">
                  <h2 id="map-search-heading" className={ui.heading}>Buscar código fijo</h2>
                  <InfoTooltip text="Filtrá puntos de suministro por estado operativo, código fijo o nombre del titular." />
                </div>
                <label className={ui.label} htmlFor="fixed-state">Estado</label>
                <span className="relative block">
                  <select
                    id="fixed-state"
                    className={ui.select}
                    value={fixedEstado}
                    onChange={(event) => {
                      setFixedEstado(event.target.value);
                      if (event.target.value && !visible.has("CodigosFijos")) {
                        setLayerVisible("CodigosFijos", true);
                      }
                    }}
                  >
                    <option value="">Todos los estados</option>

                    {fixedStates.map((state) => (
                      <option key={state.value} value={state.value}>
                        {state.label}
                      </option>
                    ))}
                  </select>

                  <ChevronDown className="pointer-events-none absolute right-3 top-1/2 -translate-y-1/2 text-slate-500" size={17} aria-hidden="true" />
                </span>
                <label className={ui.label} htmlFor="fixed-owner">Nombre o Código Fijo</label>
                <input
                  id="fixed-owner"
                  className="box-border min-h-[42px] w-full rounded-lg border border-slate-300 bg-white px-2.5 text-sm text-slate-900 placeholder:text-sm focus-visible:border-blue-600 focus-visible:outline-3 focus-visible:outline-offset-2 focus-visible:outline-blue-200 [&::-webkit-search-cancel-button]:cursor-pointer"
                  type="search"
                  value={fixedNombreInput}
                  onChange={(event) => {
                    setFixedNombreInput(event.target.value);
                    autoSelectOnSingleMatchRef.current = false;
                    if (event.target.value.trim() && !visible.has("CodigosFijos")) {
                      setLayerVisible("CodigosFijos", true);
                    }
                  }}
                  onKeyDown={(event) => {
                    if (event.key === "Enter") {
                      event.preventDefault();
                      const trimmed = fixedNombreInput.trim();
                      autoSelectOnSingleMatchRef.current = true;
                      if (trimmed !== fixedNombre) {
                        setFixedNombre(trimmed);
                      } else {
                        const allFeatures = fixedPages.flatMap((page) => page);
                        if (allFeatures.length === 1) {
                          const singleFeature = allFeatures[0];
                          const fixedLayer = layers.find((candidate) => candidate.id === "CodigosFijos");
                          if (fixedLayer) {
                            setSelected({ layer: fixedLayer, feature: singleFeature });
                            setTarget({ ...singleFeature, layer: "CodigosFijos" });
                          }
                        }
                      }
                    }
                  }}
                  placeholder="Buscar nombre o código fijo…"
                />
              </section>
              <section className={ui.section} aria-labelledby="map-results-heading">
                <h2 id="map-results-heading" className={ui.heading}>Resultados</h2>
                <p className={`${ui.muted} mt-1 mb-2.5`}>Seleccioná un resultado para ubicarlo en el mapa.</p>
                {!visible.has("CodigosFijos") ? (
                  <p className={ui.muted} role="status">
                    La capa Códigos fijos está oculta.{" "}
                    <button
                      type="button"
                      onClick={() => setLayerVisible("CodigosFijos", true)}
                      className="cursor-pointer font-semibold text-blue-600 hover:underline"
                    >
                      Activar capa ahora
                    </button>{" "}
                    para buscar y ver resultados en el mapa.
                  </p>
                ) : fixedNombreInput.trim() !== fixedNombre ? (
                  <p className={ui.muted} role="status">
                    Escribí un nombre o código fijo para buscar, o filtrá por estado.
                  </p>
                ) : fixedError && fixedDownloaded === 0 ? (
                  <p className={ui.filterError} role="alert">{fixedError} <button type="button" onClick={() => setFixedAttempt((attempt) => attempt + 1)}>Reintentar</button></p>
                ) : fixedData?.features.length === 0 ? (
                  <p className={ui.muted} role="status">
                    No hay códigos fijos con estos filtros.
                  </p>
                ) : fixedPages.length > 0 && (fixedNombre || fixedEstado) ? (
                  <>
                    {fixedLoading && <p role="status" className={ui.muted}>Cargando códigos fijos… {fixedDownloaded} recibidos.</p>}
                    {fixedError && <p className={ui.filterError} role="alert">Resultados incompletos: {fixedError} <button type="button" onClick={() => setFixedAttempt((attempt) => attempt + 1)}>Reintentar</button></p>}
                    <p className="mb-1.5 text-xs text-slate-600" role="status">{fixedDownloaded} códigos recibidos{fixedError ? " · mapa parcial" : ""}</p>
                    <ul className="m-0 grid max-h-80 list-none gap-1.5 overflow-y-auto p-0 pr-1" aria-label="Resultados de códigos fijos">
                      {fixedPages.map((page) => page.map((feature) => {
                        const state = fixedStates.find((item) => item.value === Number(feature.properties.Estado));
                        const code = feature.properties.CodFijo ?? feature.properties.CodF_SIG ?? feature.properties.CodF_SQL ?? feature.id;
                        const isSelected = selected?.layer.id === "CodigosFijos" && selected.feature.id === feature.id;
                        return (
                          <li key={feature.id}>
                            <button
                              type="button"
                              className={`grid min-h-11 w-full cursor-pointer gap-1 rounded-md border px-2.5 py-2 text-left hover:bg-slate-50 focus-visible:outline-3 focus-visible:outline-offset-2 focus-visible:outline-blue-200 ${isSelected ? "border-blue-500 bg-blue-50" : "border-slate-200 bg-white"}`}
                              aria-label={`Ubicar ${String(feature.properties.Nombre ?? "Sin nombre")}, código ${String(code)}, estado ${state?.label ?? "Estado desconocido"}`}
                              aria-pressed={isSelected}
                              onClick={() => {
                                const fixedLayer = layers.find((candidate) => candidate.id === "CodigosFijos");
                                if (!fixedLayer) {
                                  setFixedError("No se encontró la capa de códigos fijos.");
                                  return;
                                }
                                setSelected({ layer: fixedLayer, feature });
                                setTarget({ ...feature, layer: "CodigosFijos" });
                              }}
                            >
                              <span className="text-[13px] font-semibold text-slate-900 [overflow-wrap:anywhere]">{String(feature.properties.Nombre ?? "Sin nombre")}</span>
                              <span className="text-[11px] text-slate-500 [overflow-wrap:anywhere]">Código: {String(code)}</span>
                              <span className="flex items-center gap-1.5 text-[11px] text-slate-600">
                                <i className="size-2.5 flex-none rounded-full" style={{ backgroundColor: fixedStateColor(feature.properties.Estado, palette) }} aria-hidden="true" />
                                {state?.label ?? "Estado desconocido"}
                              </span>
                              {!feature.geometry && <span className="text-[11px] text-slate-500">Sin ubicación disponible</span>}
                            </button>
                          </li>
                        );
                      }))}
                    </ul>
                  </>
                ) : (
                  <p className={ui.muted}>Los resultados aparecerán cuando apliques un filtro.</p>
                )}
              </section>
            </div>
            <div id="map-panel-layers" role="tabpanel" aria-labelledby="map-tab-layers" aria-label="Capas" hidden={sidebarTab !== "layers"}>
              <section className={`${ui.section} border-b border-slate-200`} aria-labelledby="map-viewmode-heading">
                <div className="mb-2 flex items-center gap-1.5">
                  <h2 id="map-viewmode-heading" className={ui.heading}>Modo de vista</h2>
                  <InfoTooltip text="Cambiá entre la vista cartográfica en 2D y una vista 3D inclinada. El mapa base no incluye relieve." />
                </div>
                <div role="group" aria-label="Modo de vista 2D o 3D" className="grid grid-cols-2 gap-1 rounded-lg border border-slate-200 bg-slate-100 p-1">
                  <button
                    type="button"
                    aria-pressed={viewMode === "2D"}
                    onClick={() => switchView("2D")}
                    className={`h-8 cursor-pointer rounded-md text-xs font-semibold transition ${
                      viewMode === "2D" ? "bg-white text-slate-900 shadow-2xs" : "text-slate-600 hover:text-slate-900"
                    }`}
                  >
                    Vista 2D (0°)
                  </button>
                  <button
                    type="button"
                    aria-pressed={viewMode === "3D"}
                    onClick={() => switchView("3D")}
                    className={`h-8 cursor-pointer rounded-md text-xs font-semibold transition ${
                      viewMode === "3D" ? "bg-white text-slate-900 shadow-2xs" : "text-slate-600 hover:text-slate-900"
                    }`}
                  >
                    Vista 3D · Inclinada
                  </button>
                </div>
                {viewMode === "3D" && (
                  <div className="mt-3.5 space-y-4 rounded-xl border border-slate-200 bg-white p-3.5 shadow-2xs">
                    <div className="space-y-2.5">
                      <div className="flex items-center justify-between text-xs">
                        <span className="font-semibold text-slate-800">
                          Orientación
                        </span>
                        <div className="flex items-center gap-2">
                          <span className="inline-flex items-center rounded-md border border-slate-200 bg-slate-50 px-2 py-0.5 font-mono text-[11px] font-semibold text-slate-800">
                            {Math.round(bearing)}°
                          </span>
                          <button
                            type="button"
                            onClick={() => setBearing(0)}
                            className="inline-flex cursor-pointer items-center justify-center rounded-md border border-slate-300 bg-white px-2.5 py-1 text-xs font-semibold text-slate-700 shadow-2xs transition hover:bg-slate-50 hover:text-slate-900 focus-visible:outline-2 focus-visible:outline-blue-600"
                          >
                            Orientar al norte
                          </button>
                        </div>
                      </div>
                      <input
                        type="range"
                        aria-label="Rotación de orientación en vista 3D"
                        min={-180}
                        max={180}
                        step="0.1"
                        value={bearing}
                        onChange={(e) => setBearing(parseFloat(e.target.value))}
                        className={ui.slider}
                      />
                      <div className="flex justify-between text-[10px] font-medium text-slate-400">
                        <span>-180°</span>
                        <span className="font-semibold text-slate-500">0° (Norte)</span>
                        <span>+180°</span>
                      </div>
                    </div>

                    <div className="space-y-2.5 border-t border-slate-100 pt-3">
                      <div className="flex items-center justify-between text-xs">
                        <span className="font-semibold text-slate-800">
                          Inclinación 3D
                        </span>
                        <div className="flex items-center gap-2">
                          <span className="inline-flex items-center rounded-md border border-slate-200 bg-slate-50 px-2 py-0.5 font-mono text-[11px] font-semibold text-slate-800">
                            {Math.round(pitch)}°
                          </span>
                          <button
                            type="button"
                            onClick={() => setPitch(60)}
                            className="inline-flex cursor-pointer items-center justify-center rounded-md border border-slate-300 bg-white px-2.5 py-1 text-xs font-semibold text-slate-700 shadow-2xs transition hover:bg-slate-50 hover:text-slate-900 focus-visible:outline-2 focus-visible:outline-blue-600"
                          >
                            Restablecer (60°)
                          </button>
                        </div>
                      </div>
                      <input
                        type="range"
                        aria-label="Inclinación de perspectiva en vista 3D"
                        min={35}
                        max={65}
                        step="0.5"
                        value={pitch}
                        onChange={(e) => setPitch(parseFloat(e.target.value))}
                        className={ui.slider}
                      />
                      <div className="flex justify-between text-[10px] font-medium text-slate-400">
                        <span>35° (mínimo)</span>
                        <span className="font-semibold text-slate-500">60° (óptimo)</span>
                        <span>65° (máximo)</span>
                      </div>
                    </div>
                  </div>
                )}
              </section>
              <section className={`${ui.section} border-b border-slate-200`} aria-labelledby="map-basemap-heading">
                <div className="mb-1 flex items-center gap-1.5">
                  <h2 id="map-basemap-heading" className={ui.heading}>Mapa base</h2>
                  <InfoTooltip text="Elegí el estilo del mapa base del servidor de mapas propio: claro para la operación u oscuro para el Modo feria." />
                </div>
                <label className="mb-1.5 mt-4 block text-xs font-semibold text-slate-600" htmlFor="map-basemap">
                  Estilo de fondo
                </label>
                <span className="relative block">
                  <select id="map-basemap" className={ui.select} value={basemapId} onChange={(event) => setBasemapId(event.target.value as BasemapId)}>
                    {basemapOptions.map((option) => (
                      <option key={option.id} value={option.id}>
                        {option.label}
                      </option>
                    ))}
                  </select>

                  <ChevronDown className="pointer-events-none absolute right-3 top-1/2 -translate-y-1/2 text-slate-500" size={17} aria-hidden="true" />
                </span>
              </section>
              <section className={ui.section} aria-labelledby="map-layers-heading">
                <div className="mb-1 flex items-center gap-1.5">
                  <h2 id="map-layers-heading" className={ui.heading}>Capas visibles</h2>
                  <InfoTooltip text="Activá o desactivá capas vectoriales para superponerlas sobre el mapa base." />
                </div>
                {loading ? (
                  <div role="status" aria-label="Cargando capas" className="space-y-3 pt-2">
                    {[1, 2, 3, 4].map((i) => (
                      <div key={i} className="flex items-center justify-between border-b border-slate-100 py-2">
                        <div className="flex items-center gap-2.5">
                          <Skeleton className="size-4 rounded-sm" />
                          <Skeleton className="h-4 w-28" />
                        </div>
                        <Skeleton className="size-5 rounded-md" />
                      </div>
                    ))}
                  </div>
                ) : (
                  orderedLayers.map((layer) => (
                    <div key={layer.id} className="flex items-center justify-between border-b border-slate-100 py-3 text-[13px]">
                      <label className="flex cursor-pointer items-center gap-2.5">
                        <input type="checkbox" className="cursor-pointer accent-blue-600" checked={visible.has(layer.id)} onChange={(event) => setLayerVisible(layer.id, event.target.checked)} />
                        <span>{layer.label}</span>
                      </label>
                    </div>
                  ))
                )}
              </section>
            </div>
            <div id="map-panel-legend" role="tabpanel" aria-labelledby="map-tab-legend" hidden={sidebarTab !== "legend"}>
              <section className={ui.section} aria-labelledby="map-legend-heading">
                <div className="mb-2 flex items-center gap-1.5">
                  <h2 id="map-legend-heading" className={ui.heading}>Leyenda de colores</h2>
                  <InfoTooltip text="Tocá cualquier color para personalizar su visualización en este navegador." />
                </div>
                {paletteStorageError && <p role="status" className={ui.muted}>El color se aplicó, pero no se pudo guardar en este navegador.</p>}
                {activeLayers.length === 0 && <p className={ui.muted}>Activá una capa en la pestaña Capas para ver sus colores.</p>}
                {activeLayers.flatMap((layer) =>
                  layer.id === "CodigosFijos"
                    ? fixedStates
                        .map((state) => (
                          <div key={`state-${state.value}`} className={ui.legendRow}>
                            {colorPicker(`state-${state.value}`, state.label)}
                            {state.label}
                          </div>
                        ))
                        .concat(
                          <div key="state-unknown" className={ui.legendRow}>
                            {colorPicker("state-unknown", "Estado desconocido")}
                            Estado desconocido
                          </div>,
                        )
                    : [
                        <div key={layer.id} className={ui.legendRow}>
                          {colorPicker(layer.id, layer.label)}
                          {layer.label}
                        </div>,
                      ],
                )}
              </section>
            </div>
          </aside>
        </div>
      </main>
    </AuthenticatedLayout>
  );
}
