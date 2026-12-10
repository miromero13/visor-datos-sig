import { lazy, Suspense, useCallback, useEffect, useMemo, useRef, useState, type ReactNode } from "react";
import { Link, useNavigate } from "react-router-dom";
import type { Map as GLMap, TransformStyleFunction } from "maplibre-gl";
import type { CuentaAlerta } from "@/Application/Services/alertaAuth";
import { getCatalogo, type CatalogoIncidentes } from "@/Application/Services/alertaPublic";
import {
  getServiciosPublicos,
  getTiposServicioPublicos,
  type ServicioPublicoApi,
  type TipoServicioCatalogoApi,
} from "@/Application/Services/alertaAnalisis";
import { CAPA_SUSCEPTIBILIDAD } from "@/Infrastructure/Maps/analisisLayers";
import { CAPAS_SERVICIOS_SALA } from "@/Infrastructure/Maps/salaCapasAnalisis";
import { ajustarEstiloOscuroSala } from "@/Infrastructure/Maps/salaEstiloOscuro";
import {
  ApiError, ROLES_REVISORES, buscarTramos, listarBandeja,
  type IncidenteEquipo, type RestriccionSinRemapear, type RestriccionVigente, type TramosGeoJson,
} from "@/Application/Services/alertaEquipo";
import { zoomTramosAreaHabilitado, type VistaTramosArea } from "@/Application/Services/alertaTramosArea";
import type { OrdenEquipo } from "@/Application/Services/alertaCuadrillas";
import { cargarAlertaCore } from "@/Infrastructure/Engine/alertaCore";
import { crearCacheGrafo } from "@/Infrastructure/Storage/grafoCache";
import { actualizarCapaTramosArea, buscarTramosEnPixel } from "@/Infrastructure/Maps/salaTramosArea";
import { useMotorSala, type DependenciasMotorSala } from "@/Presentation/Hooks/useMotorSala";
import { useBaseMap } from "@/Presentation/Hooks/useBaseMap";
import { useSala } from "@/Presentation/Hooks/useSala";
import { useTramosArea } from "@/Presentation/Hooks/useTramosArea";
import { useAtajosSala } from "@/Presentation/Hooks/useAtajosSala";
import { useAvisosSala } from "@/Presentation/Hooks/useAvisosSala";
import { useConexionHub } from "@/Presentation/Hooks/useConexionHub";
import { useEnvioDemorado, type EnvioDemorado } from "@/Presentation/Hooks/useEnvioDemorado";
import { useCuadrillasEnTurno } from "@/Presentation/Hooks/useCuadrillasEnTurno";
import { incidentesEn, restriccionesEn, useLineaTiempo } from "@/Presentation/Hooks/useLineaTiempo";
import { useAccesibilidadSala } from "@/Presentation/Hooks/useAccesibilidadSala";
import { LIMITES_BOLIVIA, ZOOM_MINIMO_BOLIVIA } from "@/Infrastructure/Maps/mapServer";
import { useTemaAlerta } from "@/Presentation/Hooks/useTemaAlerta";
import { estiloMapaDe, estiloTema } from "../temaAlerta";
import { BotonTema } from "../BotonTema";
import {
  CAPA_ORDENES, CAPA_SALA_PULSO, CAPA_SALA_SIMBOLOS, COLOR_SALA_ACENTO, COLOR_SALA_BLOQUEO,
  aplicarVisibilidadSala, dibujarEjecucionesSala, dibujarIncidentesSimbolosSala, dibujarOrdenesSala, dibujarRestriccionesSala, dibujarTramosPropuestos,
  type CapaPanelSala,
} from "@/Infrastructure/Maps/alertaLayers";
import { AnimacionesSala, prefiereMovimientoReducido } from "@/Infrastructure/Maps/salaSimbolosAnimacion";
import type { EventoOperacion } from "@/Infrastructure/Realtime/operacionHub";
import { AtajosSala } from "./AtajosSala";
import { CapasSala } from "./CapasSala";
import { EventosEnVivo } from "./EventosEnVivo";
import { PaletaComandos, type AccionPaleta, type CallePaleta, type RestriccionPaleta, type ServicioPaleta } from "./PaletaComandos";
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
import { PronosticoLluvia } from "./Lluvia/PronosticoLluvia";
import { OrdenesPreventivasModal } from "./Lluvia/OrdenesPreventivasModal";
import { OrdenDetalle, type PuntoEjecucion } from "./OrdenDetalle";
import { OrdenesPanel } from "./OrdenesPanel";
import { RemapearForm } from "./RemapearForm";
import { RestriccionesResumen } from "./RestriccionesResumen";
import { IndicadorEnVivo } from "./Conexion/IndicadorEnVivo";
import { BannerDesconexion } from "./Conexion/BannerDesconexion";
import { AvisosSala } from "./Avisos/AvisosSala";
import { TooltipTramo } from "./Mapa/TooltipTramo";
import { useTooltipTramo } from "./Mapa/useTooltipTramo";
import { CAPA_TRAMOS_ELEGIDOS, dibujarTramosElegidos, infoDeTramoArea, separarTramosTarjeta } from "./Mapa/tramosTarjetaMapa";
import { useTecladoMapa } from "./Mapa/useTecladoMapa";
import { LeyendaSala, type ServicioLeyenda } from "./Mapa/LeyendaSala";
import { etiquetasCapasSala } from "./Mapa/capasSala";
import { CAPAS_ANALISIS_RAPIDO, SERVICIO_ACCESIBILIDAD, type CapaAnalisisRapido, type DibujoAnalisisSala } from "./Mapa/capasAnalisisSala";
import { useAnalisisMapaSala, useConsultaAnalisisSala } from "./Mapa/useAnalisisMapaSala";
import { CuadrillasEnTurno } from "./Cuadrillas/CuadrillasEnTurno";
import { useMarcadoresCuadrillas } from "./Cuadrillas/useMarcadoresCuadrillas";
import { LineaTiempoSala } from "./LineaTiempo/LineaTiempoSala";
import { sala } from "./salaStyles";

const AnalisisPanel = lazy(() => import("./AnalisisPanel"));

type Vista = "bandeja" | "ordenes" | "analisis" | "lluvia";
const TITULO_VISTA: Record<Vista, string> = { bandeja: "Bandeja de reportes", ordenes: "Órdenes de cuadrilla", analisis: "Análisis espacial", lluvia: "Lluvia: elementos priorizados" };
const HORA_SANTA_CRUZ = new Intl.DateTimeFormat("es-BO", { hour: "2-digit", minute: "2-digit", hourCycle: "h23", timeZone: "America/La_Paz" });
/** D15 (plan phase 16): initial framing of the whole city between the floating panels, including Plan 3000. */
export const VISTA_CIUDAD_SALA = { center: [-63.168, -17.792] as [number, number], zoom: 11.4 };
/** Camera padding so `easeTo` centres in the map area the floating panels leave visible (design 01). */
const PADDING_ESCRITORIO = { left: 392, right: 352, top: 84, bottom: 76 };
const ESCRITORIO = "(min-width: 1024px)";
/** States the palette «Otros reportes» browses (the map and the inbox already have the others). */
const ESTADOS_OTROS = ["Resuelto", "Expirado", "Rechazado", "Fusionado"];
const CAPAS_INICIALES: Partial<Record<CapaPanelSala, boolean>> = { reportes: true, restricciones: true, cuadrillas: true };
/** D6 (plan phase 17): only the Sala's dark basemap gets stronger roads and neighbourhood labels; bright passes through. */
const ESTILO_SALA: TransformStyleFunction = (_previo, siguiente) => ajustarEstiloOscuroSala(siguiente);
const VERBO_FALLO = { validar: "validar", rechazar: "rechazar", fusionar: "fusionar" } as const;
const DESHECHO = { validar: "Validación", rechazar: "Rechazo", fusionar: "Fusión" } as const;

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

