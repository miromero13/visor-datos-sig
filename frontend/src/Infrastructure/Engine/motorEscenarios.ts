import type * as AlertaCore from "alerta-wasm";
import type { Punto, ResultadoRuta, TramoEscenario } from "@/Application/Services/escenarios";

/**
 * Adapter over alerta-core in WebAssembly (`alerta-wasm`, D43) for the Mesa de escenarios: every recompute runs in the
 * browser, with no API call (V40). Same choices as `POST /api/rutas` (`backend/docs/ruteo.md`): A* and a 250 m snap
 * (`Ruteo__MaxAjusteMetros` default), so a scenario gives the API's result for the same restrictions.
 */
export type AlertaCoreModule = Pick<typeof AlertaCore, "Graph">;

/** Snap of route ends: the API default `Ruteo__MaxAjusteMetros` (250 m). */
export const MAX_AJUSTE_RUTA_CM = 25_000;
/** Snap of a tap on the map to pick a segment. */
export const MAX_AJUSTE_TOQUE_CM = 5_000;
/** H3 resolution of accessibility (`alerta_core::ACCESS_H3_RESOLUTION`). */
export const RESOLUCION_ACCESIBILIDAD = 9;

export interface InfoGrafo { nodos: number; aristas: number; fechaOsm: string | null; versionMotor: string }
export interface Ajuste { idTramo: number; punto: Punto; distanciaM: number }
export interface CeldaAccesibilidad { idHex: string; costoMs: number | null; minutos: number | null }
export interface ResultadoAccesibilidad {
  celdas: number;
  sinRuta: number;
  ms: number;
  serviciosEnRed: number;
  serviciosFueraDeRed: number;
  detalle: CeldaAccesibilidad[];
}
export interface MotorEscenarios {
  info: InfoGrafo;
  ajustar(punto: Punto): Ajuste | null;
  geometriaTramo(idTramo: number): GeoJSON.MultiLineString | null;
  ruta(origen: Punto, destino: Punto, tramos: TramoEscenario[], instante: Date): ResultadoRuta;
  accesibilidad(servicios: Punto[], tramos: TramoEscenario[], instante: Date): ResultadoAccesibilidad;
  liberar(): void;
}

/** Matches C# `Math.Round(grados * 1e7, MidpointRounding.AwayFromZero)` used by `AccesibilidadService` (V40). */
const e7Num = (grados: number) => Math.sign(grados) * Math.round(Math.abs(grados) * 1e7);
const e7 = (p: Punto): AlertaCore.Coord => ({ lat_e7: e7Num(p.lat), lon_e7: e7Num(p.lon) });
const grados = (c: AlertaCore.Coord): [number, number] => [c.lon_e7 / 1e7, c.lat_e7 / 1e7];
const segundos = (iso: string | null, otro: number) => (iso ? Math.floor(Date.parse(iso) / 1000) : otro);
const cm = (valor: number | null) => (valor === null ? null : valor / 100);
/** Matches `ResultadoCelda.Minutos` in `AnalisisModels.cs` (`(ms + 59_999) / 60_000`). */
export const costoMsAMinutos = (costoMs: number | null): number | null => (costoMs === null ? null : Math.floor((costoMs + 59_999) / 60_000));

/** Scenario segments as engine restrictions: vigente ones keep their window, manual ones are always on. */
function restricciones(tramos: TramoEscenario[]): AlertaCore.Restriction[] {
  return tramos.map((t) => ({
    segment_id: t.idTramo,
    kind: t.tipo,
    ...(t.tipo === "Penalizacion" ? { factor_permille: t.factor ?? 1000 } : {}),
    desde: segundos(t.desde, 0),
    hasta: segundos(t.hasta, Number.MAX_SAFE_INTEGER),
  }));
}

export function crearMotor(mod: AlertaCoreModule, bytes: Uint8Array, reloj: () => number = () => performance.now()): MotorEscenarios {
  const graph = mod.Graph.fromBytes(bytes);
  const raw = graph.info();
  const info: InfoGrafo = {
    nodos: raw.node_count,
    aristas: raw.edge_count,
    fechaOsm: raw.osm_snapshot_unix > 0 ? new Date(raw.osm_snapshot_unix * 1000).toISOString() : null,
    versionMotor: raw.engine_version,
  };

  function conRestricciones<T>(tramos: TramoEscenario[], instante: Date, calcular: (rs: AlertaCore.Restrictions) => T): { valor: T; ms: number; desconocidos: number[] } {
    const inicio = reloj();
    const rs = graph.restrictions(restricciones(tramos), Math.floor(instante.getTime() / 1000));
    try {
      const valor = calcular(rs);
      return { valor, ms: Math.round((reloj() - inicio) * 100) / 100, desconocidos: rs.unknownSegments() };
    } finally {
      rs.free();
    }
  }

  return {
    info,
    ajustar(punto) {
      const s = graph.snap(e7(punto), MAX_AJUSTE_TOQUE_CM);
      return s.status === "ok" ? { idTramo: s.segment_id, punto: { lat: s.snapped.lat_e7 / 1e7, lon: s.snapped.lon_e7 / 1e7 }, distanciaM: s.distance_cm / 100 } : null;
    },
    geometriaTramo(idTramo) {
      const lineas = graph.segmentGeometry(idTramo);
      return lineas.length ? { type: "MultiLineString", coordinates: lineas.map((linea) => linea.map(grados)) } : null;
    },
    ruta(origen, destino, tramos, instante) {
      const { valor: r, ms, desconocidos } = conRestricciones(tramos, instante, (rs) => graph.routePoints(e7(origen), e7(destino), MAX_AJUSTE_RUTA_CM, "astar", rs));
      if (r.status === "ok") {
        return { estado: "ok", geometria: { type: "LineString", coordinates: r.geometry.map(grados) }, tramos: r.segments, duracionS: r.cost_ms / 1000, distanciaM: r.length_cm / 100, ms, desconocidos };
      }
      if (r.status === "SinRuta") return { estado: "SinRuta", ms, desconocidos };
      return { estado: r.status, distanciaM: cm(r.nearest_cm), ms, desconocidos };
    },
    accesibilidad(servicios, tramos, instante) {
      // Pre-snap services with MAX_AJUSTE_RUTA_CM (250 m), skipping out-of-network ones exactly like AccesibilidadService.Calcular (V40).
      const enRed: AlertaCore.Coord[] = [];
      let serviciosFueraDeRed = 0;
      for (const s of servicios) {
        const punto = e7(s);
        let ok = false;
        try {
          ok = graph.snap(punto, MAX_AJUSTE_RUTA_CM).status === "ok";
        } catch {
          ok = false;
        }
        if (ok) enRed.push(punto);
        else serviciosFueraDeRed += 1;
      }
      const { valor: celdas, ms } = conRestricciones(tramos, instante, (rs) =>
        graph.accessibility([], enRed, MAX_AJUSTE_RUTA_CM, RESOLUCION_ACCESIBILIDAD, rs),
      );
      const detalle: CeldaAccesibilidad[] = celdas.map((c) => ({
        idHex: c.cell,
        costoMs: c.min_cost_ms,
        minutos: costoMsAMinutos(c.min_cost_ms),
      }));
      return {
        celdas: detalle.length,
        sinRuta: detalle.filter((c) => c.costoMs === null).length,
        ms,
        serviciosEnRed: enRed.length,
        serviciosFueraDeRed,
        detalle,
      };
    },
    liberar() {
      graph.free();
    },
  };
}
