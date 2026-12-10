import { apiUrl } from "./auth";
import { problem } from "./alertaAuth";
import { leer } from "./alertaEquipo";

/**
 * Rain alert (plan E9.4, D8, D23, D35, P9; T26 backend, T34 web): the public level, the prioritized drainage and
 * preventive crew orders for Validador/Administrador, and the thresholds for Administrador. Contracts:
 * `backend/docs/alerta-lluvia.md`. Readings come only from Open-Meteo; thresholds stay empty until calibrated with a source.
 */

/** `GET /api/public/clima/alerta` (also inside prioridades and sondear). `SinDatos` and `SinUmbralCalibrado` are honest states, not errors. */
export interface AlertaLluvia {
  idAlerta?: number;
  nivel: "SinDatos" | "SinUmbralCalibrado" | "Normal" | "Amarilla" | "Naranja" | "Roja" | string;
  alertaActiva: boolean;
  aplicaA: string;
  mensaje: string;
  lluviaObservadaMm: number | null;
  precipitacionMm: number | null;
  precipitacionMaxHorariaMm: number | null;
  umbralMm: number | null;
  fuenteUmbral: string | null;
  fuente: string;
  fechaPronostico: string | null;
  vigenteDesde: string | null;
  vigenteHasta: string | null;
  desactualizado: boolean;
  atribucion: string;
}
/** A sumidero/canal near a high-susceptibility segment, as the API prioritizes it. */
export interface ElementoPriorizado {
  origen: "RedDrenaje" | "Incidente" | string;
  idElemento: string;
  tipo: string;
  nombre: string;
  lat: number;
  lon: number;
  idTramoCercano: number;
  susceptibilidadIndice: number;
  susceptibilidadClase: string;
  distanciaM: number;
  prioridadSugerida: string;
}
export interface PrioridadesLluvia { alertaActiva: boolean; mensaje: string; alerta: AlertaLluvia; items: ElementoPriorizado[] }
export interface SolicitudOrdenPreventiva { idCuenta: string; prioridad: string; idElemento?: string; tipoElemento?: string; nombreElemento?: string; indicaciones?: string }
export interface UmbralLluvia {
  nivel: string;
  orden: number;
  umbralMm: number | null;
  ventanaHoras: number;
  fuente: string | null;
  fechaCalibracion: string | null;
  fechaActualizacion: string | null;
  calibrado: boolean;
}
export interface UmbralesLluvia { calibrado: boolean; umbrales: UmbralLluvia[] }
/** One level of `PUT /api/admin/clima/umbrales`; `umbralMm: null` clears the level (it needs no source then). */
export interface CambioUmbral { nivel: string; umbralMm: number | null; ventanaHoras: number; fuente: string | null; fechaCalibracion: string | null }

export const NIVELES_CALIBRABLES = ["Amarilla", "Naranja", "Roja"] as const;
export const NIVEL_TEXTO: Record<string, string> = {
  SinDatos: "Sin datos",
  SinUmbralCalibrado: "Sin umbral calibrado",
  Normal: "Sin alerta",
  Amarilla: "Alerta amarilla",
  Naranja: "Alerta naranja",
  Roja: "Alerta roja",
};
export const textoNivel = (nivel: string) => NIVEL_TEXTO[nivel] ?? nivel;

const FALLO_PUBLICO = "No pudimos cargar la alerta de lluvia. Volvé a intentar en unos minutos.";

/** Public, anonymous read (no cookies), like the rest of the public map. */
export async function getAlertaLluvia(signal?: AbortSignal): Promise<AlertaLluvia> {
  const response = await fetch(apiUrl("/api/public/clima/alerta"), { signal });
  if (!response.ok) throw await problem(response, FALLO_PUBLICO);
  return ((await response.json()) as { data: AlertaLluvia }).data;
}

export const obtenerPrioridades = () => leer<PrioridadesLluvia>("/api/clima/alerta/prioridades");
export const crearOrdenPreventiva = (solicitud: SolicitudOrdenPreventiva) =>
  leer<{ id: string }>("/api/clima/alerta/ordenes-preventivas", { method: "POST", body: JSON.stringify(solicitud) });

export const obtenerUmbrales = () => leer<UmbralesLluvia>("/api/admin/clima/umbrales");
export const guardarUmbrales = (umbrales: CambioUmbral[]) =>
  leer<UmbralesLluvia>("/api/admin/clima/umbrales", { method: "PUT", body: JSON.stringify({ umbrales }) });
