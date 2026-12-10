import { lazy, Suspense, useEffect, useMemo, useRef, useState } from "react";
import { Link } from "react-router-dom";
import type { Map as GLMap } from "maplibre-gl";
import { Crosshair, Minus, Plus, Smartphone } from "lucide-react";
import { getCatalogo, type CatalogoIncidentes } from "@/Application/Services/alertaPublic";
import type { ResultadoRuta } from "@/Application/Services/alertaRutas";
import { AlertaLluviaAviso } from "@/Presentation/Components/Alerta/AlertaLluviaAviso";
import { AlertaLluviaCompacta } from "@/Presentation/Components/Alerta/AlertaLluviaCompacta";
import { useAlertaLluvia } from "@/Presentation/Hooks/useAlertaLluvia";
import { BotonTema } from "@/Presentation/Components/Alerta/BotonTema";
import { CategoryChips } from "@/Presentation/Components/Alerta/CategoryChips";
import { PublicIncidentList } from "@/Presentation/Components/Alerta/PublicIncidentList";
import { RoutePlanner, type Extremo, type PuntoElegido } from "@/Presentation/Components/Alerta/RoutePlanner";
import { GoogleSessionGate } from "@/Presentation/Components/GoogleSessionGate";
import { estiloMapaDe, estiloTema, ui } from "@/Presentation/Components/Alerta/temaAlerta";
import { useBaseMap } from "@/Presentation/Hooks/useBaseMap";
import { useTemaAlerta } from "@/Presentation/Hooks/useTemaAlerta";
import { usePublicIncidents } from "@/Presentation/Hooks/usePublicIncidents";
import { SANTA_CRUZ_CENTER } from "@/Infrastructure/Maps/photon";
import { CAPA_INCIDENTES, dibujarIncidentesPublicos, dibujarRuta } from "@/Infrastructure/Maps/alertaLayers";
import { geometryBounds } from "@/Infrastructure/Maps/overlays";
import { LIMITES_BOLIVIA, ZOOM_MINIMO_BOLIVIA, precargarMapa } from "@/Infrastructure/Maps/mapServer";

const COLOR_RUTA = "#2563EB";
/** Camera padding so `easeTo` centres in the map area the floating chrome leaves visible (Sala design language). */
const PADDING_ESCRITORIO = { left: 432, right: 0, top: 84, bottom: 0 };
const ESCRITORIO = "(min-width: 1024px)";
const BOTON_MAPA = "grid size-9 place-items-center rounded-lg text-[var(--a-texto)] hover:bg-[var(--a-hover)] disabled:opacity-40";
const PublicAccessibilityPanel = lazy(() => import("@/Presentation/Components/Alerta/PublicAccessibilityPanel"));

/**
 * Public read-only map of Alerta Cruceña at the web root (D24, PT-43): validated and derived incidents of the visible
 * area, category filter, the rain alert (E9.4, T34) and routes only with Google (D40, PT-50). No reporting on the web.
 * Full-bleed map on the map server style of the light/dark theme (T43c), bounded to Bolivia, with floating glass chrome:
 * top bar, one side panel (a bottom sheet below lg) and zoom buttons.
 */
