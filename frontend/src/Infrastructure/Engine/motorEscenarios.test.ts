import { beforeEach, describe, expect, it } from "vitest";
import { MAX_AJUSTE_RUTA_CM, MAX_AJUSTE_TOQUE_CM, crearMotor, type AlertaCoreModule } from "./motorEscenarios";
import type { TramoEscenario } from "@/Application/Services/escenarios";
import { alertaCoreMock, core, resetCore } from "@/test/alertaCoreMock";

const mod = alertaCoreMock as unknown as AlertaCoreModule;
const plaza = { lat: -17.7834, lon: -63.1821 };
const destino = { lat: -17.79, lon: -63.17 };
const instante = new Date("2026-12-09T15:00:00Z");
const t = Date.parse("2026-12-09T15:00:00Z") / 1000;
const manual = (idTramo: number, tipo: TramoEscenario["tipo"], factor: number | null = null): TramoEscenario => ({ idTramo, tipo, factor, origen: "manual", desde: null, hasta: null });

function relojDe(...valores: number[]) {
  return () => valores.shift() ?? 0;
}

beforeEach(resetCore);

describe("crearMotor", () => {
  it("loads the graph bytes once and exposes its metadata", () => {
    const motor = crearMotor(mod, new Uint8Array([1, 2, 3]));
    expect(core.loads).toBe(1);
    expect(motor.info).toEqual({ nodos: 30056, aristas: 74871, fechaOsm: "2026-12-07T21:21:35.000Z", versionMotor: "0.1.0" });
  });

  it("routes between points with A*, the API's 250 m snap, and the scenario's segments as restrictions", () => {
    const motor = crearMotor(mod, new Uint8Array([1]), relojDe(10, 12.5));
    const vigente: TramoEscenario = { idTramo: 11, tipo: "Bloqueo", factor: null, origen: "vigente", desde: "2026-12-09T10:00:00Z", hasta: "2026-12-09T22:00:00Z" };
    const r = motor.ruta(plaza, destino, [vigente, manual(13, "Penalizacion", 2500)], instante);
    expect(core.routeCalls).toHaveLength(1);
    const call = core.routeCalls[0];
    expect(call.from).toEqual({ lat_e7: -177834000, lon_e7: -631821000 });
    expect(call.to).toEqual({ lat_e7: -177900000, lon_e7: -631700000 });
    expect(call.maxSnapCm).toBe(MAX_AJUSTE_RUTA_CM);
    expect(MAX_AJUSTE_RUTA_CM).toBe(25000);
    expect(call.algorithm).toBe("astar");
    expect(call.restrictions.t).toBe(t);
    expect(call.restrictions.items).toEqual([
      { segment_id: 11, kind: "Bloqueo", desde: Date.parse("2026-12-09T10:00:00Z") / 1000, hasta: Date.parse("2026-12-09T22:00:00Z") / 1000 },
      { segment_id: 13, kind: "Penalizacion", factor_permille: 2500, desde: 0, hasta: Number.MAX_SAFE_INTEGER },
    ]);
    expect(call.restrictions.freed).toBe(true);
    expect(r).toEqual({
      estado: "ok",
      geometria: { type: "LineString", coordinates: [[-63.1821, -17.7834], [-63.19, -17.8], [-63.17, -17.79]] },
      tramos: [12],
      duracionS: 150,
      distanciaM: 2600,
      ms: 2.5,
      desconocidos: [],
    });
  });

  it("reports SinRuta, out-of-network ends and unknown segments", () => {
    const motor = crearMotor(mod, new Uint8Array([1]), relojDe(0, 1, 0, 1, 0, 1));
    expect(motor.ruta(plaza, destino, [manual(11, "Bloqueo"), manual(12, "Bloqueo"), manual(999, "Bloqueo")], instante)).toEqual({ estado: "SinRuta", ms: 1, desconocidos: [999] });
    expect(motor.ruta({ lat: -16, lon: -63 }, destino, [], instante)).toEqual({ estado: "OrigenFueraDeRed", distanciaM: 987.65, ms: 1, desconocidos: [] });
    expect(motor.ruta(plaza, { lat: -16, lon: -63 }, [], instante)).toEqual({ estado: "DestinoFueraDeRed", distanciaM: null, ms: 1, desconocidos: [] });
    expect(core.restrictions.every((r) => r.freed)).toBe(true);
  });

  it("does not apply a vigente restriction outside its window", () => {
    const motor = crearMotor(mod, new Uint8Array([1]));
    const futura: TramoEscenario = { idTramo: 11, tipo: "Bloqueo", factor: null, origen: "vigente", desde: "2026-12-09T18:00:00Z", hasta: null };
    const r = motor.ruta(plaza, destino, [futura], instante);
    expect(r.estado === "ok" && r.tramos).toEqual([11]);
  });

  it("snaps a tapped point to a segment within 50 m", () => {
    const motor = crearMotor(mod, new Uint8Array([1]));
    expect(MAX_AJUSTE_TOQUE_CM).toBe(5000);
    expect(motor.ajustar(plaza)).toEqual({ idTramo: 11, punto: plaza, distanciaM: 12.34 });
    expect(motor.ajustar({ lat: -16, lon: -63 })).toBeNull();
  });

  it("returns a segment's geometry as a MultiLineString, or null when unknown", () => {
    const motor = crearMotor(mod, new Uint8Array([1]));
    expect(motor.geometriaTramo(11)).toEqual({ type: "MultiLineString", coordinates: [[[-63.1821, -17.7834], [-63.17, -17.79]]] });
    expect(motor.geometriaTramo(999)).toBeNull();
  });

  it("computes accessibility per H3 cell from service points, skipping out-of-network services like the API (V40)", () => {
    const motor = crearMotor(mod, new Uint8Array([1]), relojDe(5, 9));
    const fuera = { lat: -16, lon: -63 };
    const r = motor.accesibilidad([plaza, fuera], [manual(11, "Bloqueo")], instante);
    expect(core.accessCalls[0].ids).toEqual([]);
    expect(core.accessCalls[0].points).toEqual([{ lat_e7: -177834000, lon_e7: -631821000 }]);
    expect(core.accessCalls[0].resolution).toBe(9);
    expect(core.accessCalls[0].maxSnapCm).toBe(MAX_AJUSTE_RUTA_CM);
    expect(r).toEqual({
      celdas: 2,
      sinRuta: 1,
      ms: 4,
      serviciosEnRed: 1,
      serviciosFueraDeRed: 1,
      detalle: [
        { idHex: "898b221a42fffff", costoMs: 60_000, minutos: 1 },
        { idHex: "898b221a43fffff", costoMs: null, minutos: null },
      ],
    });
  });

  it("frees the graph", () => {
    const motor = crearMotor(mod, new Uint8Array([1]));
    motor.liberar();
    expect(core.graphs[0].freed).toBe(true);
  });
});
