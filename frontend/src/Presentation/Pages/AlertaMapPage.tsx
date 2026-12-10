import { lazy, Suspense, useEffect, useMemo, useRef, useState } from "react";
import { Link } from "react-router-dom";
import type { Map as GLMap } from "maplibre-gl";
import { Smartphone } from "lucide-react";
import { getCatalogo, type CatalogoIncidentes } from "@/Application/Services/alertaPublic";
import type { ResultadoRuta } from "@/Application/Services/alertaRutas";
import { AlertaLluviaAviso } from "@/Presentation/Components/Alerta/AlertaLluviaAviso";
import { CategoryChips } from "@/Presentation/Components/Alerta/CategoryChips";
import { PublicIncidentList } from "@/Presentation/Components/Alerta/PublicIncidentList";
import { RoutePlanner, type Extremo, type PuntoElegido } from "@/Presentation/Components/Alerta/RoutePlanner";
import { GoogleSessionGate } from "@/Presentation/Components/GoogleSessionGate";
import { useBaseMap } from "@/Presentation/Hooks/useBaseMap";
import { usePublicIncidents } from "@/Presentation/Hooks/usePublicIncidents";
import { SANTA_CRUZ_CENTER } from "@/Infrastructure/Maps/photon";
import { CAPA_INCIDENTES, dibujarIncidentesPublicos, dibujarRuta } from "@/Infrastructure/Maps/alertaLayers";
import { geometryBounds } from "@/Infrastructure/Maps/overlays";
import { precargarMapa } from "@/Infrastructure/Maps/mapServer";

const COLOR_RUTA = "#2563EB";
const PublicAccessibilityPanel = lazy(() => import("@/Presentation/Components/Alerta/PublicAccessibilityPanel"));

/**
 * Public read-only map of Alerta Cruceña at the web root (D24, PT-43): validated and derived incidents of the visible
 * area, category filter, the rain alert (E9.4, T34) and routes only with Google (D40, PT-50). No reporting on the web.
 */
