import type { ResultadoRuta, TramoEscenario } from "@/Application/Services/escenarios";

/** Copy helpers of the Mesa de escenarios (es-BO, Santa Cruz time). */

const decimal = (valor: number, digitos: number) => valor.toLocaleString("es-BO", { minimumFractionDigits: 0, maximumFractionDigits: digitos });
const fechaHora = new Intl.DateTimeFormat("es-BO", { timeZone: "America/La_Paz", day: "numeric", month: "numeric", year: "numeric", hour: "2-digit", minute: "2-digit" });

export const formatoEntero = (valor: number) => valor.toLocaleString("es-BO");
export const formatoFechaHora = (iso: string) => fechaHora.format(new Date(iso));
export const formatoMs = (ms: number) => `${decimal(ms, 2)} ms`;

export function formatoTramo(t: Pick<TramoEscenario, "idTramo" | "tipo" | "factor">): string {
  return t.tipo === "Bloqueo" ? `Tramo ${t.idTramo} · Bloqueo` : `Tramo ${t.idTramo} · Penalización ×${decimal((t.factor ?? 1000) / 1000, 3)}`;
}

export function formatoRuta(r: Extract<ResultadoRuta, { estado: "ok" }>): string {
  return `${decimal(r.distanciaM / 1000, 1)} km · ${Math.max(1, Math.round(r.duracionS / 60))} min`;
}

/** Window of a vigente segment at the scenario instant. */
export function vigencia(t: TramoEscenario, instante: Date): string {
  if (t.origen === "manual") return "Mientras dure el escenario";
  if (t.desde && Date.parse(t.desde) > instante.getTime()) return `Todavía no empieza: desde ${formatoFechaHora(t.desde)}`;
  return t.hasta ? `Hasta ${formatoFechaHora(t.hasta)}` : "Hasta que se levante";
}
