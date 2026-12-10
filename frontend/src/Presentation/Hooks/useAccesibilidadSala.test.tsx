import { act, renderHook } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import type { MotorEscenarios, ResultadoAccesibilidad } from "@/Infrastructure/Engine/motorEscenarios";
import type { RestriccionVigente } from "@/Application/Services/alertaEquipo";
import { resumirAccesibilidad, textoResumenAccesibilidad, useAccesibilidadSala } from "./useAccesibilidadSala";

/** Accessibility recomputed in the browser (alerta-core WASM) after validating or resolving (T54, S29 phase 1 item 15). */

const resultado = (minutos: Array<number | null>, ms = 12): ResultadoAccesibilidad => ({
  celdas: minutos.length, sinRuta: minutos.filter((m) => m === null).length, ms, serviciosEnRed: 2, serviciosFueraDeRed: 0,
  detalle: minutos.map((m, i) => ({ idHex: `h${i}`, costoMs: m === null ? null : m * 60_000, minutos: m })),
});
/** Base without restrictions: 5, 8, 12, 20 min; each restriction makes h1 slower and h2 unreachable. */
const motorFalso = () => {
  const accesibilidad = vi.fn((_s: unknown, tramos: unknown[]) => (tramos.length ? resultado([5, 11, null, 20], 9) : resultado([5, 8, 12, 20], 7)));
  return { motor: { accesibilidad } as unknown as MotorEscenarios, accesibilidad };
};
const hospitales = [{ lat: -17.77, lon: -63.17 }, { lat: -17.79, lon: -63.19 }];
const vigentes: RestriccionVigente[] = [
  { idTramo: 7, tipo: "Bloqueo", factor: null, desde: "2026-12-10T19:00:00Z", hasta: null },
  { idTramo: 8, tipo: "Penalizacion", factor: 3000, desde: "2026-12-10T19:00:00Z", hasta: "2026-12-10T23:00:00Z" },
];
const instante = new Date("2026-12-10T20:00:00Z");

describe("resumirAccesibilidad", () => {
  it("compares the current restrictions with the network without them", () => {
    const { motor, accesibilidad } = motorFalso();
    const r = resumirAccesibilidad(motor, hospitales, vigentes, instante);
    expect(r).toEqual({ celdas: 4, empeoradas: 2, sinRuta: 1, ms: 9, restricciones: 2, calculadoEn: instante });
    expect(accesibilidad).toHaveBeenCalledWith(hospitales, [], instante);
    expect(accesibilidad).toHaveBeenCalledWith(hospitales, [
      { idTramo: 7, tipo: "Bloqueo", factor: null, origen: "vigente", desde: "2026-12-10T19:00:00Z", hasta: null },
      { idTramo: 8, tipo: "Penalizacion", factor: 3000, origen: "vigente", desde: "2026-12-10T19:00:00Z", hasta: "2026-12-10T23:00:00Z" },
    ], instante);
  });
});

describe("textoResumenAccesibilidad", () => {
  it("announces how many hexagons got slower and how many lost their route", () => {
    expect(textoResumenAccesibilidad({ celdas: 4, empeoradas: 2, sinRuta: 1, ms: 9, restricciones: 2, calculadoEn: instante }))
      .toBe("Accesibilidad a hospitales recalculada: 2 de 4 hexágonos tardan más con las restricciones vigentes; 1 sin ruta.");
    expect(textoResumenAccesibilidad({ celdas: 4, empeoradas: 1, sinRuta: 0, ms: 9, restricciones: 1, calculadoEn: instante }))
      .toBe("Accesibilidad a hospitales recalculada: 1 de 4 hexágonos tarda más con las restricciones vigentes.");
    expect(textoResumenAccesibilidad({ celdas: 4, empeoradas: 0, sinRuta: 0, ms: 9, restricciones: 0, calculadoEn: instante }))
      .toBe("Accesibilidad a hospitales recalculada: ningún hexágono empeora con las restricciones vigentes.");
  });
});

describe("useAccesibilidadSala", () => {
  it("recomputes on demand and keeps the last summary with its text", () => {
    const { motor, accesibilidad } = motorFalso();
    const { result } = renderHook(() => useAccesibilidadSala({ motor, servicios: hospitales, ahora: () => instante }));
    expect(result.current.resumen).toBeNull();
    let devuelto: ReturnType<typeof result.current.recalcular> = null;
    act(() => { devuelto = result.current.recalcular(vigentes); });
    expect(devuelto).toMatchObject({ empeoradas: 2, texto: "Accesibilidad a hospitales recalculada: 2 de 4 hexágonos tardan más con las restricciones vigentes; 1 sin ruta." });
    expect(result.current.resumen).toEqual(devuelto);
    act(() => { result.current.recalcular([]); });
    expect(result.current.resumen?.empeoradas).toBe(0);
    // The base network is computed once per engine and services.
    expect(accesibilidad.mock.calls.filter(([, t]) => (t as unknown[]).length === 0)).toHaveLength(2);
  });

  it("returns null without an engine or without hospitals, never a made-up figure", () => {
    const { motor } = motorFalso();
    const sinMotor = renderHook(() => useAccesibilidadSala({ motor: null, servicios: hospitales }));
    expect(sinMotor.result.current.recalcular(vigentes)).toBeNull();
    const sinServicios = renderHook(() => useAccesibilidadSala({ motor, servicios: [] }));
    expect(sinServicios.result.current.recalcular(vigentes)).toBeNull();
    expect(sinServicios.result.current.resumen).toBeNull();
  });

  it("returns null when the engine fails", () => {
    const motor = { accesibilidad: vi.fn(() => { throw new Error("wasm"); }) } as unknown as MotorEscenarios;
    const { result } = renderHook(() => useAccesibilidadSala({ motor, servicios: hospitales }));
    expect(result.current.recalcular(vigentes)).toBeNull();
  });
});