export function AlertaMapPage() {
  const { tema } = useTemaAlerta();
  const estiloMapa = estiloMapaDe(tema);
  const lluvia = useAlertaLluvia();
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
  useEffect(() => { void precargarMapa(estiloMapa); }, [estiloMapa]);

  const { map, error: mapError, styleVersion } = useBaseMap(containerRef, {
    center: [SANTA_CRUZ_CENTER.lon, SANTA_CRUZ_CENTER.lat],
    zoom: 12,
    theme: estiloMapa,
    maxBounds: LIMITES_BOLIVIA,
    minZoom: ZOOM_MINIMO_BOLIVIA,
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

  // Desktop: side panel at the left; below lg: a bottom sheet of 50dvh (plus its 8 px margin).
  useEffect(() => {
    if (!map) return;
    const consulta = typeof window.matchMedia === "function" ? window.matchMedia(ESCRITORIO) : null;
    const aplicar = () => {
      const escritorio = consulta ? consulta.matches : true;
      map.setPadding?.(escritorio ? PADDING_ESCRITORIO : { top: 124, bottom: Math.round(window.innerHeight * 0.5) + 8, left: 0, right: 0 });
    };
    aplicar();
    consulta?.addEventListener?.("change", aplicar);
    return () => consulta?.removeEventListener?.("change", aplicar);
  }, [map]);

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

  const muted = ui.tenue;
  return (
    <div
      style={estiloTema(tema)}
      className={
        `relative h-[100dvh] overflow-hidden ${ui.pagina} ` +
        // Floating zoom buttons replace MapLibre's; the mandatory attribution stays visible above the bottom sheet.
        "[&_.maplibregl-ctrl-top-left]:hidden [&_.maplibregl-ctrl-bottom-right]:bottom-[calc(50dvh+0.75rem)] lg:[&_.maplibregl-ctrl-bottom-right]:bottom-0"
      }
    >
      <div ref={containerRef} className="absolute inset-0" role="region" aria-label="Mapa de incidentes" />

      <header className="pointer-events-none absolute inset-x-2 top-2 z-20 flex flex-wrap items-start gap-2 lg:inset-x-4 lg:top-4 lg:flex-nowrap lg:gap-3">
        <div className={`${ui.vidrio} pointer-events-auto flex h-[52px] w-full shrink-0 items-center gap-2.5 pl-2.5 pr-3.5 lg:w-[400px]`}>
          <svg width="28" height="28" viewBox="0 0 28 28" aria-hidden="true" className="flex-none">
            <circle cx="14" cy="14" r="12.5" fill="none" className="stroke-[var(--a-acento)]" strokeWidth="1.5" />
            <circle cx="14" cy="14" r="7.5" fill="none" className="stroke-[var(--a-acento)]" strokeOpacity=".5" />
            <path d="M6 17c3-2 5 2 8 0s5 2 8 0" fill="none" className="stroke-[var(--a-texto)]" strokeWidth="1.8" strokeLinecap="round" />
          </svg>
          <div className="min-w-0">
            <h1 className="m-0 truncate text-[15px] font-semibold leading-tight tracking-[0.01em]">Alerta Cruceña</h1>
            <p className={`m-0 truncate text-[12.5px] leading-tight ${muted}`}>Mapa público de Santa Cruz de la Sierra</p>
          </div>
        </div>

        <div className={`${ui.vidrio} pointer-events-auto flex min-w-0 max-w-full flex-wrap items-center gap-2 px-2.5 py-2 text-sm lg:ml-auto lg:flex-nowrap`}>
          <AlertaLluviaCompacta estado={lluvia} />
          <BotonTema />
          <Link to="/panel" className={`${ui.secundario} no-underline`}>Panel del equipo</Link>
        </div>
      </header>

      <aside
        aria-label="Mapa público"
        className={`${ui.vidrio} absolute inset-x-2 bottom-2 z-10 flex h-[50dvh] flex-col overflow-hidden lg:inset-x-auto lg:bottom-4 lg:left-4 lg:top-[84px] lg:h-auto lg:w-[400px]`}
      >
        <div className="grid min-h-0 flex-1 content-start gap-5 overflow-y-auto p-4">
          {catalogo && <CategoryChips categorias={catalogo.categorias} seleccionada={categoria} onSeleccionar={setCategoria} />}

          <section aria-label="Incidentes" className="grid gap-3">
            <p role="status" aria-live="polite" className={`m-0 text-sm ${muted}`}>
              {status === "loading" && "Cargando incidentes…"}
              {status === "done" && items.length === 0 && "No hay incidentes validados en esta zona por ahora."}
              {status === "done" && items.length > 0 && (items.length === 1 ? "1 incidente validado en el área visible." : `${items.length} incidentes validados en el área visible.`)}
            </p>
            {status === "error" && <p role="alert" className={ui.error}>{error}</p>}
            {items.length > 0 && <PublicIncidentList items={items} nombresCategoria={nombres} seleccionado={seleccionado} onSeleccionar={seleccionar} />}
            <p className={`m-0 text-xs ${muted}`}>Solo se publica lo que revisó una persona del equipo.</p>
          </section>

          <AlertaLluviaAviso estado={lluvia} />

          <section aria-label="Accesibilidad a emergencias" className="grid gap-2">
            <button type="button" aria-pressed={mostrarAccesibilidad} onClick={() => setMostrarAccesibilidad((v) => !v)} className={ui.secundario}>
              {mostrarAccesibilidad ? "Ocultar accesibilidad" : "Mostrar accesibilidad"}
            </button>
            {mostrarAccesibilidad && (
              <Suspense fallback={<p role="status" className={`m-0 text-xs ${muted}`}>Cargando accesibilidad…</p>}>
                <PublicAccessibilityPanel map={map} styleVersion={styleVersion} />
              </Suspense>
            )}
          </section>

          <p className={`m-0 flex items-start gap-2 ${ui.panel} p-3 text-sm`}>
            <Smartphone size={18} className={`mt-0.5 shrink-0 ${ui.acento}`} aria-hidden="true" />
            <span>En la web no se reporta. Los reportes se envían desde la app Android Alerta Cruceña.</span>
          </p>

          <section aria-labelledby="rutas-titulo" className={`grid gap-3 border-t ${ui.borde} pt-4`}>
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

          {catalogo?.avisoSeguridad.texto && <p className="m-0 text-sm font-medium text-[var(--a-tinta-aviso)]">{catalogo.avisoSeguridad.texto}</p>}

          <footer className={`flex flex-wrap gap-x-4 gap-y-1 text-xs ${muted}`}>
            <Link to="/privacidad" className="underline">Aviso de privacidad</Link>
            <Link to="/condiciones" className="underline">Condiciones de uso</Link>
          </footer>
        </div>
      </aside>

      <div role="group" aria-label="Controles del mapa" className={`${ui.vidrio} absolute bottom-[calc(50dvh+2.75rem)] right-2 z-10 flex flex-col gap-1 p-1 lg:bottom-[52px] lg:right-4`}>
        <button type="button" aria-label="Acercar" className={BOTON_MAPA} disabled={!map} onClick={() => map?.zoomIn()}>
          <Plus size={16} aria-hidden="true" />
        </button>
        <button type="button" aria-label="Alejar" className={BOTON_MAPA} disabled={!map} onClick={() => map?.zoomOut()}>
          <Minus size={16} aria-hidden="true" />
        </button>
        <button
          type="button"
          aria-label="Volver a Santa Cruz"
          className={BOTON_MAPA}
          disabled={!map}
          onClick={() => map?.easeTo({ center: [SANTA_CRUZ_CENTER.lon, SANTA_CRUZ_CENTER.lat], zoom: 12 })}
        >
          <Crosshair size={16} aria-hidden="true" />
        </button>
      </div>

      <div className="pointer-events-none absolute inset-x-2 top-[124px] z-10 grid justify-items-center gap-2 lg:left-[432px] lg:right-4 lg:top-[84px] [&>*]:pointer-events-auto">
        {eligiendo && <p role="status" className={`${ui.vidrio} m-0 px-4 py-2 text-sm ${ui.acento}`}>Tocá el mapa para elegir el {eligiendo}.</p>}
        {mapError && <p role="alert" className={`${ui.vidrio} m-0 p-3 text-sm text-[var(--a-tinta-peligro)]`}>{mapError}</p>}
      </div>
    </div>
  );
}
