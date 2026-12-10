import type { Map as GLMap } from "maplibre-gl";
import {
  CAPA_SALA_CAIDA,
  CAPA_SALA_DESTELLO,
  CAPA_SALA_DIBUJO,
  CAPA_SALA_PULSO,
  CAPA_SALA_SIMBOLOS,
  COLOR_SALA_ACENTO,
  dibujarDestellosSala,
  dibujarRestriccionesNuevas,
} from "./alertaLayers";

/**
 * Animations of the Sala map (design 01 l.86-96, T54): pending pulse, drop of a new report, flash on selection, restriction
 * draw-in. One frame loop drives them through paint properties (no per-frame data upload). With
 * `prefers-reduced-motion: reduce` nothing moves and the pulse is hidden, like the artboard.
 */

export const PERIODO_PULSO_MS = 2400;
export const DURACION_CAIDA_MS = 550;
export const DURACION_DESTELLO_MS = 1400;
export const DURACION_DIBUJO_MS = 900;
/** Base radius (px) of the pulse ring and of the flash ring (artboard r=5 and r=8). */
const RADIO_PULSO = 5;
const RADIO_DESTELLO = 8;

/** CSS `cubic-bezier(x1, y1, x2, y2)` as a function of progress in [0, 1]. */
export function cubicBezier(x1: number, y1: number, x2: number, y2: number): (t: number) => number {
  const cx = 3 * x1, bx = 3 * (x2 - x1) - cx, ax = 1 - cx - bx;
  const cy = 3 * y1, by = 3 * (y2 - y1) - cy, ay = 1 - cy - by;
  const x = (s: number) => ((ax * s + bx) * s + cx) * s;
  const y = (s: number) => ((ay * s + by) * s + cy) * s;
  const dx = (s: number) => (3 * ax * s + 2 * bx) * s + cx;
  return (t: number) => {
    if (t <= 0) return 0;
    if (t >= 1) return 1;
    let s = t;
    for (let i = 0; i < 8; i++) {
      const error = x(s) - t;
      if (Math.abs(error) < 1e-6) break;
      const d = dx(s);
      if (Math.abs(d) < 1e-6) break;
      s -= error / d;
    }
    return y(Math.min(1, Math.max(0, s)));
  };
}

const easeOut = cubicBezier(0, 0, 0.58, 1);
const rebote = cubicBezier(0.2, 1.4, 0.4, 1);

/** `@keyframes pulse`: scale 1 → 3.2, opacity 0.8 → 0, ease-out, repeating. */
export function framePulso(ms: number) {
  const e = easeOut((((ms % PERIODO_PULSO_MS) + PERIODO_PULSO_MS) % PERIODO_PULSO_MS) / PERIODO_PULSO_MS);
  return { escala: 1 + 2.2 * e, opacidad: 0.8 * (1 - e) };
}

/** `@keyframes drop`: from 18 px above to rest, `cubic-bezier(.2,1.4,.4,1)` (overshoots a little). */
export function frameCaida(ms: number) {
  if (ms >= DURACION_CAIDA_MS) return { desplazamiento: 0, terminado: true };
  const y = -18 * (1 - rebote(Math.max(0, ms) / DURACION_CAIDA_MS));
  return { desplazamiento: Object.is(y, -0) ? 0 : y, terminado: false };
}

/** `@keyframes flash`: scale 0.4 → 4, opacity 1 → 0, ease-out. */
export function frameDestello(ms: number) {
  const t = Math.min(1, Math.max(0, ms) / DURACION_DESTELLO_MS);
  const e = easeOut(t);
  return { escala: 0.4 + 3.6 * e, opacidad: 1 - e, terminado: t >= 1 };
}

/** `@keyframes restrin`: stroke from 16 px at 0.4 opacity to the 5 px resting line. */
export function frameDibujo(ms: number) {
  const t = Math.min(1, Math.max(0, ms) / DURACION_DIBUJO_MS);
  const e = easeOut(t);
  return { ancho: 16 + (5 - 16) * e, opacidad: 0.4 + 0.6 * e, terminado: t >= 1 };
}

export function prefiereMovimientoReducido(): boolean {
  return typeof window !== "undefined" && typeof window.matchMedia === "function" && window.matchMedia("(prefers-reduced-motion: reduce)").matches;
}

export interface RelojAnimacion {
  ahora(): number;
  cuadro(callback: (ms: number) => void): number;
  cancelar(id: number): void;
}

export const relojNavegador: RelojAnimacion = {
  ahora: () => performance.now(),
  cuadro: (callback) => requestAnimationFrame(callback),
  cancelar: (id) => cancelAnimationFrame(id),
};

interface Destello { lat: number; lon: number; color: string; inicio: number }
type MapaConFiltro = GLMap & { setFilter?: (id: string, filtro: unknown) => void };

/**
 * Drives the Sala map animations on one map. Create once per map; call `iniciarPulso()` after the symbol layers exist
 * (`dibujarIncidentesSimbolosSala`), `caida(id)` when a report arrives, `destello(lat, lon)` when one is selected, and
 * `dibujarRestricciones(...)` when restrictions are activated. `detener()` on unmount.
 */
