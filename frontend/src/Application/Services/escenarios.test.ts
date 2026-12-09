import { describe, expect, it } from "vitest";
import { alternarTramo, exportarEscenario, factorAPermil, tramosDesdeVigentes, type TramoEscenario } from "./escenarios";

const vigente = (idTramo: number, tipo: string, factor: number | null = null) => ({ idTramo, tipo, factor, desde: "2026-12-09T10:00:00Z", hasta: null });

describe("tramosDesdeVigentes", () => {
  it("turns the active restrictions into scenario segments marked as vigente", () => {
    expect(tramosDesdeVigentes([vigente(11, "Bloqueo"), vigente(12, "Penalizacion", 3000)])).toEqual([
      { idTramo: 11, tipo: "Bloqueo", factor: null, origen: "vigente", desde: "2026-12-09T10:00:00Z", hasta: null },
      { idTramo: 12, tipo: "Penalizacion", factor: 3000, origen: "vigente", desde: "2026-12-09T10:00:00Z", hasta: null },
    ]);
  });

  it("skips unknown types and penalties without factor", () => {
    expect(tramosDesdeVigentes([vigente(11, "Otro"), vigente(12, "Penalizacion", null)])).toEqual([]);
  });
});

describe("alternarTramo", () => {
  const base: TramoEscenario[] = tramosDesdeVigentes([vigente(11, "Bloqueo")]);

  it("adds a manual segment", () => {
    expect(alternarTramo(base, 13, "Bloqueo", null)).toEqual([...base, { idTramo: 13, tipo: "Bloqueo", factor: null, origen: "manual", desde: null, hasta: null }]);
  });

  it("removes a segment toggled again with the same type (vigente or manual)", () => {
    expect(alternarTramo(base, 11, "Bloqueo", null)).toEqual([]);
    const conManual = alternarTramo(base, 13, "Penalizacion", 2000);
    expect(alternarTramo(conManual, 13, "Penalizacion", 2000)).toEqual(base);
  });

  it("replaces a segment toggled with the other type by a manual one", () => {
    expect(alternarTramo(base, 11, "Penalizacion", 2000)).toEqual([{ idTramo: 11, tipo: "Penalizacion", factor: 2000, origen: "manual", desde: null, hasta: null }]);
  });
});

describe("factorAPermil", () => {
  it("converts a multiplier to thousandths and rejects values under 1", () => {
    expect(factorAPermil("2")).toBe(2000);
    expect(factorAPermil("1,5")).toBe(1500);
    expect(factorAPermil("1")).toBe(1000);
    expect(factorAPermil("0.9")).toBeNull();
    expect(factorAPermil("abc")).toBeNull();
    expect(factorAPermil("")).toBeNull();
  });
});

describe("exportarEscenario", () => {
  it("builds a versioned JSON document with the graph, the segments and the route", () => {
    const doc = exportarEscenario({
      nombre: "Canal Guapilo",
      generadoEn: new Date("2026-12-09T15:00:00Z"),
      grafo: { idArchivoGrafo: 7, sha256: "ab", fechaInstantaneaOsm: "2026-12-07T21:21:35+00:00" },
      tramos: [{ idTramo: 11, tipo: "Bloqueo", factor: null, origen: "vigente", desde: "2026-12-09T10:00:00Z", hasta: null }],
      origen: { lat: -17.7834, lon: -63.1821 },
      destino: { lat: -17.79, lon: -63.17 },
      ruta: { estado: "ok", geometria: { type: "LineString", coordinates: [] }, tramos: [12], duracionS: 150, distanciaM: 2600, ms: 2.5, desconocidos: [] },
    });
    expect(doc).toEqual({
      formato: "alerta-crucena/escenario",
      version: 1,
      nombre: "Canal Guapilo",
      generadoEn: "2026-12-09T15:00:00.000Z",
      grafo: { idArchivoGrafo: 7, sha256: "ab", fechaInstantaneaOsm: "2026-12-07T21:21:35+00:00" },
      tramos: [{ idTramo: 11, tipo: "Bloqueo", factor: null, origen: "vigente", desde: "2026-12-09T10:00:00Z", hasta: null }],
      ruta: { origen: { lat: -17.7834, lon: -63.1821 }, destino: { lat: -17.79, lon: -63.17 }, estado: "ok", tramos: [12], duracionS: 150, distanciaM: 2600 },
      nota: "Escenario simulado en el navegador con alerta-core. Todavía no se guarda en la API (falta POST /api/analisis/escenarios).",
    });
  });

  it("omits the route when there is none", () => {
    const doc = exportarEscenario({ nombre: "", generadoEn: new Date(0), grafo: { idArchivoGrafo: 1, sha256: "x", fechaInstantaneaOsm: null }, tramos: [], origen: null, destino: null, ruta: null });
    expect(doc.ruta).toBeNull();
    expect(doc.nombre).toBe("Escenario sin nombre");
  });
});