export const sondearAhora = () => leer<AlertaLluvia>("/api/admin/clima/sondear", { method: "POST" });

const mm = (valor: number) => `${valor.toLocaleString("es-BO", { maximumFractionDigits: 1 })} mm`;

/** «Lluvia observada: … · Pronóstico: … (máx. … por hora)» with only the figures the API gave; null without any. */
export function textoLluvia(a: Pick<AlertaLluvia, "lluviaObservadaMm" | "precipitacionMm" | "precipitacionMaxHorariaMm">): string | null {
  const partes: string[] = [];
  if (a.lluviaObservadaMm !== null) partes.push(`Lluvia observada: ${mm(a.lluviaObservadaMm)}`);
  if (a.precipitacionMm !== null)
    partes.push(`Pronóstico: ${mm(a.precipitacionMm)}${a.precipitacionMaxHorariaMm !== null ? ` (máx. ${mm(a.precipitacionMaxHorariaMm)} por hora)` : ""}`);
  return partes.length > 0 ? partes.join(" · ") : null;
}

export const textoUmbral = (a: Pick<AlertaLluvia, "umbralMm" | "fuenteUmbral">) =>
  a.umbralMm === null ? null : `Umbral: ${mm(a.umbralMm)}${a.fuenteUmbral ? ` · fuente: ${a.fuenteUmbral}` : ""}`;

/**
 * Hourly rain series of the pilot area (C4 `GET /api/public/clima/pronostico`, S30; T54): the last 6 observed hours and
 * the next 12 forecast hours as persisted from Open-Meteo. `umbralMmHora` is null until calibrated; `horas` is empty if
 * Open-Meteo was never polled. Nothing is filled in here.
 */
export interface HoraLluvia { hora: string; precipitacionMm: number; observada: boolean }
export interface PronosticoLluvia { generadoEn: string; fuente: string; umbralMmHora: number | null; horas: HoraLluvia[] }

const FALLO_PRONOSTICO = "No pudimos cargar el pronóstico de lluvia. Volvé a intentar en unos minutos.";

export async function getPronosticoLluvia(signal?: AbortSignal): Promise<PronosticoLluvia> {
  const response = await fetch(apiUrl("/api/public/clima/pronostico"), { signal });
  if (!response.ok) throw await problem(response, FALLO_PRONOSTICO);
  return ((await response.json()) as { data: PronosticoLluvia }).data;
}

export interface BarraLluvia {
  hora: string;
  /** Hour of day in Santa Cruz (America/La_Paz): «16». */
  etiqueta: string;
  mm: number;
  observada: boolean;
  /** Height in % of the chart (at least 2 so a dry hour is still visible). */
  altura: number;
  /** At or over the calibrated threshold; never without one. */
  sobreUmbral: boolean;
  /** Spoken text: «16:00 · 9,6 mm previstos». */
  texto: string;
}

const horaDelDia = new Intl.DateTimeFormat("es-BO", { timeZone: "America/La_Paz", hour: "2-digit", hourCycle: "h23" });

/** Bars of the forecast popover (design 01 `#fbars`): scaled to the highest of rain and threshold, threshold line in %. */
export function barrasPronostico(p: PronosticoLluvia): { barras: BarraLluvia[]; escalaMm: number; umbralPorcentaje: number | null } {
  const escalaMm = Math.max(p.umbralMmHora ?? 0, ...p.horas.map((h) => h.precipitacionMm), 1);
  const barras = p.horas.map((h): BarraLluvia => {
    const etiqueta = horaDelDia.format(new Date(h.hora)).padStart(2, "0");
    return {
      hora: h.hora,
      etiqueta,
      mm: h.precipitacionMm,
      observada: h.observada,
      altura: Math.max(2, (h.precipitacionMm / escalaMm) * 100),
      sobreUmbral: p.umbralMmHora !== null && h.precipitacionMm >= p.umbralMmHora,
      texto: `${etiqueta}:00 · ${mm(h.precipitacionMm)} ${h.observada ? "observados" : "previstos"}`,
    };
  });
  return { barras, escalaMm, umbralPorcentaje: p.umbralMmHora === null ? null : (p.umbralMmHora / escalaMm) * 100 };
}
