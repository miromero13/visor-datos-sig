import { lazy, Suspense, useEffect, useRef, useState, type ReactNode } from "react";
import { Link, useNavigate } from "react-router-dom";
import type { Map as GLMap } from "maplibre-gl";
import type { CuentaAlerta } from "@/Application/Services/alertaAuth";
import { getCatalogo, type CatalogoIncidentes } from "@/Application/Services/alertaPublic";
import {
  getServiciosPublicos,
  getTiposServicioPublicos,
  type ServicioPublicoApi,
  type TipoServicioCatalogoApi,
} from "@/Application/Services/alertaAnalisis";
import { CAPA_SERVICIOS, dibujarServiciosEmergencia } from "@/Infrastructure/Maps/analisisLayers";
import { ROLES_REVISORES, type RestriccionSinRemapear, type TramosGeoJson } from "@/Application/Services/alertaEquipo";
import { cargarAlertaCore } from "@/Infrastructure/Engine/alertaCore";
import { crearCacheGrafo } from "@/Infrastructure/Storage/grafoCache";
import { useMotorSala, type DependenciasMotorSala } from "@/Presentation/Hooks/useMotorSala";
import { useBaseMap } from "@/Presentation/Hooks/useBaseMap";
import { useSala } from "@/Presentation/Hooks/useSala";
import { useAtajosSala } from "@/Presentation/Hooks/useAtajosSala";
import { SANTA_CRUZ_CENTER } from "@/Infrastructure/Maps/photon";
import { LIMITES_BOLIVIA, ZOOM_MINIMO_BOLIVIA } from "@/Infrastructure/Maps/mapServer";
import { useTemaAlerta } from "@/Presentation/Hooks/useTemaAlerta";
import { estiloMapaDe, estiloTema } from "../temaAlerta";
import { BotonTema } from "../BotonTema";
import {
  CAPA_ORDENES, CAPA_SALA, COLOR_EJECUCION, COLOR_ORDEN_ABIERTA, COLOR_ORDEN_OBSERVADA, COLOR_SALA_BLOQUEO, COLOR_SALA_PENALIZACION, COLOR_SALA_TRAMO_PROPUESTO,
  aplicarVisibilidadSala, dibujarEjecucionesSala, dibujarIncidentesSala, dibujarOrdenesSala, dibujarRestriccionesSala, dibujarTramosPropuestos,
  type GrupoCapaSala,
} from "@/Infrastructure/Maps/alertaLayers";
import { AtajosSala } from "./AtajosSala";
import { CapasSala } from "./CapasSala";
import { EventosEnVivo } from "./EventosEnVivo";
import { PaletaComandos, type AccionPaleta } from "./PaletaComandos";
import { BandejaDuplicados } from "./BandejaDuplicados";
import { BandejaError } from "./BandejaError";
import { BandejaEsqueleto } from "./BandejaEsqueleto";
import { BandejaLista } from "./BandejaLista";
import { BandejaPestanas, type PestanaBandeja, type PestanaConContador } from "./BandejaPestanas";
import { BandejaTarjeta } from "./BandejaTarjeta";
import { BandejaVacio } from "./BandejaVacio";
import { BandejaValidados } from "./BandejaValidados";
import { lineasDe, type ToqueMapa } from "./Bandeja/bandejaFormato";
import { ControlesMapaAlerta } from "@/Presentation/Components/Alerta/ControlesMapaAlerta";
import { IncidenteDetalle } from "./IncidenteDetalle";
import { LluviaIsla } from "./LluviaIsla";
import { LluviaPanel } from "./LluviaPanel";
import { OrdenDetalle, type PuntoEjecucion } from "./OrdenDetalle";
import { OrdenesPanel } from "./OrdenesPanel";
import { RemapearForm } from "./RemapearForm";
import { RestriccionesResumen } from "./RestriccionesResumen";
import { COLOR_ESTADO, sala } from "./salaStyles";

const AnalisisPanel = lazy(() => import("./AnalisisPanel"));

const textoConexion = { conectando: "Conectando…", "en-vivo": "En vivo", reconectando: "Reconectando…", desconectado: "Sin conexión en vivo" };
const colorConexion = { conectando: "#f5b04a", "en-vivo": "#62d69e", reconectando: "#f5b04a", desconectado: "#ff6b6b" };

const TITULO_VISTA = { bandeja: "Bandeja", ordenes: "Órdenes", analisis: "Análisis", lluvia: "Lluvia" };
const HORA_SANTA_CRUZ = new Intl.DateTimeFormat("es-BO", { hour: "2-digit", minute: "2-digit", hourCycle: "h23", timeZone: "America/La_Paz" });
/** Camera padding so `easeTo` centres in the map area the floating panels leave visible (design 01). */
const PADDING_ESCRITORIO = { left: 392, right: 352, top: 84, bottom: 76 };
const ESCRITORIO = "(min-width: 1024px)";
const VISTAS = ["bandeja", "ordenes", "analisis", "lluvia"] as const;
const TODAS_LAS_CAPAS: Record<GrupoCapaSala, boolean> = { incidentes: true, restricciones: true, ordenes: true, ejecuciones: true };

interface Remapeo { restriccion: RestriccionSinRemapear; tramos: number[] }

/** Current time in Santa Cruz (HH:mm), refreshed every 30 s; it also ages the reports of the inbox. */
function useHoraSantaCruz() {
  const [ahora, setAhora] = useState(() => new Date());
  useEffect(() => {
    const id = window.setInterval(() => setAhora(new Date()), 30_000);
    return () => window.clearInterval(id);
  }, []);
  return { texto: HORA_SANTA_CRUZ.format(ahora), iso: ahora.toISOString(), fecha: ahora };
}

