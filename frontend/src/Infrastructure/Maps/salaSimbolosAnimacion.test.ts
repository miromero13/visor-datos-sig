import { describe, expect, it, vi } from "vitest";
import type { Map as GLMap } from "maplibre-gl";
import { FakeMap } from "@/test/maplibreMock";
import {
  AnimacionesSala,
  DURACION_CAIDA_MS,
  DURACION_DESTELLO_MS,
  DURACION_DIBUJO_MS,
  PERIODO_PULSO_MS,
  frameCaida,
  frameDestello,
  frameDibujo,
  framePulso,
  prefiereMovimientoReducido,
} from "./salaSimbolosAnimacion";
import {
  CAPA_SALA_CAIDA,
  CAPA_SALA_DESTELLO,
  CAPA_SALA_DIBUJO,
  CAPA_SALA_PULSO,
  CAPA_SALA_SIMBOLOS,
  dibujarIncidentesSimbolosSala,
} from "./alertaLayers";

/** Animations of the Sala map (T54, S29; design 01 l.86-96): pulse, drop, flash, restriction draw; none with reduced motion. */

const cerca = (a: number, b: number) => expect(Math.abs(a - b)).toBeLessThan(0.01);

describe("frames", () => {
  it("pulse: a ring grows from 1× to 3.2× and fades from 0.8 to 0 every 2.4 s", () => {
    expect(PERIODO_PULSO_MS).toBe(2400);
    const inicio = framePulso(0);
    cerca(inicio.escala, 1);
    cerca(inicio.opacidad, 0.8);
    const casiFin = framePulso(PERIODO_PULSO_MS - 1);
    expect(casiFin.escala).toBeGreaterThan(3.1);
    expect(casiFin.opacidad).toBeLessThan(0.01);
    expect(framePulso(PERIODO_PULSO_MS + 100)).toEqual(framePulso(100));
  });

  it("drop: falls 18 px in 0.55 s with an overshoot, then rests", () => {
    expect(DURACION_CAIDA_MS).toBe(550);
    expect(frameCaida(0)).toEqual({ desplazamiento: -18, terminado: false });
    const medio = frameCaida(DURACION_CAIDA_MS / 2);
    expect(medio.terminado).toBe(false);
    expect(Math.min(...Array.from({ length: 55 }, (_, i) => frameCaida(i * 10).desplazamiento)) < 0).toBe(true);
    expect(Math.max(...Array.from({ length: 55 }, (_, i) => frameCaida(i * 10).desplazamiento))).toBeGreaterThan(0);
    expect(frameCaida(DURACION_CAIDA_MS)).toEqual({ desplazamiento: 0, terminado: true });
  });

  it("flash: grows from 0.4× to 4× and fades out in 1.4 s", () => {
    expect(DURACION_DESTELLO_MS).toBe(1400);
    const inicio = frameDestello(0);
    cerca(inicio.escala, 0.4);
    cerca(inicio.opacidad, 1);
    expect(inicio.terminado).toBe(false);
    const fin = frameDestello(DURACION_DESTELLO_MS);
    cerca(fin.escala, 4);
    cerca(fin.opacidad, 0);
    expect(fin.terminado).toBe(true);
  });

  it("restriction draw: from 16 px at 0.4 opacity to the resting line in 0.9 s", () => {
    expect(DURACION_DIBUJO_MS).toBe(900);
    expect(frameDibujo(0)).toMatchObject({ ancho: 16, opacidad: 0.4, terminado: false });
    expect(frameDibujo(DURACION_DIBUJO_MS)).toMatchObject({ ancho: 5, opacidad: 1, terminado: true });
  });
});

describe("prefiereMovimientoReducido", () => {
  it("reads the prefers-reduced-motion media query, false without matchMedia", () => {
    const original = window.matchMedia;
    window.matchMedia = vi.fn((q: string) => ({ matches: q === "(prefers-reduced-motion: reduce)" }) as MediaQueryList);
    expect(prefiereMovimientoReducido()).toBe(true);
    window.matchMedia = vi.fn(() => ({ matches: false }) as unknown as MediaQueryList);
    expect(prefiereMovimientoReducido()).toBe(false);
    (window as unknown as { matchMedia?: unknown }).matchMedia = undefined;
    expect(prefiereMovimientoReducido()).toBe(false);
    window.matchMedia = original;
  });
});

/** A manual frame clock: `avanzar(ms)` runs the pending frame callbacks at the new time. */
function reloj() {
  let t = 0;
  let siguiente = 1;
  const pendientes = new Map<number, (ms: number) => void>();
  return {
    ahora: () => t,
    cuadro: (cb: (ms: number) => void) => { const id = siguiente++; pendientes.set(id, cb); return id; },
    cancelar: (id: number) => { pendientes.delete(id); },
    avanzar(ms: number) {
      t += ms;
      const lote = [...pendientes.values()];
      pendientes.clear();
      lote.forEach((cb) => cb(t));
    },
    pendientes: () => pendientes.size,
  };
}