/** Bounds of a set of lines, for `fitBounds`. */
function limites(lineas: GeoJSON.Position[][]): [[number, number], [number, number]] | null {
  const puntos = lineas.flat();
  if (!puntos.length) return null;
  const lons = puntos.map((p) => p[0]);
  const lats = puntos.map((p) => p[1]);
  return [[Math.min(...lons), Math.min(...lats)], [Math.max(...lons), Math.max(...lats)]];
}

/**
 * Sala de situación of `/panel` (PT-21, design 01): live inbox and map in sync, incident detail and the review
 * actions, restrictions drawn on their segments and the re-validation of the ones a graph reload could not re-map.
 * `children` is the account box (session, local link, account deletion). `dependenciasMotor` loads alerta-core in
 * WebAssembly when someone picks segments on the map or after a validation (accessibility recompute). The left panel is the
 * «Bandeja de reportes» (T53); T58 wires the modules of T54 and the data of S30: the hub state, the 8 s delayed send with
 * «Deshacer» (D2), the events seeded from the last 6 h (C5), the 6 h timeline (C6), the crews on shift (C7) and the former
 * Órdenes, Análisis and Lluvia tabs inside the artboard surfaces (D3). `conectado` (default true) can also block validation.
 */
export function SalaDeSituacion({ cuenta, children, dependenciasMotor, conectado = true }: {
  cuenta: CuentaAlerta;
  children?: ReactNode;
  dependenciasMotor?: DependenciasMotorSala;
  conectado?: boolean;
}) {
  const revisa = cuenta.roles.some((rol) => ROLES_REVISORES.includes(rol));
  const administra = cuenta.roles.includes("Administrador");
  const alEventoRef = useRef<(nombre: EventoOperacion, payload: unknown) => void>(() => {});
  const s = useSala({ ordenes: revisa, duplicados: revisa, historial: revisa, alEvento: (nombre, payload) => alEventoRef.current(nombre, payload) });
  const hub = useConexionHub();
  const avisos = useAvisosSala();
  const crews = useCuadrillasEnTurno({ activo: revisa, version: s.version });
  const linea = useLineaTiempo({ activo: revisa, version: s.version });
  const enVivo = linea.enVivo;
  const [vista, setVista] = useState<Vista>("bandeja");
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
  /** Last street clicked on the map for the active report card (phase 12) and settled street-level viewport. */
  const [toque, setToque] = useState<ToqueMapa | null>(null);
  const [vistaMapa, setVistaMapa] = useState<VistaTramosArea | null>(null);
  const tramosArea = useTramosArea(enVivo ? vistaMapa : null);
  const versionArea = tramosArea.area ? `${tramosArea.area.idInstantanea}:${tramosArea.area.idArchivoGrafo}` : null;
  const conTarjetaRef = useRef(false);
  const validarActualRef = useRef<(() => void) | null>(null);
  const [movil, setMovil] = useState<"bandeja" | "eventos">("bandeja");
  const [paletaAbierta, setPaletaAbierta] = useState(false);
  const [capasAbiertas, setCapasAbiertas] = useState(false);
  const [ayudaAbierta, setAyudaAbierta] = useState(false);
  const [pronosticoAbierto, setPronosticoAbierto] = useState(false);
  const [preventivasAbierto, setPreventivasAbierto] = useState(false);
  const [capas, setCapas] = useState<Partial<Record<CapaPanelSala, boolean>>>(CAPAS_INICIALES);
  const [detalleAnalisis, setDetalleAnalisis] = useState<DibujoAnalisisSala | null>(null);
  const [tiposServicio, setTiposServicio] = useState<TipoServicioCatalogoApi[]>([]);
  const [serviciosVisibles, setServiciosVisibles] = useState<Record<string, boolean>>({});
  const [serviciosMapa, setServiciosMapa] = useState<ServicioPublicoApi[]>([]);
  const [servicioSeleccionado, setServicioSeleccionado] = useState<ServicioPublicoApi | null>(null);
  const [serviciosPaleta, setServiciosPaleta] = useState<ServicioPaleta[]>([]);
  const [otrosReportes, setOtrosReportes] = useState<IncidenteEquipo[]>([]);
  const [hospitales, setHospitales] = useState<Array<{ lat: number; lon: number }> | null>(null);
  const [erroresEnvio, setErroresEnvio] = useState<Record<string, { envio: EnvioDemorado; mensaje: string }>>({});
  // A response may direct the camera only while the operator is still in the same review context.
  const contextoTriaje = useRef(0);
  const intentos = useRef(new Map<string, { contexto: number; reintento: boolean; siguiente?: string }>());
  const [vueloTriaje, setVueloTriaje] = useState<{ incidente: IncidenteEquipo; contexto: number } | null>(null);
  const serviciosMapaRef = useRef<ServicioPublicoApi[]>([]);
  serviciosMapaRef.current = serviciosMapa;
  const navigate = useNavigate();
  const hora = useHoraSantaCruz();
  const { tema } = useTemaAlerta();
  const [deps] = useState<DependenciasMotorSala>(() => dependenciasMotor ?? { cargarMotor: cargarAlertaCore, cache: crearCacheGrafo() });
  const motor = useMotorSala(deps);
  const containerRef = useRef<HTMLDivElement>(null);
  const mapRef = useRef<GLMap | null>(null);
  const animaciones = useRef<AnimacionesSala | null>(null);
  const enVivoRef = useRef(enVivo);
  enVivoRef.current = enVivo;
  const { map, lib, error: mapError, styleVersion } = useBaseMap(containerRef, {
    center: VISTA_CIUDAD_SALA.center,
    zoom: VISTA_CIUDAD_SALA.zoom,
    // Both styles come from the self-hosted map server; the overlays are drawn again on every `styleVersion`.
    theme: estiloMapaDe(tema),
    maxBounds: LIMITES_BOLIVIA,
    minZoom: ZOOM_MINIMO_BOLIVIA,
    transformStyle: ESTILO_SALA,
    // The Sala shows the mandatory attribution once, itself (the style's and the custom one repeated it).
    attributionControl: false,
    onClick: (point, screen) => {
      // While the timeline replays the past every action pauses, map picks included (plan phase 3).
      if (!enVivoRef.current) return;
      if (remapeo && eligiendo) {
        if (motor.estado.estado !== "listo") return;
        const ajuste = motor.estado.motor.ajustar(point);
        if (!ajuste) { setAvisoMapa("No hay un tramo a menos de 50 m de donde tocaste."); return; }
        setAvisoMapa("");
        const { tramos } = remapeo;
        setRemapeo({ ...remapeo, tramos: tramos.includes(ajuste.idTramo) ? tramos.filter((t) => t !== ajuste.idTramo) : [...tramos, ajuste.idTramo] });
        return;
      }
      const actual = mapRef.current;
      // Only layers that exist: MapLibre answers nothing at all when one of the requested layers is missing.
      const capasClic = [CAPA_SALA_SIMBOLOS, CAPA_SALA_PULSO, CAPA_ORDENES, ...CAPAS_SERVICIOS_SALA].filter((id) => !actual?.getLayer || actual.getLayer(id));
      const hits = actual?.queryRenderedFeatures([screen.x, screen.y], { layers: capasClic }) ?? [];
      // An incident point wins over the ring of its order, service markers, or any street below it.
      const hit = hits.find((h) => h.layer?.id === CAPA_SALA_SIMBOLOS || h.layer?.id === CAPA_SALA_PULSO)
        ?? hits.find((h) => h.layer?.id === CAPA_ORDENES)
        ?? hits[0];
      if (hit?.properties?.id) {
        if ((CAPAS_SERVICIOS_SALA as readonly string[]).includes(hit.layer?.id ?? "")) {
          const encontrado = serviciosMapaRef.current.find((sv) => sv.id === String(hit.properties?.id));
          if (encontrado) {
            contextoTriaje.current++;
            setSeleccionado(null);
            setOrdenSeleccionada(null);
            setServicioSeleccionado(encontrado);
          }
          return;
        }
        contextoTriaje.current++;
        setServicioSeleccionado(null);
        if (hit.layer?.id === CAPA_ORDENES) { setOrdenSeleccionada(String(hit.properties.id)); return; }
        setOrdenSeleccionada(null);
        setSeleccionado(String(hit.properties.id));
        return;
      }
      if (!actual) return;
      // P12: without an active pending card, clicking a restricted segment opens the «Validados» tab.
      if (!conTarjetaRef.current) {
        const capasRestriccion = ["sala-restricciones-line", "sala-restricciones-penalizadas-line"].filter((id) => !actual.getLayer || actual.getLayer(id));
        const hitRestriccion = capasRestriccion.length
          ? actual.queryRenderedFeatures([screen.x, screen.y], { layers: capasRestriccion }).find((h) => typeof h.properties?.idTramo === "number")
          : undefined;
        if (hitRestriccion) {
          contextoTriaje.current++;
          setVista("bandeja");
          setPestana("validados");
          setSeleccionado(null);
          setOrdenSeleccionada(null);
          setServicioSeleccionado(null);
        }
        return;
      }
      // Phase 12: direct click on any street adds or removes it from the active report card.
      const tramoHit = buscarTramosEnPixel(actual, screen)[0];
      if (tramoHit) {
        setAvisoMapa("");
        const info = infoDeTramoArea(tramoHit.tramo);
        setToque((previo) => ({
          n: (previo?.n ?? 0) + 1,
          idTramo: tramoHit.tramo.id,
          lineas: [tramoHit.tramo.geometry.coordinates],
          nombre: info.nombre,
          barrio: info.barrio,
          longitudM: info.longitudM,
          indice: info.indiceSusceptibilidad,
          nivel: info.nivelSusceptibilidad,
        }));
        return;
      }
      if (!zoomTramosAreaHabilitado(actual.getZoom())) {
        setAvisoMapa("Acercá el mapa para sumar o quitar calles con un clic.");
      }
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

  // Settled street-level viewport for the invisible hit layer (`GET /api/tramos/area`, phase 12).
  useEffect(() => {
    if (!map) return;
    const alMover = () => {
      const b = map.getBounds?.();
      const zoom = map.getZoom?.();
      if (!b || typeof zoom !== "number" || !Number.isFinite(zoom)) return;
      setVistaMapa({ zoom, bbox: [b.getWest(), b.getSouth(), b.getEast(), b.getNorth()] });
    };
    map.on("moveend", alMover);
    return () => { map.off("moveend", alMover); };
  }, [map]);

  useEffect(() => {
    if (!map) return;
    actualizarCapaTramosArea(map, enVivo ? tramosArea.area : null);
  }, [map, tramosArea.area, enVivo, styleVersion]);
  useEffect(() => () => { if (map) actualizarCapaTramosArea(map, null); }, [map]);

  // Map animations of design 01 (pulse, drop, flash, draw-in); nothing moves with reduced motion.
  useEffect(() => {
    if (!map) return;
    const anim = new AnimacionesSala(map, { movimientoReducido: () => prefiereMovimientoReducido() || typeof requestAnimationFrame !== "function" });
    animaciones.current = anim;
    return () => { anim.detener(); animaciones.current = null; };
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

  // Service catalog colours, stable between renders so the map is redrawn only when they change.
  const coloresServicios = useMemo(() => Object.fromEntries(tiposServicio.map((t) => [t.codigo, t.colorHex])), [tiposServicio]);

  /* ---------- delayed send with «Deshacer» (D2) ---------- */
  const envios = useEnvioDemorado({
    avisar: avisos.avisar,
    cerrar: avisos.cerrar,
    alHecho: (envio) => {
      const intento = intentos.current.get(envio.idIncidente);
      intentos.current.delete(envio.idIncidente);
      if (enVivo && intento?.reintento && intento.contexto === contextoTriaje.current) {
        avanzarTriaje(envio.idIncidente, true, intento.siguiente);
      }
      s.quitarDeBandeja(envio.idIncidente);
      setErroresEnvio(({ [envio.idIncidente]: _quitado, ...resto }) => resto);
      s.setAnuncio(envio.hecho);
      if (envio.accion === "validar") pedirAccesibilidad();
      s.recargar();
    },
    alFallar: (envio, mensaje) => {
      const intento = intentos.current.get(envio.idIncidente);
      intentos.current.delete(envio.idIncidente);
      setErroresEnvio((previos) => ({ ...previos, [envio.idIncidente]: { envio, mensaje } }));
      s.setAnuncio(`No se pudo ${VERBO_FALLO[envio.accion]} ${envio.codigo}.`);
      if (enVivo && intento?.contexto === contextoTriaje.current) volverAlReporte(envio.idIncidente);
    },
    alDeshacer: (envio) => {
      intentos.current.delete(envio.idIncidente);
      s.setAnuncio(`${DESHECHO[envio.accion]} de ${envio.codigo} deshech${envio.accion === "rechazar" ? "o" : "a"}.`);
      if (enVivo) volverAlReporte(envio.idIncidente);
    },
  });
  const ocultos = envios.ocultos;

  const nombreTipo = useCallback((idTipo: number) => (catalogo?.categorias ?? []).flatMap((c) => c.tipos).find((t) => t.idTipo === idTipo)?.nombre ?? null, [catalogo]);

  // One effect, in drawing order: segment lines below the incident symbols. While replaying, the past of the timeline.
  const momento = !enVivo && linea.datos && linea.instante ? { datos: linea.datos, instante: linea.instante } : null;
  useEffect(() => {
    if (!map) return;
    if (momento) {
      dibujarRestriccionesSala(map, restriccionesEn(momento.datos, momento.instante).map((r) => ({ idTramo: r.id, tipo: r.tipo, geometria: r.geometria })));
      dibujarTramosPropuestos(map, "sugeridos", null);
      dibujarTramosElegidos(map, null);
      dibujarTramosPropuestos(map, "remapeo", null);
      dibujarOrdenesSala(map, [], null);
      dibujarIncidentesSimbolosSala(map, incidentesEn(momento.datos, momento.instante).map((i) => ({ id: i.id, lat: i.lat, lon: i.lon, estado: "Historico", tipo: nombreTipo(i.idTipo) })), null);
      dibujarEjecucionesSala(map, null);
    } else {
      const { elegidos, sugeridos: sugeridosPendientes } = separarTramosTarjeta(sugeridos);
      dibujarRestriccionesSala(map, s.vigentes ?? []);
      dibujarTramosPropuestos(map, "sugeridos", sugeridosPendientes);
      dibujarTramosElegidos(map, elegidos);
      dibujarTramosPropuestos(map, "remapeo", remapeo ? geometriaRemapeo : null);
      dibujarOrdenesSala(map, s.ordenesAbiertas ?? [], ordenSeleccionada);
      dibujarIncidentesSimbolosSala(map, s.mapa.filter((i) => !ocultos.includes(i.id)), seleccionado);
      dibujarEjecucionesSala(map, ordenSeleccionada ? puntosEjecucion : null);
    }
    animaciones.current?.iniciarPulso();
    aplicarVisibilidadSala(map, { incidentes: capas.reportes !== false, restricciones: capas.restricciones !== false, ordenes: capas.cuadrillas !== false, ejecuciones: capas.cuadrillas !== false });
  }, [map, s.mapa, s.vigentes, s.ordenesAbiertas, seleccionado, sugeridos, remapeo, geometriaRemapeo, ordenSeleccionada, puntosEjecucion, capas, styleVersion, momento?.datos, momento?.instante?.getTime(), ocultos, nombreTipo]);

  // A restriction that just appeared is drawn in (design 01 `restrin`); not on the first load.
  const vigentesPrevias = useRef<Set<number> | null>(null);
  useEffect(() => {
    if (!s.vigentes) return;
    const previas = vigentesPrevias.current;
    vigentesPrevias.current = new Set(s.vigentes.map((r) => r.idTramo));
    if (!previas || !enVivo) return;
    const nuevas = s.vigentes.filter((r) => !previas.has(r.idTramo));
    if (nuevas.length) animaciones.current?.dibujarRestricciones(nuevas);
  }, [s.vigentes, enVivo]);

  // Hub events the Sala reacts to beyond its lists: crew positions (C7) and the drop of a new report.
  alEventoRef.current = (nombre, payload) => {
    if (nombre === "PosicionCuadrillaActualizada" || nombre === "TurnoCuadrillaTerminado") crews.aplicarEvento(nombre, payload);
    if (nombre === "IncidenteReportado") {
      const id = (payload as { incidente?: { id?: string } } | null)?.incidente?.id;
      if (id && enVivoRef.current) window.setTimeout(() => animaciones.current?.caida(id), 0);
    }
  };

  // Someone else re-validated the restriction being re-mapped (hub → reload): close the form and say so.
  useEffect(() => {
    if (!remapeo || !s.sinRemapear || s.sinRemapear.some((r) => r.idRestriccion === remapeo.restriccion.idRestriccion)) return;
    s.setAnuncio(`Otra persona ya re-validó la restricción del tramo ${remapeo.restriccion.idTramo}.`);
    cerrarRemapeo();
    // Only a new list decides it.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [s.sinRemapear]);

  /* ---------- accessibility recompute after validating or resolving (T54 module, plan phase 1 item 15) ---------- */
  const accesibilidadPendiente = useRef(false);
  const accesibilidad = useAccesibilidadSala({ motor: motor.estado.estado === "listo" ? motor.estado.motor : null, servicios: hospitales });
  const pedirAccesibilidad = () => {
    accesibilidadPendiente.current = true;
    void motor.cargar();
    if (hospitales === null) {
      getServiciosPublicos({ tipos: [SERVICIO_ACCESIBILIDAD] })
        .then((r) => setHospitales((r.items ?? []).map((h) => ({ lat: h.lat, lon: h.lon }))))
        .catch(() => setHospitales([]));
    }
  };
  useEffect(() => {
    if (!accesibilidadPendiente.current || !s.vigentes) return;
    if (motor.estado.estado === "error" || (hospitales && hospitales.length === 0)) { accesibilidadPendiente.current = false; return; }
    if (motor.estado.estado !== "listo" || !hospitales) return;
    accesibilidadPendiente.current = false;
    const r = accesibilidad.recalcular(s.vigentes);
    if (r) s.agregarEvento({ grupo: "restricciones", titulo: "Accesibilidad recalculada", detalle: r.texto.replace(/^Accesibilidad a hospitales recalculada: /, ""), idIncidente: null, idOrden: null });
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [s.vigentes, motor.estado, hospitales]);

  function volverAlReporte(id: string | null) {
    contextoTriaje.current++;
    setVista("bandeja");
    setPestana("pendientes");
    setOrdenSeleccionada(null);
    setServicioSeleccionado(null);
    setSeleccionado(id);
  }

  function avanzarTriaje(id: string, volar: boolean, respaldo?: string) {
    // Use the inbox order before removing the source; wrap just like J/K, skipping staged reports.
    const cola = s.bandeja?.items ?? [];
    const actual = cola.findIndex((i) => i.id === id);
    const disponibles = (actual === -1 ? cola : [...cola.slice(actual + 1), ...cola.slice(0, actual)])
      .filter((i) => i.estado === "Pendiente" && !ocultos.includes(i.id));
    // A hub refresh may already have removed the retried report before its response arrives.
    const siguiente = (actual === -1 ? disponibles.find((i) => i.id === respaldo) : undefined) ?? disponibles[0];
    volverAlReporte(siguiente?.id ?? null);
    if (volar && siguiente) setVueloTriaje({ incidente: siguiente, contexto: contextoTriaje.current });
    return siguiente?.id;
  }

  function programar(envio: EnvioDemorado, reintento = false) {
    const id = envio.idIncidente;
    if (!enVivo || intentos.current.has(id) || (envio.accion === "validar" && !puedeValidar)) return;
    setErroresEnvio(({ [id]: _quitado, ...resto }) => resto);
    const item = s.mapa.find((i) => i.id === id) ?? s.bandeja?.items.find((i) => i.id === id);
    if (item) animaciones.current?.destello(item.lat, item.lon, envio.accion === "validar" ? COLOR_SALA_BLOQUEO : COLOR_SALA_ACENTO);
    const siguiente = idActivo === id ? avanzarTriaje(id, !reintento) : undefined;
    intentos.current.set(id, { contexto: contextoTriaje.current, reintento, siguiente });
    envios.programar(envio);
  }

  useEffect(() => {
    if (!vueloTriaje) return;
    if (!enVivo || vueloTriaje.contexto !== contextoTriaje.current) { setVueloTriaje(null); return; }
    if (!map) return;
    const { lon, lat } = vueloTriaje.incidente;
    const destino = { center: [lon, lat] as [number, number], zoom: 17 };
    if (prefiereMovimientoReducido()) map.jumpTo(destino);
    else map.flyTo(destino);
    setVueloTriaje(null);
  }, [map, enVivo, vueloTriaje]);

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

  const items = (s.bandeja?.items ?? []).filter((item) => !ocultos.includes(item.id));
  const totalPendientes = s.bandeja ? Math.max(0, s.bandeja.total - (s.bandeja.items.length - items.length)) : null;
  const candidatos = [...s.mapa, ...items.filter((item) => !s.mapa.some((m) => m.id === item.id)), ...otrosReportes.filter((o) => !s.mapa.some((m) => m.id === o.id) && !items.some((i) => i.id === o.id))];

  const abrir = (id: string) => {
    contextoTriaje.current++;
    setOrdenSeleccionada(null);
    setSeleccionado(id);
    const item = candidatos.find((candidate) => candidate.id === id);
    // A pending report opens on the active card of «Pendientes».
    if (revisa && item?.estado === "Pendiente") { setVista("bandeja"); setPestana("pendientes"); }
    if (map && item) {
      map.easeTo({ center: [item.lon, item.lat] });
      animaciones.current?.destello(item.lat, item.lon);
    }
  };

  const abrirOrden = (id: string) => {
    contextoTriaje.current++;
    setOrdenSeleccionada(id);
    const orden = s.ordenesAbiertas?.find((candidate) => candidate.id === id);
    if (map && orden?.incidente) map.easeTo({ center: [orden.incidente.lon, orden.incidente.lat] });
  };
  const cerrarDetalle = () => {
    contextoTriaje.current++;
    setSeleccionado(null);
    setOrdenSeleccionada(null);
    setServicioSeleccionado(null);
  };
  const verPunto = (lat: number, lon: number) => map?.easeTo({ center: [lon, lat], zoom: 17 });
  const centrar = () => map?.easeTo({ center: VISTA_CIUDAD_SALA.center, zoom: VISTA_CIUDAD_SALA.zoom });
  const verCuadrilla = (c: { lat?: number | null; lon?: number | null; estadoAhora?: string; estado?: string | null }) => {
    if (!map || typeof c.lat !== "number" || typeof c.lon !== "number") return;
    contextoTriaje.current++;
    map.easeTo({ center: [c.lon, c.lat], zoom: 16 });
    animaciones.current?.destello(c.lat, c.lon, (c.estadoAhora ?? c.estado) === "SinConexion" ? "#f5b04a" : "#e7edf3");
  };
  const verLineas = (lineas: GeoJSON.Position[][]) => {
    contextoTriaje.current++;
    const caja = limites(lineas);
    if (map && caja) map.fitBounds(caja, { padding: 80, maxZoom: 17 });
  };
  const ordenDeSeleccionado = (id: string) => s.ordenesAbiertas?.find((o) => o.incidente?.id === id) ?? null;

  const validados = s.mapa.filter((item) => item.estado === "Validado" || item.estado === "Derivado");
  const elegido = seleccionado ? candidatos.find((item) => item.id === seleccionado) ?? null : null;
  const elegidoPendiente = elegido?.estado === "Pendiente" && !ocultos.includes(elegido.id);
  // Reviewers work a pending report on the active card; anything else (or a crew member) opens the full detail.
  const conDetalle = (ordenSeleccionada && revisa) || (seleccionado && !(revisa && elegidoPendiente) && !ocultos.includes(seleccionado));
  const activo = revisa ? (elegidoPendiente ? elegido : items.find((item) => item.estado === "Pendiente") ?? null) : null;
  const enBandeja = !revisa || vista === "bandeja";
  const conTarjeta = !!activo && enBandeja && pestana === "pendientes" && !conDetalle;
  conTarjetaRef.current = conTarjeta;
  const puedeValidar = conectado && hub.estado === "conectado";
  const actualEnCola = conTarjeta ? activo?.id ?? null : seleccionado;
  const pares = s.duplicados ? s.duplicados.filter((p) => !ocultos.includes(p.a.id) && !ocultos.includes(p.b.id)) : null;

  // Map notice belongs to one card: a new active report starts clean.
  const idActivo = conTarjeta ? activo?.id : undefined;
  const errorActivo = idActivo ? erroresEnvio[idActivo] : undefined;
  useEffect(() => { setAvisoMapa(""); }, [idActivo]);
  useEffect(() => {
    if (!enVivo) {
      contextoTriaje.current++;
      setEligiendo(false);
    }
  }, [enVivo]);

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
  const hechoResolver = (mensaje: string) => { s.setAnuncio(mensaje); pedirAccesibilidad(); s.recargar(); };
  const irAVista = (v: Vista) => { setVista(v); cerrarDetalle(); };
  const cambiarPestana = (p: PestanaBandeja) => { contextoTriaje.current++; setPestana(p); };
  useAtajosSala({
    siguiente: () => { if (enVivo) moverSeleccion(1); },
    anterior: () => { if (enVivo) moverSeleccion(-1); },
    cerrar: () => {
      if (capasAbiertas) setCapasAbiertas(false);
      else if (pronosticoAbierto) setPronosticoAbierto(false);
      else cerrarDetalle();
    },
    // 1–4 choose the duration on the active report card (design 01).
    vista: () => {},
    capas: () => setCapasAbiertas((abierta) => !abierta),
    ayuda: () => setAyudaAbierta(true),
    paleta: () => setPaletaAbierta(true),
    enVivo: linea.volverEnVivo,
  });

  /* ---------- layers panel (D3: analysis layers live here; T66: Sala styles, one drawing owner) ---------- */
  const serviciosActivos = Object.values(serviciosVisibles).some(Boolean);
  const visiblesPanel: Partial<Record<CapaPanelSala, boolean>> = { ...capas, servicios: serviciosActivos };
  const cambiarCapa = (capa: CapaPanelSala, visible: boolean) => {
    if (capa === "servicios") {
      const todos: Record<string, boolean> = {};
      for (const t of tiposServicio) todos[t.codigo] = visible;
      setServiciosVisibles(todos);
      return;
    }
    setCapas((previas) => ({ ...previas, [capa]: visible }));
  };
  // A failed quick layer switches itself off and keeps its error on the row.
  const desactivarCapa = useCallback((capa: CapaAnalisisRapido) => setCapas((previas) => ({ ...previas, [capa]: false })), []);
  const consultaAccesibilidad = useConsultaAnalisisSala(map, "accesibilidad", Boolean(capas.accesibilidad), desactivarCapa);
  const consultaConcentracion = useConsultaAnalisisSala(map, "concentracion", Boolean(capas.concentracion), desactivarCapa);
  const consultaSusceptibilidad = useConsultaAnalisisSala(map, "susceptibilidad", Boolean(capas.susceptibilidad), desactivarCapa);
  const notasAnalisis = useAnalisisMapaSala({
    map, styleVersion,
    accesibilidad: consultaAccesibilidad.dibujo, concentracion: consultaConcentracion.dibujo, susceptibilidad: consultaSusceptibilidad.dibujo,
    detalle: detalleAnalisis, servicios: serviciosMapa, coloresServicios,
  });
  const consultasAnalisis = { accesibilidad: consultaAccesibilidad, concentracion: consultaConcentracion, susceptibilidad: consultaSusceptibilidad };
  const estadosCapas: Partial<Record<CapaPanelSala, { cargando?: boolean; error?: string; nota?: string | null }>> = Object.fromEntries(
    CAPAS_ANALISIS_RAPIDO.map((capa) => {
      const { cargando, error, nota } = consultasAnalisis[capa];
      return [capa, { cargando, error, nota: nota ?? notasAnalisis[capa] ?? null }];
    }),
  );
  // The legend follows what is drawn: a quick layer, or the detailed analysis result with the same classes.
  const visiblesLeyenda: Partial<Record<CapaPanelSala, boolean>> = {
    ...visiblesPanel,
    ...(detalleAnalisis && detalleAnalisis.capa !== "cobertura" && detalleAnalisis.modo !== "diferencia" ? { [detalleAnalisis.capa]: true } : {}),
  };
  const serviciosLeyenda: ServicioLeyenda[] = tiposServicio
    .filter((t) => serviciosVisibles[t.codigo])
    .map((t) => ({ codigo: t.codigo, nombre: t.nombre, colorHex: t.colorHex }));
  const etiquetasCapas = etiquetasCapasSala().filter((c) => revisa || !["cuadrillas", "susceptibilidad", "concentracion", "accesibilidad"].includes(c.capa));

  /* ---------- crews on shift (C7) ---------- */
  useMarcadoresCuadrillas({ map, lib, cuadrillas: crews.cuadrillas, visible: revisa && enVivo && capas.cuadrillas !== false, onElegir: verCuadrilla });

  /* ---------- palette data, loaded when it opens ---------- */
  useEffect(() => {
    if (!paletaAbierta) return;
    let vigente = true;
    listarBandeja({ estados: ESTADOS_OTROS, pageSize: 200 })
      .then((r) => { if (vigente) setOtrosReportes(r.items); })
      .catch(() => { /* «Otros reportes» keeps what it had */ });
    if (!serviciosPaleta.length)
      getServiciosPublicos()
        .then((r) => { if (vigente) setServiciosPaleta((r.items ?? []).map((v) => ({ id: v.id, nombre: v.nombre ?? v.tipo, tipo: tiposServicio.find((t) => t.codigo === v.tipo)?.nombre ?? v.tipo, lat: v.lat, lon: v.lon }))); })
        .catch(() => { /* the «Servicios» group stays empty */ });
    return () => { vigente = false; };
    // Only opening the palette asks again.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [paletaAbierta]);

  const buscarCalles = useCallback(async (consulta: string, signal: AbortSignal): Promise<CallePaleta[]> => {
    const centro = mapRef.current?.getCenter?.();
    try {
      const items = await buscarTramos(centro ? { q: consulta, lat: centro.lat, lon: centro.lng } : { q: consulta }, signal);
      return items.map((t) => ({ idTramo: t.idTramo, nombre: t.nombre, barrio: t.barrio ?? null, clase: t.clase, distanciaM: t.distanciaM ?? null, geometria: t.geometria }));
    } catch (causa) {
      // Without a published graph (503) there are no streets to offer; that is not an error of the palette.
      if (causa instanceof ApiError && causa.status === 503) return [];
      throw causa;
    }
  }, []);

  const restriccionesPaleta: RestriccionPaleta[] = (s.vigentes ?? []).map((r: RestriccionVigente) => ({ idTramo: r.idTramo, tipo: r.tipo, factor: r.factor, hasta: r.hasta, geometria: r.geometria ?? null }));
  const acciones: AccionPaleta[] = [
    ...(conTarjeta && activo && enVivo && puedeValidar ? [{ id: "validar-actual", etiqueta: "Validar reporte actual", atajo: "V", ejecutar: () => validarActualRef.current?.() }] : []),
    ...(!enVivo ? [{ id: "en-vivo", etiqueta: "Volver a en vivo", atajo: "G", ejecutar: linea.volverEnVivo }] : []),
    ...(revisa && linea.datos ? [{ id: "repetir", etiqueta: "Repetir las últimas 6 horas", ejecutar: () => { if (!linea.reproduciendo) linea.alternarRepetir(); } }] : []),
    ...(revisa && enVivo ? [{ id: "preventivas", etiqueta: "Revisar órdenes preventivas por lluvia", ejecutar: () => setPreventivasAbierto(true) }] : []),
    { id: "pronostico", etiqueta: "Ver el pronóstico de lluvia", ejecutar: () => setPronosticoAbierto(true) },
    ...(revisa ? [
      { id: "vista-ordenes", etiqueta: "Ver todas las órdenes de cuadrilla", ejecutar: () => irAVista("ordenes") },
      { id: "vista-analisis", etiqueta: "Abrir el análisis detallado", ejecutar: () => irAVista("analisis") },
      { id: "vista-lluvia", etiqueta: "Ver la lista priorizada por lluvia", ejecutar: () => irAVista("lluvia") },
    ] : []),
    ...(revisa && vista !== "bandeja" ? [{ id: "vista-bandeja", etiqueta: "Volver a la bandeja", ejecutar: () => irAVista("bandeja") }] : []),
    { id: "capas", etiqueta: "Mostrar u ocultar capas del mapa", atajo: "L", ejecutar: () => setCapasAbiertas(true) },
    { id: "centrar", etiqueta: "Volver a Santa Cruz", ejecutar: centrar },
    { id: "escenarios", etiqueta: "Abrir la Mesa de escenarios", ejecutar: () => navigate("/panel/escenarios") },
    ...(administra ? [{ id: "admin", etiqueta: "Abrir Administración", ejecutar: () => navigate("/panel/admin") }] : []),
    { id: "mapa-publico", etiqueta: "Abrir el Mapa público", ejecutar: () => navigate("/") },
    ...(hub.estado === "desconectado" ? [{ id: "reconectar", etiqueta: "Reconectar en vivo", ejecutar: () => void hub.reintentar() }] : []),
    { id: "atajos", etiqueta: "Ver atajos de teclado", atajo: "?", ejecutar: () => setAyudaAbierta(true) },
  ];

  const pestanas: PestanaConContador[] = [
    { id: "pendientes", etiqueta: "Pendientes", n: totalPendientes },
    { id: "validados", etiqueta: "Validados", n: validados.length },
    ...(revisa ? [{ id: "duplicados" as const, etiqueta: "Duplicados", n: pares ? pares.length : null }] : []),
  ];

  const buscarTramoEnPixel = useCallback((punto: { x: number; y: number }) => {
    const actual = mapRef.current;
    if (!actual) return null;
    const hit = buscarTramosEnPixel(actual, punto)[0];
    if (!hit) return null;
    return { idTramo: hit.tramo.id, geometria: hit.tramo.geometry, info: infoDeTramoArea(hit.tramo) };
  }, []);

  const tooltip = useTooltipTramo({
    map,
    capas: ["sala-restricciones-line", "sala-restricciones-penalizadas-line", CAPA_TRAMOS_ELEGIDOS, "sala-sugeridos-line", "sala-remapeo-line", CAPA_SUSCEPTIBILIDAD],
    restricciones: s.vigentes ?? [],
    buscarEnPixel: buscarTramoEnPixel,
    pista: conTarjeta ? "Clic para asociar o quitar del reporte actual" : undefined,
    activo: enVivo,
  });
  useTecladoMapa({ map, contenedor: containerRef, alCentrar: centrar });

  const boton = `inline-flex h-9 items-center gap-2 rounded-lg border ${sala.bordeFuerte} px-3 text-sm ${sala.texto} ${sala.hover}`;
  const tecla = `rounded border ${sala.bordeFuerte} px-1.5 font-mono text-[11px] ${sala.muted}`;
  const hojaMovil = "inset-x-2 bottom-2 h-[55dvh]";
  const segmento = `h-8 rounded-full px-3 text-xs font-medium ${sala.muted} aria-pressed:bg-[var(--a-acento)] aria-pressed:text-[var(--a-tinta-acento)]`;
  const conLineaTiempo = revisa;
  const ordenesCuadrillas: OrdenEquipo[] | null = s.ordenesAbiertas;

  return (
    <div
      style={estiloTema(tema)}
      className={
        "relative h-[100dvh] overflow-hidden bg-[var(--a-fondo)] text-[var(--a-texto)] " +
        // Floating controls replace MapLibre's; the Sala draws the mandatory attribution itself, once (T66).
        "[&_.maplibregl-ctrl-top-left]:hidden"
      }
    >
      <a
        href="#bandeja-de-reportes"
        className="sr-only focus:not-sr-only focus:fixed focus:left-4 focus:top-4 focus:z-50 focus:rounded-lg focus:border focus:border-[var(--a-acento)] focus:bg-[var(--a-panel)] focus:px-3 focus:py-2 focus:text-sm focus:font-semibold focus:text-[var(--a-acento)] focus:shadow-[var(--a-sombra)]"
      >
        Saltar a la bandeja
      </a>
      <div ref={containerRef} tabIndex={0} className="absolute inset-0 focus-visible:outline focus-visible:outline-2 focus-visible:-outline-offset-2 focus-visible:outline-[var(--a-acento)]"
        role="region" aria-label="Mapa de incidentes pendientes y activos" aria-describedby="sala-mapa-teclado" />
      <p id="sala-mapa-teclado" className="sr-only">Con el foco en el mapa: flechas para moverlo, + y − para acercar o alejar, 0 para volver a Santa Cruz.</p>
      {!map && !mapError && (
        <p role="status" className="pointer-events-none absolute inset-x-2 top-[40%] z-[9] m-0 text-center text-[13px] text-[var(--a-tenue)] lg:left-[392px] lg:right-[352px]">
          Cargando capas desde el servidor de mapas propio…
        </p>
      )}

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
          <div className="ml-auto shrink-0">
            <IndicadorEnVivo estado={hub.estado} ultimoDato={hub.ultimoDato} />
          </div>
        </div>

        <div className="pointer-events-none hidden min-w-0 flex-1 justify-center lg:flex">
          <div className="pointer-events-auto relative min-w-0">
            <LluviaIsla version={s.version} onVerPronostico={() => setPronosticoAbierto((abierto) => !abierto)} pronosticoAbierto={pronosticoAbierto} idPronostico="sala-pronostico" />
            {pronosticoAbierto && (
              <div id="sala-pronostico" className="absolute left-1/2 top-[calc(100%+8px)] z-30 -translate-x-1/2">
                <PronosticoLluvia
                  version={s.version}
                  onCerrar={() => setPronosticoAbierto(false)}
                  onRevisarOrdenes={revisa && enVivo ? () => { setPronosticoAbierto(false); setPreventivasAbierto(true); } : undefined}
                  onVerLista={revisa ? () => { setPronosticoAbierto(false); irAVista("lluvia"); } : undefined}
                />
              </div>
            )}
          </div>
        </div>

        <div className={`${sala.glass} pointer-events-auto flex flex-wrap items-center gap-2.5 px-3 py-2 text-sm lg:ml-auto lg:flex-nowrap`}>
          <button type="button" className={`${boton} lg:w-[220px]`} onClick={() => setPaletaAbierta(true)}>
            <span className={`flex-1 text-left ${sala.muted}`}>Buscar o ejecutar…</span><kbd className={tecla}>⌘K</kbd>
          </button>
          <button type="button" className={boton} aria-expanded={capasAbiertas} onPointerDown={(e) => e.stopPropagation()} onClick={() => setCapasAbiertas((abierta) => !abierta)}>
            Capas <kbd className={tecla}>L</kbd>
          </button>
          <button type="button" className={boton} aria-label="Atajos de teclado" onClick={() => setAyudaAbierta(true)}>?</button>
          <BotonTema />
          <details className="relative">
            <summary className={`cursor-pointer rounded-lg border ${sala.bordeFuerte} px-3 py-1.5`}>Tu cuenta</summary>
            <div className={`${sala.panel} ${sala.texto} absolute right-0 z-20 mt-2 w-[min(440px,90vw)] p-2 shadow-[var(--a-sombra)]`}>
              {/* D13: panel links live inside «Tu cuenta» (and ⌘K) so the top bar stays like the prototype and leaves room for the rain island. */}
              <nav aria-label="Otros paneles" className="mb-2 flex flex-wrap gap-3 border-b border-[var(--a-borde)] px-2 pb-2 pt-1 text-xs">
                <Link to="/panel/escenarios" className={`${sala.muted} underline hover:text-[var(--a-texto)]`}>Mesa de escenarios</Link>
                {administra && <Link to="/panel/admin" className={`${sala.muted} underline hover:text-[var(--a-texto)]`}>Administración</Link>}
                <Link to="/" className={`${sala.muted} underline hover:text-[var(--a-texto)]`}>Mapa público</Link>
              </nav>
              {children}
            </div>
          </details>
        </div>
      </header>

      <div role="group" aria-label="Vista del panel" className={`${sala.glass} absolute bottom-[calc(55dvh+0.75rem)] left-2 z-20 flex gap-1 p-1 lg:hidden`}>
        <button type="button" aria-pressed={movil === "bandeja"} className={segmento} onClick={() => { contextoTriaje.current++; setMovil("bandeja"); }}>Bandeja</button>
        <button type="button" aria-pressed={movil === "eventos"} className={segmento} onClick={() => { contextoTriaje.current++; setMovil("eventos"); }}>Eventos</button>
      </div>

      <section
        id="bandeja-de-reportes"
        aria-label="Bandeja de reportes"
        tabIndex={-1}
        className={`${sala.glass} absolute ${hojaMovil} z-10 ${movil === "bandeja" ? "flex" : "hidden"} flex-col overflow-hidden lg:inset-x-auto lg:bottom-4 lg:left-4 lg:top-[84px] lg:flex lg:h-auto lg:w-[360px]`}
      >
        <div className="flex shrink-0 items-center justify-between gap-2 px-3.5 pb-2 pt-3">
          <h2 className="m-0 text-[13px] font-semibold tracking-[0.02em] text-[var(--a-tenue)]">{enBandeja ? "Bandeja de reportes" : TITULO_VISTA[vista]}</h2>
          {revisa && enBandeja && <span className="text-xs text-[var(--a-tenue)]">{enVivo ? "Atajos activos" : "Atajos en pausa"}</span>}
          {revisa && !enBandeja && <button type="button" className={`${sala.secondary} h-7 text-xs`} onClick={() => irAVista("bandeja")}>Volver a la bandeja</button>}
        </div>
        {!enVivo && (
          <p role="status" className="m-0 mx-3 mb-2 rounded-lg border border-[var(--a-aviso)]/50 bg-[color-mix(in_srgb,var(--a-aviso)_12%,var(--a-panel))] px-3 py-2 text-xs text-[var(--a-tinta-aviso)]">
            Acciones en pausa mientras se repiten las últimas 6 horas. Volvé a en vivo con G.
          </p>
        )}
        {enBandeja && <BandejaPestanas pestanas={pestanas} activa={pestana} onCambiar={cambiarPestana} panel="bandeja-cuerpo" />}

        <fieldset
          id="bandeja-cuerpo"
          disabled={!enVivo}
          role={enBandeja ? "tabpanel" : undefined}
          aria-labelledby={enBandeja ? `bandeja-pestana-${pestana}` : undefined}
          className="m-0 min-h-0 min-w-0 flex-1 overflow-y-auto border-0 p-0 [scrollbar-width:thin] disabled:[&_:is(button,input,select,textarea):disabled]:cursor-not-allowed disabled:[&_:is(button,input,select,textarea):disabled]:opacity-50"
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
                <AnalisisPanel map={map} onDibujo={setDetalleAnalisis} catalogo={catalogo} administra={administra} />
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
                conectado={puedeValidar}
                enVivo={enVivo}
                ahora={hora.fecha}
                atajos={!paletaAbierta && !ayudaAbierta && !preventivasAbierto && enVivo}
                onHecho={hechoEnTarjeta}
                onAviso={s.setAnuncio}
                onAnterior={() => moverSeleccion(-1)}
                onSiguiente={() => moverSeleccion(1)}
                onTramos={setSugeridos}
                avisoMapa={avisoMapa}
                toqueMapa={toque}
                versionArea={versionArea}
                validarRef={validarActualRef}
                duplicados={pares ? 1 + pares.filter((p) => p.a.id === activo.id || p.b.id === activo.id).length : 0}
                onProgramar={programar}
                errorEnvio={errorActivo ? {
                  accion: errorActivo.envio.accion,
                  mensaje: errorActivo.mensaje,
                  reintentar: () => programar(errorActivo.envio, true),
                } : null}
              />
            )}
            {s.bandeja && items.length === 0 && (
              <BandejaVacio
                titulo="Bandeja al día"
                texto="No hay reportes pendientes. Los nuevos reportes llegan acá en tiempo real."
                accion={{ etiqueta: validados.length === 1 ? "Ver 1 restricción vigente" : `Ver ${validados.length} restricciones vigentes`, onClick: () => cambiarPestana("validados") }}
              />
            )}
            {items.length > 0 && (
              <BandejaLista items={items} total={totalPendientes ?? items.length} actual={actualEnCola} nuevos={s.nuevos} ahora={hora.fecha} onSeleccionar={abrir} />
            )}
            {s.bandeja && s.bandeja.items.length < s.bandeja.total && (
              <div className="px-3.5 pb-3"><button type="button" className={sala.secondary} onClick={() => void s.cargarMas()}>Cargar más</button></div>
            )}
          </>)}
          {pestana === "validados" && (<>
            <BandejaValidados incidentes={validados} ahora={hora.fecha} puedeResolver onAbrir={abrir} onHecho={hechoResolver} />
            <div className={`${sala.panel} m-3 p-3`}>
              <h2 className={`${sala.label} m-0 mb-2`}>Restricciones</h2>
              <RestriccionesResumen
                vigentes={s.vigentes}
                sinRemapear={s.sinRemapear}
                grafoNoDisponible={s.grafoNoDisponible}
                onAbrir={abrir}
                puedeRevalidar={revisa}
                remapeando={remapeo?.restriccion.idRestriccion ?? null}
                onRemapear={(restriccion) => { cerrarRemapeo(); setRemapeo({ restriccion, tramos: [] }); }}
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
          {pestana === "duplicados" && revisa && (
            <BandejaDuplicados pares={pares} error={s.errorDuplicados} onReintentar={s.recargar} onHecho={hechoEnTarjeta} onProgramar={programar} />
          )}
          </>)}
        </fieldset>
      </section>

      <aside
        aria-label="Panel de eventos"
        className={`${sala.glass} absolute ${hojaMovil} z-10 ${movil === "eventos" ? "flex" : "hidden"} flex-col overflow-hidden lg:inset-x-auto lg:bottom-4 lg:right-4 lg:top-[84px] lg:flex lg:h-auto lg:w-[320px]`}
      >
        <div className="flex min-h-0 flex-1 flex-col p-3 pb-0">
          <EventosEnVivo eventos={s.eventos} conexion={s.conexion} onAbrirIncidente={abrir} onAbrirOrden={revisa ? abrirOrden : undefined}
            conHistorial={revisa} errorHistorial={s.errorHistorial} />
        </div>
        {revisa && (
          <div className="max-h-[42%] shrink-0 overflow-y-auto [scrollbar-width:thin]">
            <CuadrillasEnTurno cuadrillas={crews.cuadrillas} error={crews.error} ordenes={ordenesCuadrillas}
              onVerCuadrilla={verCuadrilla} onAbrirOrden={(id) => { setVista("bandeja"); abrirOrden(id); }} onVerOrdenes={() => irAVista("ordenes")} />
          </div>
        )}
      </aside>

      <div className="absolute right-2 top-[136px] z-30 w-[min(340px,calc(100%-1rem))] lg:right-4 lg:top-[76px]">
        <CapasSala
          abierta={capasAbiertas}
          onCerrar={() => setCapasAbiertas(false)}
          panel={{
            visibles: visiblesPanel,
            onCambiar: (capa, visible) => {
              if (!revisa && ["cuadrillas", "susceptibilidad", "concentracion", "accesibilidad"].includes(capa)) return;
              cambiarCapa(capa, visible);
            },
            estados: estadosCapas,
            onAbrirAnalisis: revisa ? () => { setCapasAbiertas(false); irAVista("analisis"); } : undefined,
          }}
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
        onAbrirOrden={(id) => { setVista("bandeja"); abrirOrden(id); }}
        onIrA={(lugar) => { contextoTriaje.current++; map?.easeTo({ center: [lugar.lon, lugar.lat], zoom: 16 }); }}
        restricciones={restriccionesPaleta}
        onVerRestriccion={(r) => { setVista("bandeja"); cambiarPestana("validados"); if (r.geometria) verLineas(lineasDe(r.geometria)); }}
        buscarCalles={buscarCalles}
        onVerCalle={(c) => { if (c.geometria) verLineas(lineasDe(c.geometria)); }}
        servicios={serviciosPaleta}
        cuadrillas={revisa ? (crews.cuadrillas ?? []).map((c) => ({ idCuenta: c.idCuenta, nombre: c.nombre, codigo: c.codigo ?? null, estado: c.estadoAhora, lat: c.lat, lon: c.lon })) : []}
        onVerCuadrilla={(c) => verCuadrilla(c)}
        capas={etiquetasCapas.map((c) => ({ id: c.capa, etiqueta: c.etiqueta, visible: Boolean(visiblesPanel[c.capa]) }))}
        onAlternarCapa={(id) => {
          const capa = id as CapaPanelSala;
          const visible = !visiblesPanel[capa];
          cambiarCapa(capa, visible);
          avisos.avisar(`Capa ${visible ? "activada" : "desactivada"}: ${etiquetasCapas.find((c) => c.capa === capa)?.etiqueta ?? capa}`);
        }}
      />
      <AtajosSala abierta={ayudaAbierta} onCerrar={() => setAyudaAbierta(false)} />
      {revisa && (
        <OrdenesPreventivasModal
          abierto={preventivasAbierto}
          onCerrar={() => setPreventivasAbierto(false)}
          onEnviadas={(mensaje) => { s.setAnuncio(mensaje); s.recargar(); }}
          idsSinConexion={(crews.cuadrillas ?? []).filter((c) => c.estadoAhora === "SinConexion").map((c) => c.idCuenta)}
        />
      )}

      <ControlesMapaAlerta map={map} lib={lib} centroInicio={VISTA_CIUDAD_SALA.center} zoomInicio={VISTA_CIUDAD_SALA.zoom} onAviso={s.setAnuncio}
        className={`absolute bottom-[calc(55dvh+1rem)] right-2 z-10 lg:right-[352px] ${conLineaTiempo ? "lg:bottom-[176px]" : "lg:bottom-[88px]"}`} />

      {conLineaTiempo && (
        <div className="absolute bottom-4 left-[392px] right-[352px] z-10 hidden h-[112px] lg:block">
          <LineaTiempoSala datos={linea.datos} error={linea.error} minuto={linea.minuto} enVivo={enVivo} reproduciendo={linea.reproduciendo}
            onRepetir={linea.alternarRepetir} onIrA={linea.irA} onEnVivo={linea.volverEnVivo} />
        </div>
      )}
      <LeyendaSala visibles={visiblesLeyenda} revisa={revisa} enVivo={enVivo} conLineaTiempo={conLineaTiempo} servicios={serviciosLeyenda} />
      {/* Mandatory attribution on glass of the active theme, clear of the map controls (right column below lg). */}
      <p
        className={
          `${sala.glass} absolute bottom-[calc(55dvh+3rem)] right-2 z-[9] m-0 max-w-[calc(100%-1rem)] !rounded-md px-2 py-0.5 text-[11px] text-[var(--a-tenue)] max-lg:right-[108px] ` +
          `[&_a]:text-[var(--a-tenue)] [&_a]:underline lg:right-[352px] ${conLineaTiempo ? "lg:bottom-[140px]" : "lg:bottom-[52px]"}`
        }
      >
        © <a href="https://www.openstreetmap.org/copyright" target="_blank" rel="noopener noreferrer">OpenStreetMap</a> contributors · ©{" "}
        <a href="https://openmaptiles.org/" target="_blank" rel="noopener noreferrer">OpenMapTiles</a>
      </p>

      <div className="pointer-events-none absolute inset-x-2 top-[136px] z-[15] grid justify-items-center gap-2 lg:left-[392px] lg:right-[352px] lg:top-[84px] [&>*]:pointer-events-auto">
        <BannerDesconexion estado={hub.estado} ultimoDato={hub.ultimoDato} reintentando={hub.reintentando} onReintentar={() => void hub.reintentar()} />
        {remapeo && eligiendo && (
          <p role="status" className={`${sala.glass} m-0 p-3 text-sm ${sala.acento}`}>Tocá el mapa para marcar o desmarcar tramos.</p>
        )}
        {mapError && <p role="alert" className={`${sala.glass} m-0 p-3 text-sm ${sala.peligroTexto}`}>{mapError}</p>}
      </div>

      <TooltipTramo tooltip={tooltip} />
      <AvisosSala avisos={avisos.avisos} onAccion={avisos.ejecutarAccion} onCerrar={avisos.cerrar} />
      <p
        role="status"
        aria-live="polite"
        className={`${sala.glass} absolute bottom-[calc(55dvh+3rem)] left-1/2 z-20 m-0 w-max max-w-[calc(100%-1rem)] -translate-x-1/2 px-4 py-2.5 text-sm ${sala.acento} empty:hidden lg:left-[calc(50%+20px)] lg:max-w-[min(520px,calc(100%-760px))] ${conLineaTiempo ? "lg:bottom-[140px]" : "lg:bottom-[76px]"}`}
      >
        {s.anuncio}
      </p>
    </div>
  );
}
