import type { RestriccionVigente } from "./alertaEquipo";

/** Scenario state of the Mesa de escenarios (PT-64): which segments are blocked or penalized, and where each came from. */

export type TipoTramo = "Bloqueo" | "Penalizacion";
export interface Punto { lat: number; lon: number }
export interface TramoEscenario {
  idTramo: number;
  tipo: TipoTramo;
  /** Thousandths (≥ 1000) for a Penalizacion; null for a Bloqueo. */
  factor: number | null;
  /** `vigente`: copied from an active restriction (keeps its window); `manual`: added in the Mesa, always on. */
  origen: "vigente" | "manual";
  desde: string | null;
  hasta: string | null;
}
export type ResultadoRuta =
  | { estado: "ok"; geometria: GeoJSON.LineString; tramos: number[]; duracionS: number; distanciaM: number; ms: number; desconocidos: number[] }
  | { estado: "SinRuta"; ms: number; desconocidos: number[] }
  | { estado: "OrigenFueraDeRed" | "DestinoFueraDeRed"; distanciaM: number | null; ms: number; desconocidos: number[] };

export function tramosDesdeVigentes(restricciones: RestriccionVigente[]): TramoEscenario[] {
  return restricciones.flatMap((r): TramoEscenario[] => {
    if (r.tipo === "Bloqueo") return [{ idTramo: r.idTramo, tipo: "Bloqueo", factor: null, origen: "vigente", desde: r.desde, hasta: r.hasta }];
    if (r.tipo === "Penalizacion" && r.factor !== null) return [{ idTramo: r.idTramo, tipo: "Penalizacion", factor: r.factor, origen: "vigente", desde: r.desde, hasta: r.hasta }];
    return [];
  });
}

/** Toggles `tipo` on a segment: the same type again removes it; another type replaces it with a manual one. */
export function alternarTramo(tramos: TramoEscenario[], idTramo: number, tipo: TipoTramo, factor: number | null): TramoEscenario[] {
  const resto = tramos.filter((t) => t.idTramo !== idTramo);
  if (tramos.some((t) => t.idTramo === idTramo && t.tipo === tipo)) return resto;
  return [...resto, { idTramo, tipo, factor: tipo === "Penalizacion" ? factor : null, origen: "manual", desde: null, hasta: null }];
}

/** "2" or "1,5" (×) → thousandths; null when it is not a number ≥ 1 (the engine rejects factors under 1000). */
export function factorAPermil(texto: string): number | null {
  const valor = Number(texto.trim().replace(",", "."));
  if (!texto.trim() || !Number.isFinite(valor) || valor < 1) return null;
  return Math.round(valor * 1000);
}

export interface DatosExportacion {
  nombre: string;
  generadoEn: Date;
  grafo: { idArchivoGrafo: number; sha256: string; fechaInstantaneaOsm: string | null };
  tramos: TramoEscenario[];
  origen: Punto | null;
  destino: Punto | null;
  ruta: ResultadoRuta | null;
}

/** Local JSON export (there is no `POST /api/analisis/escenarios` yet). */
export function exportarEscenario(datos: DatosExportacion) {
  const { ruta } = datos;
  return {
    formato: "alerta-crucena/escenario",
    version: 1,
    nombre: datos.nombre.trim() || "Escenario sin nombre",
    generadoEn: datos.generadoEn.toISOString(),
    grafo: datos.grafo,
    tramos: datos.tramos,
    ruta: ruta && datos.origen && datos.destino
      ? {
          origen: datos.origen,
          destino: datos.destino,
          estado: ruta.estado,
          ...(ruta.estado === "ok" ? { tramos: ruta.tramos, duracionS: ruta.duracionS, distanciaM: ruta.distanciaM } : {}),
        }
      : null,
    nota: "Escenario simulado en el navegador con alerta-core. Todavía no se guarda en la API (falta POST /api/analisis/escenarios).",
  };
}