function mapa() {
  const fake = new FakeMap({});
  const extra = fake as unknown as Record<string, unknown>;
  extra.hasImage = () => true;
  extra.addImage = vi.fn();
  extra.setFilter = vi.fn();
  const map = fake as unknown as GLMap;
  dibujarIncidentesSimbolosSala(map, [{ id: "a", lat: -17.78, lon: -63.18, estado: "Pendiente", tipo: "Calle anegada" }], null);
  return { fake, map, setFilter: extra.setFilter as ReturnType<typeof vi.fn> };
}
const pintura = (fake: FakeMap, capa: string, prop: string) => fake.setPaintProperty.mock.calls.filter(([id, p]) => id === capa && p === prop).map(([, , v]) => v);

describe("AnimacionesSala", () => {
  it("pulses the pending ring every frame until stopped", () => {
    const { fake, map } = mapa();
    const r = reloj();
    const anim = new AnimacionesSala(map, { reloj: r, movimientoReducido: () => false });
    anim.iniciarPulso();
    expect(fake.setLayoutProperty).toHaveBeenCalledWith(CAPA_SALA_PULSO, "visibility", "visible");
    r.avanzar(600);
    r.avanzar(600);
    expect(pintura(fake, CAPA_SALA_PULSO, "circle-radius").length).toBe(2);
    expect(pintura(fake, CAPA_SALA_PULSO, "circle-stroke-opacity").length).toBe(2);
    anim.detener();
    expect(r.pendientes()).toBe(0);
  });

  it("drops a new report: it leaves the resting layer, falls on its own layer and comes back", () => {
    const { fake, map, setFilter } = mapa();
    const r = reloj();
    const anim = new AnimacionesSala(map, { reloj: r, movimientoReducido: () => false });
    anim.caida("a");
    expect(setFilter).toHaveBeenCalledWith(CAPA_SALA_CAIDA, ["==", ["get", "id"], "a"]);
    expect(setFilter).toHaveBeenCalledWith(CAPA_SALA_SIMBOLOS, ["!=", ["get", "id"], "a"]);
    r.avanzar(100);
    expect(pintura(fake, CAPA_SALA_CAIDA, "icon-translate").length).toBe(1);
    r.avanzar(DURACION_CAIDA_MS);
    expect(setFilter).toHaveBeenLastCalledWith(CAPA_SALA_SIMBOLOS, null);
    expect(setFilter).toHaveBeenCalledWith(CAPA_SALA_CAIDA, ["==", ["get", "id"], ""]);
    expect(r.pendientes()).toBe(0);
  });

  it("flashes a point on its own source and clears it when done", () => {
    const { fake, map } = mapa();
    const r = reloj();
    const anim = new AnimacionesSala(map, { reloj: r, movimientoReducido: () => false });
    anim.destello(-17.7, -63.1, "#ffffff");
    const fuente = fake.sources.get("sala-incidentes-destello");
    expect(fuente.data.features).toHaveLength(1);
    expect(fuente.data.features[0].geometry.coordinates).toEqual([-63.1, -17.7]);
    expect(fuente.data.features[0].properties.color).toBe("#ffffff");
    r.avanzar(700);
    expect(pintura(fake, CAPA_SALA_DESTELLO, "circle-radius").length).toBe(1);
    r.avanzar(DURACION_DESTELLO_MS);
    expect(fake.sources.get("sala-incidentes-destello").data.features).toHaveLength(0);
  });

  it("draws new restrictions thick and settles them, then clears the overlay", () => {
    const { fake, map } = mapa();
    const r = reloj();
    const anim = new AnimacionesSala(map, { reloj: r, movimientoReducido: () => false });
    const linea: GeoJSON.LineString = { type: "LineString", coordinates: [[-63.18, -17.78], [-63.17, -17.77]] };
    anim.dibujarRestricciones([{ idTramo: 7, tipo: "Bloqueo", geometria: linea }, { idTramo: 8, tipo: "Penalizacion", geometria: null }]);
    expect(fake.sources.get("sala-restricciones-dibujo").data.features).toHaveLength(1);
    r.avanzar(300);
    expect(pintura(fake, CAPA_SALA_DIBUJO, "line-width").length).toBe(1);
    r.avanzar(DURACION_DIBUJO_MS);
    expect(fake.sources.get("sala-restricciones-dibujo").data.features).toHaveLength(0);
  });

  it("does not animate anything with reduced motion and hides the pulse", () => {
    const { fake, map, setFilter } = mapa();
    const r = reloj();
    const anim = new AnimacionesSala(map, { reloj: r, movimientoReducido: () => true });
    anim.iniciarPulso();
    anim.caida("a");
    anim.destello(-17.7, -63.1);
    anim.dibujarRestricciones([{ idTramo: 7, tipo: "Bloqueo", geometria: { type: "LineString", coordinates: [[-63.18, -17.78], [-63.17, -17.77]] } }]);
    expect(fake.setLayoutProperty).toHaveBeenCalledWith(CAPA_SALA_PULSO, "visibility", "none");
    expect(r.pendientes()).toBe(0);
    expect(setFilter).not.toHaveBeenCalled();
    expect(fake.sources.get("sala-incidentes-destello")?.data.features ?? []).toHaveLength(0);
    expect(fake.sources.get("sala-restricciones-dibujo")?.data.features ?? []).toHaveLength(0);
    expect(fake.setPaintProperty).not.toHaveBeenCalled();
  });
});