export function AlertaMapPage() {
  const [mostrarAccesibilidad, setMostrarAccesibilidad] = useState(false);
  const [catalogo, setCatalogo] = useState<CatalogoIncidentes | null>(null);
  const [categoria, setCategoria] = useState<string | null>(null);
  const [seleccionado, setSeleccionado] = useState<string | null>(null);
  const [origen, setOrigen] = useState<PuntoElegido | null>(null);
  const [destino, setDestino] = useState<PuntoElegido | null>(null);
  const [eligiendo, setEligiendo] = useState<Extremo | null>(null);
  const [resultado, setResultado] = useState<ResultadoRuta | null>(null);
  const containerRef = useRef<HTMLDivElement>(null);
  const mapRef = useRef<GLMap | null>(null);
  const eligiendoRef = useRef(eligiendo);
  eligiendoRef.current = eligiendo;
  useEffect(() => { void precargarMapa("bright"); }, []);

  const { map, error: mapError, styleVersion } = useBaseMap(containerRef, {
    center: [SANTA_CRUZ_CENTER.lon, SANTA_CRUZ_CENTER.lat],
    zoom: 12,
    onClick: (point, screen) => {
      const extremo = eligiendoRef.current;
      if (extremo) {
        const elegido = { ...point, label: `Punto en el mapa (${point.lat.toFixed(5)}, ${point.lon.toFixed(5)})` };
        (extremo === "origen" ? setOrigen : setDestino)(elegido);
        setResultado(null);
        setEligiendo(null);
        return;
      }
      const hit = mapRef.current?.queryRenderedFeatures([screen.x, screen.y], { layers: [CAPA_INCIDENTES] })?.[0];
      if (hit?.properties?.id) setSeleccionado(String(hit.properties.id));
    },
  });
  mapRef.current = map;
  const { items, status, error } = usePublicIncidents(map, categoria);

  useEffect(() => {
    const controller = new AbortController();
    getCatalogo(controller.signal).then(setCatalogo).catch(() => { /* the chips stay hidden; the map still works */ });
    return () => controller.abort();
  }, []);

  useEffect(() => {
    if (map) dibujarIncidentesPublicos(map, items, seleccionado);
  }, [map, items, seleccionado, styleVersion]);

  const geometria = resultado?.resultado === "Ruta" ? resultado.ruta.geometria : null;
  useEffect(() => {
    if (!map) return;
    const puntos = [origen && { ...origen, rol: "origen" as const }, destino && { ...destino, rol: "destino" as const }].filter((p) => p !== null);
    dibujarRuta(map, geometria, puntos, COLOR_RUTA);
  }, [map, geometria, origen, destino, styleVersion]);

  useEffect(() => {
    const bounds = geometryBounds(geometria);
    if (map && bounds) map.fitBounds(bounds, { padding: 60, maxZoom: 16 });
  }, [map, geometria]);

  const nombres = useMemo(() => Object.fromEntries((catalogo?.categorias ?? []).map((c) => [c.categoria, c.nombre])), [catalogo]);

  const seleccionar = (id: string) => {
    setSeleccionado(id);
    const item = items.find((candidate) => candidate.id === id);
    if (map && item) map.easeTo({ center: [item.lon, item.lat] });
  };

  const muted = "text-slate-600";
  return (
    <div className="grid min-h-[100dvh] grid-rows-[auto_minmax(55vh,1fr)] bg-[#F8FAFC] text-slate-900 lg:grid-cols-[minmax(340px,420px)_1fr] lg:grid-rows-1">
      <aside className="order-2 flex flex-col gap-5 overflow-y-auto border-r border-slate-200 bg-white p-5 lg:order-1 lg:h-[100dvh]">
        <header>
          <h1 className="m-0 text-2xl font-semibold tracking-tight">Alerta Cruceña</h1>
          <p className={`m-0 text-sm ${muted}`}>Mapa público de Santa Cruz de la Sierra</p>
        </header>

        {catalogo && <CategoryChips categorias={catalogo.categorias} seleccionada={categoria} onSeleccionar={setCategoria} />}

        <section aria-label="Incidentes" className="grid gap-3">
          <p role="status" aria-live="polite" className={`m-0 text-sm ${muted}`}>
            {status === "loading" && "Cargando incidentes…"}
            {status === "done" && items.length === 0 && "No hay incidentes validados en esta zona por ahora."}
            {status === "done" && items.length > 0 && (items.length === 1 ? "1 incidente validado en el área visible." : `${items.length} incidentes validados en el área visible.`)}
          </p>
          {status === "error" && <p role="alert" className="m-0 text-sm text-red-600">{error}</p>}
          {items.length > 0 && <PublicIncidentList items={items} nombresCategoria={nombres} seleccionado={seleccionado} onSeleccionar={seleccionar} />}
          <p className={`m-0 text-xs ${muted}`}>Solo se publica lo que revisó una persona del equipo.</p>
        </section>

        <AlertaLluviaAviso />

        <section aria-label="Accesibilidad a emergencias" className="grid gap-2">
          <button
            type="button"
            aria-pressed={mostrarAccesibilidad}
            onClick={() => setMostrarAccesibilidad((v) => !v)}
            className="inline-flex min-h-9 items-center justify-center rounded-lg border border-slate-300 bg-white px-3 text-sm font-medium text-slate-700 hover:bg-slate-50"
          >
            {mostrarAccesibilidad ? "Ocultar accesibilidad" : "Mostrar accesibilidad"}
          </button>
          {mostrarAccesibilidad && (
            <Suspense fallback={<p role="status" className={`m-0 text-xs ${muted}`}>Cargando accesibilidad…</p>}>
              <PublicAccessibilityPanel map={map} styleVersion={styleVersion} />
            </Suspense>
          )}
        </section>

        <p className="m-0 flex items-start gap-2 rounded-xl bg-blue-50 p-3 text-sm text-blue-950">
          <Smartphone size={18} className="mt-0.5 shrink-0" aria-hidden="true" />
          <span>En la web no se reporta. Los reportes se envían desde la app Android Alerta Cruceña.</span>
        </p>

        <section aria-labelledby="rutas-titulo" className="grid gap-3 border-t border-slate-100 pt-4">
            <h2 id="rutas-titulo" className="m-0 text-base font-semibold">Rutas que evitan los cortes</h2>
            <GoogleSessionGate motivo="para pedir rutas">
              <RoutePlanner
                origen={origen}
                destino={destino}
                eligiendo={eligiendo}
                onElegirEnMapa={setEligiendo}
                onPunto={(extremo, punto) => (extremo === "origen" ? setOrigen : setDestino)(punto)}
                resultado={resultado}
                onResultado={setResultado}
              />
            </GoogleSessionGate>
          </section>

        {catalogo?.avisoSeguridad.texto && <p className="m-0 text-sm font-medium text-amber-800">{catalogo.avisoSeguridad.texto}</p>}

        <footer className={`mt-auto flex flex-wrap gap-x-4 gap-y-1 text-xs ${muted}`}>
          <Link to="/privacidad" className="underline">Aviso de privacidad</Link>
          <Link to="/condiciones" className="underline">Condiciones de uso</Link>
          <Link to="/panel" className="underline">Panel del equipo</Link>
        </footer>
      </aside>
      <div className="relative order-1 min-h-[55vh] lg:order-2 lg:h-[100dvh]">
        <div ref={containerRef} className="absolute inset-0" role="region" aria-label="Mapa de incidentes" />
        {eligiendo && <p role="status" className="absolute left-1/2 top-3 m-0 -translate-x-1/2 rounded-full bg-slate-900 px-4 py-2 text-sm text-white shadow">Tocá el mapa para elegir el {eligiendo}.</p>}
        {mapError && <p role="alert" className="absolute inset-x-3 bottom-10 m-0 rounded-lg bg-white/95 p-3 text-sm text-red-700 shadow">{mapError}</p>}
      </div>
    </div>
  );
}