export class AnimacionesSala {
  private readonly map: MapaConFiltro;
  private readonly reloj: RelojAnimacion;
  private readonly reducido: () => boolean;
  private cuadroPendiente: number | null = null;
  private pulsando = false;
  private caidaActual: { id: string; inicio: number } | null = null;
  private destellos: Destello[] = [];
  private dibujoInicio: number | null = null;

  constructor(map: GLMap, opciones: { reloj?: RelojAnimacion; movimientoReducido?: () => boolean } = {}) {
    this.map = map as MapaConFiltro;
    this.reloj = opciones.reloj ?? relojNavegador;
    this.reducido = opciones.movimientoReducido ?? prefiereMovimientoReducido;
  }

  iniciarPulso() {
    if (this.reducido()) {
      this.pulsando = false;
      this.visibilidad(CAPA_SALA_PULSO, "none");
      return;
    }
    this.pulsando = true;
    this.visibilidad(CAPA_SALA_PULSO, "visible");
    this.programar();
  }

  /** Drops the report `id` into place; with reduced motion it simply stays where it is. */
  caida(id: string) {
    if (this.reducido() || typeof this.map.setFilter !== "function") return;
    if (this.caidaActual) this.terminarCaida();
    this.caidaActual = { id, inicio: this.reloj.ahora() };
    this.map.setFilter(CAPA_SALA_CAIDA, ["==", ["get", "id"], id]);
    this.map.setFilter(CAPA_SALA_SIMBOLOS, ["!=", ["get", "id"], id]);
    this.programar();
  }

  destello(lat: number, lon: number, color = COLOR_SALA_ACENTO) {
    if (this.reducido()) return;
    this.destellos = [...this.destellos, { lat, lon, color, inicio: this.reloj.ahora() }];
    dibujarDestellosSala(this.map, this.destellos);
    this.programar();
  }

  dibujarRestricciones(restricciones: Array<{ idTramo: number; tipo: string; geometria?: GeoJSON.LineString | null }>) {
    if (this.reducido() || !restricciones.some((r) => r.geometria)) return;
    dibujarRestriccionesNuevas(this.map, restricciones);
    this.dibujoInicio = this.reloj.ahora();
    this.programar();
  }

  detener() {
    this.pulsando = false;
    if (this.cuadroPendiente !== null) this.reloj.cancelar(this.cuadroPendiente);
    this.cuadroPendiente = null;
    if (this.caidaActual) this.terminarCaida();
    if (this.destellos.length) { this.destellos = []; dibujarDestellosSala(this.map, []); }
    if (this.dibujoInicio !== null) { this.dibujoInicio = null; dibujarRestriccionesNuevas(this.map, null); }
  }

  private visibilidad(capa: string, valor: "visible" | "none") {
    if (this.map.getLayer(capa)) this.map.setLayoutProperty(capa, "visibility", valor);
  }

  private pintar(capa: string, propiedad: Parameters<GLMap["setPaintProperty"]>[1], valor: number | [number, number]) {
    if (this.map.getLayer(capa)) this.map.setPaintProperty(capa, propiedad, valor);
  }

  private terminarCaida() {
    this.caidaActual = null;
    this.map.setFilter?.(CAPA_SALA_CAIDA, ["==", ["get", "id"], ""]);
    this.map.setFilter?.(CAPA_SALA_SIMBOLOS, null);
  }

  private activo() {
    return this.pulsando || this.caidaActual !== null || this.destellos.length > 0 || this.dibujoInicio !== null;
  }

  private programar() {
    if (this.cuadroPendiente !== null || !this.activo()) return;
    this.cuadroPendiente = this.reloj.cuadro((ms) => {
      this.cuadroPendiente = null;
      this.cuadro(ms);
      this.programar();
    });
  }

  private cuadro(ms: number) {
    if (this.pulsando) {
      const p = framePulso(ms);
      this.pintar(CAPA_SALA_PULSO, "circle-radius", RADIO_PULSO * p.escala);
      this.pintar(CAPA_SALA_PULSO, "circle-stroke-opacity", p.opacidad);
    }
    if (this.caidaActual) {
      const c = frameCaida(ms - this.caidaActual.inicio);
      if (c.terminado) this.terminarCaida();
      else this.pintar(CAPA_SALA_CAIDA, "icon-translate", [0, c.desplazamiento]);
    }
    if (this.destellos.length) {
      const vivos = this.destellos.filter((d) => ms - d.inicio < DURACION_DESTELLO_MS);
      if (vivos.length !== this.destellos.length) { this.destellos = vivos; dibujarDestellosSala(this.map, vivos); }
      if (vivos.length) {
        // One paint for every flash on screen: the newest one leads (flashes rarely overlap in time).
        const d = frameDestello(ms - vivos[vivos.length - 1].inicio);
        this.pintar(CAPA_SALA_DESTELLO, "circle-radius", RADIO_DESTELLO * d.escala);
        this.pintar(CAPA_SALA_DESTELLO, "circle-stroke-opacity", d.opacidad);
      }
    }
    if (this.dibujoInicio !== null) {
      const d = frameDibujo(ms - this.dibujoInicio);
      if (d.terminado) { this.dibujoInicio = null; dibujarRestriccionesNuevas(this.map, null); }
      else {
        this.pintar(CAPA_SALA_DIBUJO, "line-width", d.ancho);
        this.pintar(CAPA_SALA_DIBUJO, "line-opacity", d.opacidad);
      }
    }
  }
}
