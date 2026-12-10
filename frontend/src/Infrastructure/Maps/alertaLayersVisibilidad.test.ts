import { describe, expect, it } from "vitest";
import { FakeMap } from "@/test/maplibreMock";
import type { Map as GLMap } from "maplibre-gl";
import { PREFIJO_CAPA_SALA, aplicarVisibilidadSala, dibujarEjecucionesSala, dibujarIncidentesSala, dibujarOrdenesSala, dibujarRestriccionesSala, dibujarTramosPropuestos, type GrupoCapaSala } from "./alertaLayers";

/** Layer visibility of the Sala (T41c, S15). The fake map has no getStyle: each test stubs it from the layers it holds. */

const todas = (valor: boolean): Record<GrupoCapaSala, boolean> => ({ incidentes: valor, restricciones: valor, ordenes: valor, ejecuciones: valor });

function mapaConCapas() {
  const fake = new FakeMap({});
  (fake as unknown as { getStyle: () => unknown }).getStyle = () => ({ layers: [...fake.layers.values()].map((l) => ({ id: l.id })) });
  const map = fake as unknown as GLMap;
  dibujarIncidentesSala(map, [], null);
  dibujarRestriccionesSala(map, []);
  dibujarTramosPropuestos(map, "sugeridos", null);
  dibujarTramosPropuestos(map, "remapeo", null);
  dibujarOrdenesSala(map, [], null);
  dibujarEjecucionesSala(map, null);
  fake.layers.set("base-roads", { id: "base-roads" });
  return fake;
}

const visibilidad = (fake: FakeMap) => new Map(fake.setLayoutProperty.mock.calls.map(([id, prop, valor]) => { expect(prop).toBe("visibility"); return [id as string, valor as string]; }));

describe("aplicarVisibilidadSala", () => {
  it("maps each group to the layers drawn by its dibujar function", () => {
    expect(PREFIJO_CAPA_SALA).toEqual({
      incidentes: ["sala-incidentes"],
      restricciones: ["sala-restricciones"],
      ordenes: ["sala-ordenes"],
      ejecuciones: ["sala-ejecuciones"],
    });
  });

  it("hides every layer of a hidden group and shows the rest; base map and proposed segments are untouched", () => {
    const fake = mapaConCapas();
    aplicarVisibilidadSala(fake as unknown as GLMap, { incidentes: true, restricciones: false, ordenes: true, ejecuciones: false });
    expect(Object.fromEntries(visibilidad(fake))).toEqual({
      "sala-incidentes-circle": "visible",
      "sala-restricciones-casing": "none",
      "sala-restricciones-line": "none",
      "sala-restricciones-penalizadas-line": "none",
      "sala-ordenes-circle": "visible",
      "sala-ejecuciones-circle": "none",
    });
  });

  it("shows everything again", () => {
    const fake = mapaConCapas();
    aplicarVisibilidadSala(fake as unknown as GLMap, todas(true));
    expect([...visibilidad(fake).values()].every((v) => v === "visible")).toBe(true);
    expect(visibilidad(fake).size).toBe(6);
  });

  it("is safe when the style is not loaded or has no layers", () => {
    const sinEstilo = new FakeMap({});
    expect(() => aplicarVisibilidadSala(sinEstilo as unknown as GLMap, todas(false))).not.toThrow();
    (sinEstilo as unknown as { getStyle: () => unknown }).getStyle = () => undefined;
    expect(() => aplicarVisibilidadSala(sinEstilo as unknown as GLMap, todas(false))).not.toThrow();
    (sinEstilo as unknown as { getStyle: () => unknown }).getStyle = () => ({});
    aplicarVisibilidadSala(sinEstilo as unknown as GLMap, todas(false));
    expect(sinEstilo.setLayoutProperty).not.toHaveBeenCalled();
  });
});
