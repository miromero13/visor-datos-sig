import { horaLaPaz } from "../Conexion/horaLaPaz";

/**
 * Text of the segment tooltip of the Sala map (design 01 `#tip`, T54): name and id, susceptibility index and class, road
 * class, length and the current restriction. Only data the API gave (or measured from its geometry); never invented.
 */
export interface InfoTramo {
  idTramo: number;
  /** Street name (C2 `GET /api/tramos/buscar`). */
  nombre?: string | null;
  /** Road class (C2). */
  clase?: string | null;
  longitudM?: number | null;
  indiceSusceptibilidad?: number | null;
  nivelSusceptibilidad?: string | null;
  /** Geometry (`GET /api/tramos`), used to measure the length when the API did not give it. */
  geometria?: GeoJSON.LineString | GeoJSON.MultiLineString | null;
}
export interface RestriccionDeTramo { tipo: string; factor: number | null; hasta: string | null }
export interface TextoTooltipTramo { titulo: string; detalle: string; pista?: string }

const RADIO_TIERRA_M = 6_371_008.8;
const rad = (g: number) => (g * Math.PI) / 180;
function tramoM([lon1, lat1]: number[], [lon2, lat2]: number[]) {
  const a = Math.sin(rad(lat2 - lat1) / 2) ** 2 + Math.cos(rad(lat1)) * Math.cos(rad(lat2)) * Math.sin(rad(lon2 - lon1) / 2) ** 2;
  return 2 * RADIO_TIERRA_M * Math.asin(Math.min(1, Math.sqrt(a)));
}

/** Ground length (haversine) of a LineString or MultiLineString, in metres. */
export function longitudLineaM(geometria: GeoJSON.LineString | GeoJSON.MultiLineString): number {
  const lineas = geometria.type === "LineString" ? [geometria.coordinates] : geometria.coordinates;
  return lineas.reduce((total, c) => total + c.slice(1).reduce((s, p, i) => s + tramoM(c[i], p), 0), 0);
}

const decimal = (valor: number, digitos: number) => valor.toLocaleString("es-BO", { minimumFractionDigits: digitos, maximumFractionDigits: digitos });
const factorTexto = (factor: number) => (factor / 1000).toLocaleString("es-BO", { maximumFractionDigits: 2 });

export function textoRestriccion(r: RestriccionDeTramo): string {
  const tipo = r.tipo === "Bloqueo" ? "Bloqueo" : r.factor !== null ? `Penalización ×${factorTexto(r.factor)}` : "Penalización";
  return `${tipo} vigente${r.hasta ? ` hasta las ${horaLaPaz(new Date(r.hasta))}` : ""}`;
}

export function textoTooltipTramo(info: InfoTramo, restriccion: RestriccionDeTramo | null, pista?: string): TextoTooltipTramo {
  const partes: string[] = [];
  const nivel = info.nivelSusceptibilidad?.toLowerCase();
  if (typeof info.indiceSusceptibilidad === "number") partes.push(`Índice de susceptibilidad ${decimal(info.indiceSusceptibilidad, 2)}${nivel ? ` (${nivel})` : ""}`);
  else if (nivel) partes.push(`Susceptibilidad ${nivel}`);
  if (info.clase) partes.push(`Vía ${info.clase}`);
  const largo = typeof info.longitudM === "number" ? info.longitudM : info.geometria ? longitudLineaM(info.geometria) : null;
  if (largo !== null) partes.push(`${Math.round(largo)} m`);
  if (restriccion) partes.push(textoRestriccion(restriccion));
  const texto: TextoTooltipTramo = { titulo: `${info.nombre?.trim() || "Calle sin nombre"} · tramo ${info.idTramo}`, detalle: partes.join(" · ") };
  return pista ? { ...texto, pista } : texto;
}
