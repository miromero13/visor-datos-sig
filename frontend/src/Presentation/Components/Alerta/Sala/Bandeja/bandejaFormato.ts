import type { TipoRestriccion } from "@/Application/Services/alertaEquipo";

/** Texts, formats and geometry helpers of the «Bandeja de reportes» (design 01, T53). */

const HORA_LA_PAZ = new Intl.DateTimeFormat("es-BO", { hour: "2-digit", minute: "2-digit", hourCycle: "h23", timeZone: "America/La_Paz" });
const DIA_LA_PAZ = new Intl.DateTimeFormat("es-BO", { day: "2-digit", month: "2-digit", timeZone: "America/La_Paz" });

/** HH:MM in Santa Cruz (America/La_Paz, UTC−4). */
export const horaLaPaz = (fecha: Date) => HORA_LA_PAZ.format(fecha);

/** «HH:MM», or «dd/MM HH:MM» when the moment is not today in Santa Cruz. */
export function momentoLaPaz(fecha: Date, ahora: Date): string {
  const dia = DIA_LA_PAZ.format(fecha);
  return dia === DIA_LA_PAZ.format(ahora) ? horaLaPaz(fecha) : `${dia} ${horaLaPaz(fecha)}`;
}

/** Age of a report as the artboard shows it: «ahora», «hace N min», «hace N h M min», «hace N d». */
export function hace(iso: string, ahora: Date): string {
  const ms = Date.parse(iso);
  if (!Number.isFinite(ms)) return "";
  const minutos = Math.max(0, Math.round((ahora.getTime() - ms) / 60_000));
  if (minutos < 1) return "ahora";
  if (minutos < 60) return `hace ${minutos} min`;
  if (minutos < 24 * 60) return `hace ${Math.floor(minutos / 60)} h ${minutos % 60} min`;
  return `hace ${Math.floor(minutos / (24 * 60))} d`;
}

/** Durations offered when validating (keys 1–4); `null` hours = until resolved. */
export const VIGENCIAS: ReadonlyArray<{ horas: number | null; etiqueta: string }> = [
  { horas: 2, etiqueta: "2 h" },
  { horas: 6, etiqueta: "6 h" },
  { horas: 12, etiqueta: "12 h" },
  { horas: null, etiqueta: "Al resolver" },
];

/** Reasons offered to reject a report; the text is sent as `motivo` and is never published. */
export const MOTIVOS_RECHAZO = ["Falso o broma", "Fuera de zona", "Sin información"] as const;

/** Who sent the report (the reporting account is never shown to the team). */
export const ORIGEN_TEXTO: Record<string, string> = {
  Ciudadano: "Reporte ciudadano",
  Cuadrilla: "Reporte de cuadrilla",
  Validador: "Cargado por el equipo",
};

/**
 * «×N» of a penalty factor. The API keeps factors in thousandths (≥ 1000, e.g. 3000 = ×3); a small value is taken as
 * the multiplier itself. Without a configured factor the API applies ×3 (C1).
 */
export function textoFactor(factor: number | null | undefined): string {
  const valor = factor == null ? 3 : factor >= 100 ? factor / 1000 : factor;
  return `×${String(Math.round(valor * 100) / 100).replace(".", ",")}`;
}

export const textoRestriccion = (tipo: TipoRestriccion, factor?: number | null) => (tipo === "Bloqueo" ? "Bloqueo" : `Penalización ${textoFactor(factor)}`);

/** «índice 0,81» with a comma, as the artboard. */
export const textoIndice = (indice: number) => `índice ${indice.toFixed(2).replace(".", ",")}`;

const RADIO_TIERRA_M = 6_371_008.8;
const rad = (g: number) => (g * Math.PI) / 180;

function metros(a: GeoJSON.Position, b: GeoJSON.Position): number {
  const dLat = rad(b[1] - a[1]);
  const dLon = rad(b[0] - a[0]);
  const h = Math.sin(dLat / 2) ** 2 + Math.cos(rad(a[1])) * Math.cos(rad(b[1])) * Math.sin(dLon / 2) ** 2;
  return 2 * RADIO_TIERRA_M * Math.asin(Math.min(1, Math.sqrt(h)));
}

/** Length in metres of the lines of a segment. */
export function longitudM(lineas: GeoJSON.Position[][]): number {
  let total = 0;
  for (const linea of lineas) for (let i = 1; i < linea.length; i++) total += metros(linea[i - 1], linea[i]);
  return total;
}

/** Distance in metres from a point to the nearest part of the lines (local flat projection, fine at street scale). */
export function distanciaM(punto: { lat: number; lon: number }, lineas: GeoJSON.Position[][]): number | null {
  const kx = 111_320 * Math.cos(rad(punto.lat));
  const ky = 110_574;
  let mejor: number | null = null;
  for (const linea of lineas) {
    for (let i = 0; i < linea.length; i++) {
      const ax = (linea[i][0] - punto.lon) * kx;
      const ay = (linea[i][1] - punto.lat) * ky;
      let d = Math.hypot(ax, ay);
      if (i > 0) {
        const bx = (linea[i - 1][0] - punto.lon) * kx;
        const by = (linea[i - 1][1] - punto.lat) * ky;
        const dx = ax - bx;
        const dy = ay - by;
        const largo = dx * dx + dy * dy;
        const t = largo > 0 ? Math.max(0, Math.min(1, -(bx * dx + by * dy) / largo)) : 0;
        d = Math.min(d, Math.hypot(bx + t * dx, by + t * dy));
      }
      mejor = mejor === null ? d : Math.min(mejor, d);
    }
  }
  return mejor;
}

/** Lines of a LineString or MultiLineString. */
export function lineasDe(geometria: GeoJSON.Geometry | null | undefined): GeoJSON.Position[][] {
  if (!geometria) return [];
  if (geometria.type === "LineString") return [geometria.coordinates];
  if (geometria.type === "MultiLineString") return geometria.coordinates;
  return [];
}

/** A segment offered on the card: suggested by the API, picked on the map or found by name (C2). */
export interface OpcionTramo {
  idTramo: number;
  origen: "sugerido" | "mapa" | "busqueda";
  nombre: string | null;
  barrio?: string | null;
  lineas: GeoJSON.Position[][];
  longitudM: number | null;
  distanciaM: number | null;
  indice: number | null;
  nivel: string | null;
}

/** A click on a street of the Sala map while a pending report card is active; `n` grows with every click. */
export interface ToqueMapa {
  n: number;
  idTramo: number;
  lineas: GeoJSON.Position[][];
  nombre?: string | null;
  barrio?: string | null;
  longitudM?: number | null;
  indice?: number | null;
  nivel?: string | null;
}

const ORIGEN_TRAMO = { sugerido: "sugerido", mapa: "elegido en el mapa", busqueda: "agregado por búsqueda" };

/** Description of a segment option: origin, distance to the report, length and susceptibility index when known. */
export function detalleTramo(o: OpcionTramo): string {
  const partes: string[] = [o.origen === "sugerido" && o.distanciaM !== null ? `sugerido · a ${Math.round(o.distanciaM)} m del punto` : ORIGEN_TRAMO[o.origen]];
  if (o.longitudM !== null) partes.push(`${Math.round(o.longitudM)} m`);
  if (o.indice !== null) partes.push(textoIndice(o.indice));
  return partes.join(" · ");
}