/**
 * Sala de situación of `/panel` (PT-21, design 01): live inbox and map in sync, incident detail and the review
 * actions, restrictions drawn on their segments and the re-validation of the ones a graph reload could not re-map.
 * `children` is the account box (session, local link, account deletion). `dependenciasMotor` loads alerta-core in
 * WebAssembly, only when someone picks segments on the map. The left panel is the «Bandeja de reportes» of design 01
 * (T53): Pendientes with the active report card and the queue, Validados and Duplicados. `conectado` (default true) lets
 * the realtime connection state of the Sala block validation; the hub state of `useSala` blocks it too. `lineaTiempo` is
 * the slot of the bottom timeline (design 01 `.scrubber`).
 */
export function SalaDeSituacion({ cuenta, children, dependenciasMotor, conectado = true, lineaTiempo }: {
  cuenta: CuentaAlerta;
  children?: ReactNode;
  dependenciasMotor?: DependenciasMotorSala;
  conectado?: boolean;
  lineaTiempo?: ReactNode;
}) {
  const revisa = cuenta.roles.some((rol) => ROLES_REVISORES.includes(rol));
  const s = useSala({ ordenes: revisa, duplicados: revisa });
  const administra = cuenta.roles.includes("Administrador");
  const [vista, setVista] = useState<"bandeja" | "ordenes" | "analisis" | "lluvia">("bandeja");
  const [ordenSeleccionada, setOrdenSeleccionada] = useState<string | null>(null);
  const [puntosEjecucion, setPuntosEjecucion] = useState<PuntoEjecucion[] | null>(null);
  const [catalogo, setCatalogo] = useState<CatalogoIncidentes | null>(null);
  const [seleccionado, setSeleccionado] = useState<string | null>(null);
  const [sugeridos, setSugeridos] = useState<TramosGeoJson | null>(null);
  const [remapeo, setRemapeo] = useState<Remapeo | null>(null);
  const [geometriaRemapeo, setGeometriaRemapeo] = useState<TramosGeoJson | null>(null);
  const [eligiendo, setEligiendo] = useState(false);
  const [avisoMapa, setAvisoMapa] = useState("");
  const [pestana, setPestana] = useState<PestanaBandeja>("pendientes");
  /** Picking segments on the map for the active report card, and the last tap snapped to a segment. */
  const [eligiendoTarjeta, setEligiendoTarjeta] = useState(false);
  const [toque, setToque] = useState<ToqueMapa | null>(null);
  const [movil, setMovil] = useState<"bandeja" | "eventos">("bandeja");
  const [paletaAbierta, setPaletaAbierta] = useState(false);
  const [capasAbiertas, setCapasAbiertas] = useState(false);
  const [ayudaAbierta, setAyudaAbierta] = useState(false);
  const [capasVisibles, setCapasVisibles] = useState(TODAS_LAS_CAPAS);
  const [tiposServicio, setTiposServicio] = useState<TipoServicioCatalogoApi[]>([]);
  const [serviciosVisibles, setServiciosVisibles] = useState<Record<string, boolean>>({});
  const [serviciosMapa, setServiciosMapa] = useState<ServicioPublicoApi[]>([]);
  const [servicioSeleccionado, setServicioSeleccionado] = useState<ServicioPublicoApi | null>(null);
  const serviciosMapaRef = useRef<ServicioPublicoApi[]>([]);
  serviciosMapaRef.current = serviciosMapa;
  const navigate = useNavigate();
  const hora = useHoraSantaCruz();
  const { tema } = useTemaAlerta();
  const [deps] = useState<DependenciasMotorSala>(() => dependenciasMotor ?? { cargarMotor: cargarAlertaCore, cache: crearCacheGrafo() });
  const motor = useMotorSala(deps);
  const containerRef = useRef<HTMLDivElement>(null);
  const mapRef = useRef<GLMap | null>(null);
  const { map, lib, error: mapError, styleVersion } = useBaseMap(containerRef, {
    center: [SANTA_CRUZ_CENTER.lon, SANTA_CRUZ_CENTER.lat],
    zoom: 12,
    // Both styles come from the self-hosted map server; the overlays are drawn again on every `styleVersion`.
    theme: estiloMapaDe(tema),
    maxBounds: LIMITES_BOLIVIA,
    minZoom: ZOOM_MINIMO_BOLIVIA,
    onClick: (point, screen) => {
      if (eligiendoTarjeta) {
        if (motor.estado.estado !== "listo") return;
        const ajuste = motor.estado.motor.ajustar(point);
        if (!ajuste) { setAvisoMapa("No hay un tramo a menos de 50 m de donde tocaste."); return; }
        setAvisoMapa("");
        const lineas = lineasDe(motor.estado.motor.geometriaTramo(ajuste.idTramo));
        setToque((previo) => ({ n: (previo?.n ?? 0) + 1, idTramo: ajuste.idTramo, lineas }));
        return;
      }
      if (remapeo && eligiendo) {
        if (motor.estado.estado !== "listo") return;
        const ajuste = motor.estado.motor.ajustar(point);
        if (!ajuste) { setAvisoMapa("No hay un tramo a menos de 50 m de donde tocaste."); return; }
        setAvisoMapa("");
        const { tramos } = remapeo;
        setRemapeo({ ...remapeo, tramos: tramos.includes(ajuste.idTramo) ? tramos.filter((t) => t !== ajuste.idTramo) : [...tramos, ajuste.idTramo] });
        return;
      }
      const hits = mapRef.current?.queryRenderedFeatures([screen.x, screen.y], { layers: [CAPA_SALA, CAPA_ORDENES, CAPA_SERVICIOS] }) ?? [];
      // An incident point wins over the ring of its order or service markers.
      const hit = hits.find((h) => h.layer?.id === CAPA_SALA)
        ?? hits.find((h) => h.layer?.id === CAPA_ORDENES)
        ?? hits[0];
      if (!hit?.properties?.id) return;
      if (hit.layer?.id === CAPA_SERVICIOS) {
        const encontrado = serviciosMapaRef.current.find((sv) => sv.id === String(hit.properties?.id));
        if (encontrado) {
          setSeleccionado(null);
          setOrdenSeleccionada(null);
          setServicioSeleccionado(encontrado);
        }
        return;
      }
      setServicioSeleccionado(null);
      if (hit.layer?.id === CAPA_ORDENES) { setOrdenSeleccionada(String(hit.properties.id)); return; }
      setOrdenSeleccionada(null);
      setSeleccionado(String(hit.properties.id));
    },
  });
  mapRef.current = map;

  // Desktop: panels at both sides; below lg: a bottom sheet of 55dvh (plus its 8 px margin).
  useEffect(() => {
    if (!map) return;
    const consulta = typeof window.matchMedia === "function" ? window.matchMedia(ESCRITORIO) : null;
    const aplicar = () => {
      const escritorio = consulta ? consulta.matches : true;
      map.setPadding?.(escritorio ? PADDING_ESCRITORIO : { top: 76, bottom: Math.round(window.innerHeight * 0.55) + 8, left: 0, right: 0 });
    };
    aplicar();
    consulta?.addEventListener?.("change", aplicar);
    return () => consulta?.removeEventListener?.("change", aplicar);
  }, [map]);

  useEffect(() => {
    getCatalogo().then(setCatalogo).catch(() => { /* filters by category stay empty */ });
    getTiposServicioPublicos().then(setTiposServicio).catch(() => { /* service layers remain optional */ });
  }, []);

  // Load only toggled service categories (opt-in keeps initial load fast and clean).
  useEffect(() => {
    const activos = Object.entries(serviciosVisibles).filter(([, v]) => v).map(([k]) => k);
    if (activos.length === 0) {
      setServiciosMapa([]);
      return;
    }
    const controller = new AbortController();
    getServiciosPublicos({ tipos: activos }, controller.signal)
      .then((res) => { if (!controller.signal.aborted) setServiciosMapa(res.items ?? []); })
      .catch(() => { if (!controller.signal.aborted) setServiciosMapa([]); });
    return () => controller.abort();
  }, [serviciosVisibles]);

  // Draw active service markers with dynamic catalog colors.
  useEffect(() => {
    if (!map) return;
    const colores: Record<string, string> = {};
    for (const t of tiposServicio) colores[t.codigo] = t.colorHex;
    dibujarServiciosEmergencia(map, serviciosMapa.length > 0 ? serviciosMapa : null, colores);
  }, [map, serviciosMapa, tiposServicio, styleVersion]);

  // One effect, in drawing order: segment lines below the incident points.
  useEffect(() => {
    if (!map) return;
    dibujarRestriccionesSala(map, s.vigentes ?? []);
    dibujarTramosPropuestos(map, "sugeridos", sugeridos);
    dibujarTramosPropuestos(map, "remapeo", remapeo ? geometriaRemapeo : null);
    dibujarOrdenesSala(map, s.ordenesAbiertas ?? [], ordenSeleccionada);
    dibujarIncidentesSala(map, s.mapa, seleccionado);
    dibujarEjecucionesSala(map, ordenSeleccionada ? puntosEjecucion : null);
    aplicarVisibilidadSala(map, capasVisibles);
  }, [map, s.mapa, s.vigentes, s.ordenesAbiertas, seleccionado, sugeridos, remapeo, geometriaRemapeo, ordenSeleccionada, puntosEjecucion, capasVisibles, styleVersion]);

  // Someone else re-validated the restriction being re-mapped (hub → reload): close the form and say so.
  useEffect(() => {
    if (!remapeo || !s.sinRemapear || s.sinRemapear.some((r) => r.idRestriccion === remapeo.restriccion.idRestriccion)) return;
    s.setAnuncio(`Otra persona ya re-validó la restricción del tramo ${remapeo.restriccion.idTramo}.`);
    cerrarRemapeo();
    // Only a new list decides it.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [s.sinRemapear]);

  function cerrarRemapeo() {
    setRemapeo(null);
    setEligiendo(false);
    setAvisoMapa("");
    setGeometriaRemapeo(null);
  }

  const elegir = (valor: boolean) => {
    setEligiendo(valor);
    setAvisoMapa("");
    if (valor) void motor.cargar();
  };

  const revalidada = (mensaje: string, idRestriccion: number) => {
    if (remapeo?.restriccion.idRestriccion === idRestriccion) cerrarRemapeo();
    s.setAnuncio(mensaje);
    s.recargar();
  };

  const abrir = (id: string) => {
    setOrdenSeleccionada(null);
    setSeleccionado(id);
    const item = s.mapa.find((candidate) => candidate.id === id) ?? s.bandeja?.items.find((candidate) => candidate.id === id);
    // A pending report opens on the active card of «Pendientes».
    if (revisa && item?.estado === "Pendiente") { setVista("bandeja"); setPestana("pendientes"); }
    if (map && item) map.easeTo({ center: [item.lon, item.lat] });
  };

  const abrirOrden = (id: string) => {
    setOrdenSeleccionada(id);
    const orden = s.ordenesAbiertas?.find((candidate) => candidate.id === id);
    if (map && orden?.incidente) map.easeTo({ center: [orden.incidente.lon, orden.incidente.lat] });
  };
  const cerrarDetalle = () => {
    setSeleccionado(null);
    setOrdenSeleccionada(null);
    setServicioSeleccionado(null);
  };
  const verPunto = (lat: number, lon: number) => map?.easeTo({ center: [lon, lat], zoom: 17 });
  const observadas = s.ordenesAbiertas?.filter((o) => o.estado === "Observada").length ?? 0;
  const ordenDeSeleccionado = (id: string) => s.ordenesAbiertas?.find((o) => o.incidente?.id === id) ?? null;
  const vistaChip = "h-7 rounded-full border border-[var(--a-borde-fuerte)] px-2.5 text-[11.5px] font-medium text-[var(--a-tenue)] hover:text-[var(--a-texto)] aria-selected:border-transparent aria-selected:bg-[var(--a-acento)] aria-selected:text-[var(--a-tinta-acento)]";

  const items = s.bandeja?.items ?? [];
  const candidatos = [...s.mapa, ...items.filter((item) => !s.mapa.some((m) => m.id === item.id))];
  const validados = s.mapa.filter((item) => item.estado === "Validado" || item.estado === "Derivado");
  const elegido = seleccionado ? candidatos.find((item) => item.id === seleccionado) ?? null : null;
  const elegidoPendiente = elegido?.estado === "Pendiente";
  // Reviewers work a pending report on the active card; anything else (or a crew member) opens the full detail.
  const conDetalle = (ordenSeleccionada && revisa) || (seleccionado && !(revisa && elegidoPendiente));
  const activo = revisa ? (elegidoPendiente ? elegido : items.find((item) => item.estado === "Pendiente") ?? null) : null;
  const enBandeja = !revisa || vista === "bandeja";
  const conTarjeta = !!activo && enBandeja && pestana === "pendientes" && !conDetalle;
  const enVivo = conectado && s.conexion !== "desconectado" && s.conexion !== "reconectando";
  const actualEnCola = conTarjeta ? activo?.id ?? null : seleccionado;

  // Picking on the map belongs to one card: a new active report starts without it.
  const idActivo = conTarjeta ? activo?.id : undefined;
  useEffect(() => { setEligiendoTarjeta(false); setAvisoMapa(""); }, [idActivo]);
  const elegirTarjeta = (valor: boolean) => {
    setEligiendoTarjeta(valor);
    setAvisoMapa("");
    if (valor) { setEligiendo(false); void motor.cargar(); }
  };

  const moverSeleccion = (paso: 1 | -1) => {
    if (items.length === 0) return;
    const actual = items.findIndex((item) => item.id === actualEnCola);
    const siguiente = actual < 0 ? (paso === 1 ? 0 : items.length - 1) : (actual + paso + items.length) % items.length;
    abrir(items[siguiente].id);
  };
  const hechoEnTarjeta = (mensaje: string) => {
    s.setAnuncio(mensaje);
    setSeleccionado(null);
    s.recargar();
  };
  useAtajosSala({
    siguiente: () => moverSeleccion(1),
    anterior: () => moverSeleccion(-1),
    cerrar: () => { if (capasAbiertas) setCapasAbiertas(false); else cerrarDetalle(); },
    // 1–4 choose the duration on the active report card (design 01); the views stay on their tabs and in the palette.
    vista: () => {},
    capas: () => setCapasAbiertas((abierta) => !abierta),
    ayuda: () => setAyudaAbierta(true),
    paleta: () => setPaletaAbierta(true),
  });
  const pestanas: PestanaConContador[] = [
    { id: "pendientes", etiqueta: "Pendientes", n: s.bandeja ? s.bandeja.total : null },
    { id: "validados", etiqueta: "Validados", n: validados.length },
    ...(revisa ? [{ id: "duplicados" as const, etiqueta: "Duplicados", n: s.duplicados ? s.duplicados.length : null }] : []),
  ];
  const acciones: AccionPaleta[] = [
    ...(revisa ? VISTAS.map((v) => ({ id: `vista-${v}`, etiqueta: `Ir a ${TITULO_VISTA[v]}`, ejecutar: () => setVista(v) })) : []),
    { id: "capas", etiqueta: "Mostrar u ocultar capas del mapa", atajo: "L", ejecutar: () => setCapasAbiertas(true) },
    { id: "centrar", etiqueta: "Volver a Santa Cruz", ejecutar: () => map?.easeTo({ center: [SANTA_CRUZ_CENTER.lon, SANTA_CRUZ_CENTER.lat], zoom: 12 }) },
    { id: "escenarios", etiqueta: "Abrir la Mesa de escenarios", ejecutar: () => navigate("/panel/escenarios") },
    ...(administra ? [{ id: "admin", etiqueta: "Abrir Administración", ejecutar: () => navigate("/panel/admin") }] : []),
    ...(s.conexion === "desconectado" ? [{ id: "reconectar", etiqueta: "Reconectar en vivo", ejecutar: s.reconectar }] : []),
    { id: "atajos", etiqueta: "Ver atajos de teclado", atajo: "?", ejecutar: () => setAyudaAbierta(true) },
  ];
  const boton = `inline-flex h-9 items-center gap-2 rounded-lg border ${sala.bordeFuerte} px-3 text-sm ${sala.texto} ${sala.hover}`;
  const tecla = `rounded border ${sala.bordeFuerte} px-1.5 font-mono text-[11px] ${sala.muted}`;
  const hojaMovil = "inset-x-2 bottom-2 h-[55dvh]";
  const segmento = `h-8 rounded-full px-3 text-xs font-medium ${sala.muted} aria-pressed:bg-[var(--a-acento)] aria-pressed:text-[var(--a-tinta-acento)]`;

  return (
    <div
      style={estiloTema(tema)}
      className={
        "relative h-[100dvh] overflow-hidden bg-[var(--a-fondo)] text-[var(--a-texto)] " +
        // Floating controls replace MapLibre's; the mandatory attribution moves to the visible map area.
        "[&_.maplibregl-ctrl-top-left]:hidden [&_.maplibregl-ctrl-bottom-right]:bottom-[calc(55dvh+3rem)] " +
        // Below lg the attribution keeps clear of the two-column map controls at the right (no overlap on phones).
        "max-lg:[&_.maplibregl-ctrl-bottom-right]:right-[108px] " +
        // The attribution sits on glass of the active theme so it stays readable on dark.json and bright.json.
        "[&_.maplibregl-ctrl-attrib]:!bg-[var(--a-vidrio)] [&_.maplibregl-ctrl-attrib]:!text-[var(--a-tenue)] [&_.maplibregl-ctrl-attrib_a]:!text-[var(--a-tenue)] " +
        "[&_.maplibregl-ctrl-attrib]:rounded-md [&_.maplibregl-ctrl-attrib]:border [&_.maplibregl-ctrl-attrib]:border-[var(--a-borde)] " +
        "lg:[&_.maplibregl-ctrl-bottom-right]:bottom-[52px] lg:[&_.maplibregl-ctrl-bottom-right]:right-[352px]"
      }
    >
      <div ref={containerRef} className="absolute inset-0" role="region" aria-label="Mapa de incidentes pendientes y activos" />

      <header className="pointer-events-none absolute inset-x-2 top-2 z-20 flex flex-wrap items-start gap-2 lg:inset-x-4 lg:top-4 lg:flex-nowrap lg:gap-3">
        <div className={`${sala.glass} pointer-events-auto flex h-[52px] w-full shrink-0 items-center gap-2.5 pl-2.5 pr-3.5 lg:w-[360px]`}>
          <svg width="28" height="28" viewBox="0 0 28 28" aria-hidden="true" className="flex-none">
            <circle cx="14" cy="14" r="12.5" fill="none" stroke="var(--a-acento)" strokeWidth="1.5" />
            <circle cx="14" cy="14" r="7.5" fill="none" stroke="var(--a-acento)" strokeOpacity=".5" />
            <path d="M6 17c3-2 5 2 8 0s5 2 8 0" fill="none" stroke="var(--a-texto)" strokeWidth="1.8" strokeLinecap="round" />
          </svg>
          <div className="min-w-0">
            <p className="m-0 truncate text-[15px] font-semibold leading-tight tracking-[0.01em]">Alerta Cruceña</p>
            <h1 className={`m-0 truncate text-[12.5px] font-normal leading-tight ${sala.muted}`}>Sala de situación</h1>
          </div>
          <div className={`ml-auto flex shrink-0 items-center gap-2 text-xs ${sala.muted}`}>
            <span className="inline-flex items-center gap-2" data-testid="estado-conexion">
              <span aria-hidden="true" className="size-2 rounded-full" style={{ background: colorConexion[s.conexion] }} />
              {textoConexion[s.conexion]}
            </span>
            {s.conexion === "desconectado" && <button type="button" className={sala.secondary} onClick={s.reconectar}>Reconectar</button>}
            <time dateTime={hora.iso} title="Hora de Santa Cruz" className="font-mono tabular-nums">{hora.texto}</time>
          </div>
        </div>

        <div className="pointer-events-none hidden min-w-0 flex-1 justify-center lg:flex">
          <div className="pointer-events-auto min-w-0">
            <LluviaIsla version={s.version} onAbrir={revisa ? () => setVista("lluvia") : undefined} />
          </div>
        </div>

        <div className={`${sala.glass} pointer-events-auto flex flex-wrap items-center gap-3 px-3 py-2 text-sm lg:ml-auto lg:flex-nowrap`}>
          <button type="button" className={`${boton} lg:w-[220px]`} onClick={() => setPaletaAbierta(true)}>
            <span className={`flex-1 text-left ${sala.muted}`}>Buscar o ejecutar…</span><kbd className={tecla}>⌘K</kbd>
          </button>
          <button type="button" className={boton} aria-expanded={capasAbiertas} onPointerDown={(e) => e.stopPropagation()} onClick={() => setCapasAbiertas((abierta) => !abierta)}>
            Capas <kbd className={tecla}>L</kbd>
          </button>
          <button type="button" className={boton} aria-label="Atajos de teclado" onClick={() => setAyudaAbierta(true)}>?</button>
          <Link to="/panel/escenarios" className={`${sala.muted} underline`}>Mesa de escenarios</Link>
          {administra && <Link to="/panel/admin" className={`${sala.muted} underline`}>Administración</Link>}
          <Link to="/" className={`${sala.muted} underline`}>Mapa público</Link>
          <BotonTema />
          <details className="relative">
            <summary className={`cursor-pointer rounded-lg border ${sala.bordeFuerte} px-3 py-1.5`}>Tu cuenta</summary>
            <div className={`${sala.panel} ${sala.texto} absolute right-0 z-20 mt-2 w-[min(440px,90vw)] p-1 shadow-[var(--a-sombra)]`}>{children}</div>
          </details>
        </div>
      </header>

      <div role="group" aria-label="Vista del panel" className={`${sala.glass} absolute bottom-[calc(55dvh+0.75rem)] left-2 z-20 flex gap-1 p-1 lg:hidden`}>
        <button type="button" aria-pressed={movil === "bandeja"} className={segmento} onClick={() => setMovil("bandeja")}>Bandeja</button>
        <button type="button" aria-pressed={movil === "eventos"} className={segmento} onClick={() => setMovil("eventos")}>Eventos</button>
      </div>

      <section
        id="bandeja-de-reportes"
        aria-label="Bandeja de reportes"
        tabIndex={-1}
        className={`${sala.glass} absolute ${hojaMovil} z-10 ${movil === "bandeja" ? "flex" : "hidden"} flex-col overflow-hidden lg:inset-x-auto lg:bottom-4 lg:left-4 lg:top-[84px] lg:flex lg:h-auto lg:w-[360px]`}
      >
        <div className="flex shrink-0 items-center justify-between gap-2 px-3.5 pb-2 pt-3">
          <h2 className="m-0 text-[13px] font-semibold tracking-[0.02em] text-[var(--a-tenue)]">{enBandeja ? "Bandeja de reportes" : TITULO_VISTA[vista]}</h2>
          {revisa && enBandeja && <span className="text-xs text-[var(--a-tenue)]">Atajos activos</span>}
        </div>
        {revisa && (
          // Órdenes, Análisis and Lluvia stay reachable as a compact control until they move into the design 01 surfaces (D3, T58).
          <div role="tablist" aria-label="Vistas de la Sala" className="flex shrink-0 flex-wrap gap-1 px-2.5 pb-2">
            <button type="button" role="tab" aria-selected={vista === "bandeja"} className={vistaChip} onClick={() => setVista("bandeja")}>Bandeja</button>
            <button type="button" role="tab" aria-selected={vista === "ordenes"} className={vistaChip} onClick={() => setVista("ordenes")}>
              {observadas > 0 ? `Órdenes · ${observadas === 1 ? "1 observada" : `${observadas} observadas`}` : "Órdenes"}
            </button>
            <button type="button" role="tab" aria-selected={vista === "analisis"} className={vistaChip} onClick={() => setVista("analisis")}>Análisis</button>
            <button type="button" role="tab" aria-selected={vista === "lluvia"} className={vistaChip} onClick={() => setVista("lluvia")}>Lluvia</button>
          </div>
        )}
        {enBandeja && <BandejaPestanas pestanas={pestanas} activa={pestana} onCambiar={setPestana} panel="bandeja-cuerpo" />}

        <div
          id="bandeja-cuerpo"
          role={enBandeja ? "tabpanel" : undefined}
          aria-labelledby={enBandeja ? `bandeja-pestana-${pestana}` : undefined}
          className="min-h-0 flex-1 overflow-y-auto [scrollbar-width:thin]"
        >
          {conDetalle && (
            <section aria-label="Detalle del incidente" className={`${sala.panel} relative m-3 p-3 pt-10`}>
              <button type="button" aria-label="Cerrar detalle" className={`absolute right-2 top-2 grid size-8 place-items-center rounded-lg ${sala.muted} ${sala.hover}`} onClick={cerrarDetalle}>
                <span aria-hidden="true" className="text-lg leading-none">×</span>
              </button>
              {ordenSeleccionada && revisa ? (
                <OrdenDetalle
                  id={ordenSeleccionada}
                  cambio={s.cambioOrden?.id === ordenSeleccionada ? s.cambioOrden.n : 0}
                  onHecho={(mensaje) => { s.setAnuncio(mensaje); s.recargar(); }}
                  onAbrirIncidente={abrir}
                  onEjecuciones={setPuntosEjecucion}
                  onVerPunto={verPunto}
                />
              ) : seleccionado ? (
                <IncidenteDetalle
                  id={seleccionado}
                  roles={cuenta.roles}
                  catalogo={catalogo}
                  candidatos={candidatos}
                  cambio={s.cambio?.id === seleccionado ? s.cambio.n : 0}
                  onHecho={(mensaje) => { s.setAnuncio(mensaje); s.recargar(); }}
                  onTramosSugeridos={setSugeridos}
                  ordenAbierta={revisa ? ordenDeSeleccionado(seleccionado) : undefined}
                  onVerOrden={abrirOrden}
                />
              ) : null}
            </section>
          )}

          {servicioSeleccionado && !conDetalle && (
            <section aria-label="Detalle del servicio" className={`${sala.panel} relative m-3 grid gap-1.5 p-3 pt-9 text-xs`}>
              <button type="button" aria-label="Cerrar detalle de servicio" className="absolute right-2 top-2 grid size-8 place-items-center rounded-lg text-[var(--a-tenue)] hover:bg-[var(--a-hover)]" onClick={() => setServicioSeleccionado(null)}>
                <span aria-hidden="true" className="text-lg leading-none">×</span>
              </button>
              <span className="w-fit rounded-full border border-[var(--a-borde-fuerte)] bg-[var(--a-hover)] px-2 py-0.5 text-[11px] font-medium text-[var(--a-acento)]">
                {tiposServicio.find((t) => t.codigo === servicioSeleccionado.tipo)?.nombre ?? servicioSeleccionado.tipo}
              </span>
              <h3 className="m-0 text-sm font-semibold text-[var(--a-texto)]">{servicioSeleccionado.nombre ?? `${servicioSeleccionado.tipo} #${servicioSeleccionado.id}`}</h3>
              <p className="m-0 text-[var(--a-tenue)]">
                <strong>Dirección: </strong>
                {servicioSeleccionado.direccion || "Sin dirección registrada (a verificar)"}
              </p>
              {servicioSeleccionado.referenciaZona && <p className={`m-0 ${sala.muted}`}>Zona: {servicioSeleccionado.referenciaZona}</p>}
              {servicioSeleccionado.telefono && <p className={`m-0 ${sala.muted}`}>Teléfono: {servicioSeleccionado.telefono}</p>}
              {servicioSeleccionado.horario && <p className={`m-0 ${sala.muted}`}>Horario: {servicioSeleccionado.horario}</p>}
              <p className={`m-0 ${sala.dim}`}>
                Estado: {servicioSeleccionado.estadoOperativo ?? "PorVerificar"} · Origen: {servicioSeleccionado.origen ?? "OSM"}
                {servicioSeleccionado.verificadoManual ? " · Verificado manual" : ""}
              </p>
              {servicioSeleccionado.notas && <p className={`m-0 ${sala.muted}`}>{servicioSeleccionado.notas}</p>}
              {administra && (
                <div className="mt-1 flex gap-2">
                  <Link to="/panel/admin?tab=servicios" className="text-[var(--a-acento)] underline">Editar o actualizar dirección</Link>
                </div>
              )}
            </section>
          )}

          {vista === "ordenes" && revisa ? (
            <div className="grid gap-3 p-3"><OrdenesPanel version={s.version} seleccionada={ordenSeleccionada} onSeleccionar={abrirOrden} /></div>
          ) : vista === "lluvia" && revisa ? (
            <div className="grid gap-3 p-3"><LluviaPanel version={s.version} onVerPunto={verPunto} onHecho={(mensaje) => { s.setAnuncio(mensaje); s.recargar(); }} /></div>
          ) : vista === "analisis" && revisa ? (
            <div className="grid gap-3 p-3">
              <Suspense fallback={<p role="status" className={`m-0 text-sm ${sala.muted}`}>Cargando análisis…</p>}>
                <AnalisisPanel map={map} styleVersion={styleVersion} catalogo={catalogo} administra={administra} />
              </Suspense>
            </div>
          ) : (<>
          {pestana === "pendientes" && (<>
            {s.error && <BandejaError mensaje={s.error} onReintentar={s.recargar} />}
            {s.cargando && !s.bandeja && !s.error && <BandejaEsqueleto />}
            {conTarjeta && activo && (
              <BandejaTarjeta
                key={activo.id}
                incidente={activo}
                catalogo={catalogo}
                cambio={s.cambio?.id === activo.id ? s.cambio.n : 0}
                conectado={enVivo}
                ahora={hora.fecha}
                atajos={!paletaAbierta && !ayudaAbierta}
                onHecho={hechoEnTarjeta}
                onAviso={s.setAnuncio}
                onSiguiente={() => moverSeleccion(1)}
                onTramos={setSugeridos}
                eligiendo={eligiendoTarjeta}
                onEligiendo={elegirTarjeta}
                motor={motor.estado}
                avisoMapa={avisoMapa}
                toqueMapa={toque}
              />
            )}
            {s.bandeja && items.length === 0 && (
              <BandejaVacio
                titulo="Bandeja al día"
                texto="No hay reportes pendientes. Los nuevos reportes llegan acá en tiempo real."
                accion={{ etiqueta: validados.length === 1 ? "Ver 1 restricción vigente" : `Ver ${validados.length} restricciones vigentes`, onClick: () => setPestana("validados") }}
              />
            )}
            {items.length > 0 && (
              <BandejaLista items={items} total={s.bandeja?.total ?? items.length} actual={actualEnCola} nuevos={s.nuevos} ahora={hora.fecha} onSeleccionar={abrir} />
            )}
            {s.bandeja && items.length < s.bandeja.total && (
              <div className="px-3.5 pb-3"><button type="button" className={sala.secondary} onClick={() => void s.cargarMas()}>Cargar más</button></div>
            )}
          </>)}
          {pestana === "validados" && (
            <BandejaValidados incidentes={validados} ahora={hora.fecha} puedeResolver onAbrir={abrir} onHecho={(mensaje) => { s.setAnuncio(mensaje); s.recargar(); }} />
          )}
          {pestana === "duplicados" && revisa && (
            <BandejaDuplicados pares={s.duplicados} error={s.errorDuplicados} onReintentar={s.recargar} onHecho={hechoEnTarjeta} />
          )}
          <div className={`${sala.panel} m-3 p-3`}>
            <h2 className={`${sala.label} m-0 mb-2`}>Restricciones</h2>
            <RestriccionesResumen
              vigentes={s.vigentes}
              sinRemapear={s.sinRemapear}
              grafoNoDisponible={s.grafoNoDisponible}
              onAbrir={abrir}
              puedeRevalidar={revisa}
              remapeando={remapeo?.restriccion.idRestriccion ?? null}
              onRemapear={(restriccion) => { cerrarRemapeo(); setEligiendoTarjeta(false); setRemapeo({ restriccion, tramos: [] }); }}
              onHecho={revalidada}
              formularioRemapeo={remapeo && (
                <RemapearForm
                  key={remapeo.restriccion.idRestriccion}
                  restriccion={remapeo.restriccion}
                  tramos={remapeo.tramos}
                  onTramos={(tramos) => setRemapeo((previous) => previous && { ...previous, tramos })}
                  eligiendo={eligiendo}
                  onEligiendo={elegir}
                  motor={motor.estado}
                  avisoMapa={avisoMapa}
                  onGeometria={setGeometriaRemapeo}
                  onHecho={(mensaje) => revalidada(mensaje, remapeo.restriccion.idRestriccion)}
                  onCancelar={cerrarRemapeo}
                />
              )}
            />
          </div>
          </>)}
        </div>
      </section>

      <aside
        aria-label="Panel de eventos"
        className={`${sala.glass} absolute ${hojaMovil} z-10 ${movil === "eventos" ? "flex" : "hidden"} flex-col overflow-hidden lg:inset-x-auto lg:bottom-4 lg:right-4 lg:top-[84px] lg:flex lg:h-auto lg:w-[320px]`}
      >
        <div className="flex min-h-0 flex-1 flex-col p-3">
          <EventosEnVivo eventos={s.eventos} conexion={s.conexion} onAbrirIncidente={abrir} onAbrirOrden={revisa ? abrirOrden : undefined} />
        </div>
      </aside>

      <div className="absolute right-2 top-[136px] z-30 w-[min(340px,calc(100%-1rem))] lg:right-4 lg:top-[76px]">
        <CapasSala
          abierta={capasAbiertas}
          onCerrar={() => setCapasAbiertas(false)}
          visibles={capasVisibles}
          onCambiar={(grupo, visible) => setCapasVisibles((previas) => ({ ...previas, [grupo]: visible }))}
          grupos={revisa ? ["incidentes", "restricciones", "ordenes", "ejecuciones"] : ["incidentes", "restricciones"]}
          tiposServicio={tiposServicio}
          serviciosVisibles={serviciosVisibles}
          onCambiarServicio={(codigo, visible) => setServiciosVisibles((prev) => ({ ...prev, [codigo]: visible }))}
          onCambiarTodosServicios={(visible) => {
            const next: Record<string, boolean> = {};
            for (const t of tiposServicio) next[t.codigo] = visible;
            setServiciosVisibles(next);
          }}
        />
      </div>
      <PaletaComandos
        abierta={paletaAbierta}
        onCerrar={() => setPaletaAbierta(false)}
        incidentes={candidatos}
        ordenes={revisa ? s.ordenesAbiertas : null}
        acciones={acciones}
        onAbrirIncidente={abrir}
        onAbrirOrden={abrirOrden}
        onIrA={(lugar) => map?.easeTo({ center: [lugar.lon, lugar.lat], zoom: 16 })}
      />
      <AtajosSala abierta={ayudaAbierta} onCerrar={() => setAyudaAbierta(false)} />

      <ControlesMapaAlerta map={map} lib={lib} zoomInicio={12} onAviso={s.setAnuncio} className="absolute bottom-[calc(55dvh+1rem)] right-2 z-10 lg:bottom-[88px] lg:right-[352px]" />

      {lineaTiempo && (
        <div className={`${sala.glass} absolute bottom-4 left-[392px] right-[352px] z-10 hidden h-[112px] px-3.5 pb-2 pt-2.5 lg:block`}>{lineaTiempo}</div>
      )}
      <ul
        aria-label="Leyenda del mapa"
        className={
          `pointer-events-none absolute left-[392px] z-[9] m-0 hidden max-w-[680px] list-none flex-wrap gap-1.5 p-0 text-[11.5px] lg:flex ${lineaTiempo ? "bottom-[140px]" : "bottom-4"} ` +
          "[&>li]:pointer-events-auto [&>li]:rounded-full [&>li]:border [&>li]:border-[var(--a-borde)] [&>li]:bg-[var(--a-vidrio)] [&>li]:px-2.5 [&>li]:py-1 [&>li]:text-[var(--a-texto)]"
        }
      >
        <li className="flex items-center gap-2"><span aria-hidden="true" className="size-2.5 rounded-full" style={{ background: COLOR_ESTADO.Pendiente }} />Pendiente</li>
        <li className="flex items-center gap-2"><span aria-hidden="true" className="size-2.5 rounded-full" style={{ background: COLOR_ESTADO.Validado }} />Validado</li>
        <li className="flex items-center gap-2"><span aria-hidden="true" className="size-2.5 rounded-full" style={{ background: COLOR_ESTADO.Derivado }} />Derivado</li>
        <li className="flex items-center gap-2"><span aria-hidden="true" className="h-1 w-4 rounded" style={{ background: COLOR_SALA_BLOQUEO }} />Tramo bloqueado</li>
        <li className="flex items-center gap-2"><span aria-hidden="true" className="h-0 w-4 border-t-4 border-dashed" style={{ borderColor: COLOR_SALA_PENALIZACION }} />Tramo penalizado</li>
        <li className="flex items-center gap-2"><span aria-hidden="true" className="h-0 w-4 border-t-2 border-dashed" style={{ borderColor: COLOR_SALA_TRAMO_PROPUESTO }} />Tramo sugerido o elegido</li>
        {revisa && (
          <>
            <li className="flex items-center gap-2"><span aria-hidden="true" className="size-3 rounded-full border-[3px]" style={{ borderColor: COLOR_ORDEN_ABIERTA }} />Orden de cuadrilla abierta</li>
            <li className="flex items-center gap-2"><span aria-hidden="true" className="size-3 rounded-full border-[3px]" style={{ borderColor: COLOR_ORDEN_OBSERVADA }} />Orden observada: necesita atención</li>
            <li className="flex items-center gap-2"><span aria-hidden="true" className="size-2.5 rounded-full border-2 border-[var(--a-fondo)]" style={{ background: COLOR_EJECUCION }} />Punto GPS de una ejecución</li>
          </>
        )}
      </ul>

      <div className="pointer-events-none absolute inset-x-2 top-[136px] z-10 grid justify-items-center gap-2 lg:left-[392px] lg:right-[352px] lg:top-[84px] [&>*]:pointer-events-auto">
        {remapeo && eligiendo && (
          <p role="status" className={`${sala.glass} m-0 p-3 text-sm ${sala.acento}`}>Tocá el mapa para marcar o desmarcar tramos.</p>
        )}
        {mapError && <p role="alert" className={`${sala.glass} m-0 p-3 text-sm ${sala.peligroTexto}`}>{mapError}</p>}
      </div>

      <p
        role="status"
        aria-live="polite"
        className={`${sala.glass} absolute bottom-[calc(55dvh+3rem)] left-1/2 z-20 m-0 w-max max-w-[calc(100%-1rem)] -translate-x-1/2 px-4 py-2.5 text-sm ${sala.acento} empty:hidden lg:bottom-[76px] lg:left-[calc(50%+20px)] lg:max-w-[min(520px,calc(100%-760px))]`}
      >
        {s.anuncio}
      </p>
    </div>
  );
}
