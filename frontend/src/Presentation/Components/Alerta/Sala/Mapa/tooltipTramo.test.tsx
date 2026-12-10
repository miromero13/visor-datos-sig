import { act, render, renderHook, screen, waitFor } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import type { Map as GLMap } from "maplibre-gl";
import { FakeMap } from "@/test/maplibreMock";
import { longitudLineaM, textoTooltipTramo } from "./textoTramo";
import { useTooltipTramo } from "./useTooltipTramo";
import { TooltipTramo } from "./TooltipTramo";

/** Tooltip of a segment under the pointer (T54, S29 phase 1 item 8; design 01 l.855): name, index, class, length, restriction. */

const linea: GeoJSON.LineString = { type: "LineString", coordinates: [[-63.18, -17.78], [-63.18, -17.77]] };

describe("longitudLineaM", () => {
  it("measures a LineString along the ground", () => {
    expect(Math.round(longitudLineaM(linea))).toBe(1112);
    expect(longitudLineaM({ type: "LineString", coordinates: [[-63.18, -17.78]] })).toBe(0);
  });
});

describe("textoTooltipTramo", () => {
  it("joins the known data of the segment and its current restriction", () => {
    expect(textoTooltipTramo({ idTramo: 7, nombre: "Avenida Banzer", indiceSusceptibilidad: 0.724, nivelSusceptibilidad: "Alta", longitudM: 340.4 }, { tipo: "Bloqueo", factor: null, hasta: "2026-12-10T22:30:00Z" })).toEqual({
      titulo: "Avenida Banzer · tramo 7",
      detalle: "Índice de susceptibilidad 0,72 (alta) · 340 m · Bloqueo vigente hasta las 18:30",
    });
    expect(textoTooltipTramo({ idTramo: 8, nombre: null, clase: "secondary", longitudM: 90 }, { tipo: "Penalizacion", factor: 3000, hasta: null }).detalle)
      .toBe("Vía secondary · 90 m · Penalización ×3 vigente");
  });

  it("uses the geometry length and omits what is unknown, without inventing figures", () => {
    expect(textoTooltipTramo({ idTramo: 9, geometria: linea }, null)).toEqual({ titulo: "Calle sin nombre · tramo 9", detalle: "1112 m" });
    expect(textoTooltipTramo({ idTramo: 9 }, null)).toEqual({ titulo: "Calle sin nombre · tramo 9", detalle: "" });
    expect(textoTooltipTramo({ idTramo: 9, nivelSusceptibilidad: "media" }, { tipo: "Penalizacion", factor: 1500, hasta: null }).detalle).toBe("Susceptibilidad media · Penalización ×1,5 vigente");
  });

  it("adds the hint line when given", () => {
    expect(textoTooltipTramo({ idTramo: 9 }, null, "Clic para asociar o quitar del reporte actual").pista).toBe("Clic para asociar o quitar del reporte actual");
  });
});

describe("TooltipTramo", () => {
  it("renders nothing without a segment", () => {
    const { container } = render(<TooltipTramo tooltip={null} />);
    expect(container).toBeEmptyDOMElement();
  });

  it("renders the title, detail and hint near the pointer", () => {
    render(<TooltipTramo tooltip={{ x: 100, y: 50, titulo: "Avenida Banzer · tramo 7", detalle: "340 m", pista: "Clic para asociar" }} />);
    const tip = screen.getByRole("tooltip");
    expect(tip).toHaveTextContent("Avenida Banzer · tramo 7340 mClic para asociar");
    expect(tip.style.left).toBe("114px");
    expect(tip.style.top).toBe("64px");
  });
});

const mapa = () => {
  const fake = new FakeMap({});
  ["sala-restricciones-line", "analisis-susceptibilidad-line"].forEach((id) => fake.layers.set(id, { id }));
  return { fake, map: fake as unknown as GLMap };
};
const mover = (fake: FakeMap, x = 200, y = 120) => act(() => { fake.emit("mousemove", { point: { x, y }, originalEvent: { clientX: x + 16, clientY: y + 76 } }); });

describe("useTooltipTramo", () => {
  it("shows the segment under the pointer with its feature data, restriction, /api/tramos length and highlight", async () => {
    const { fake, map } = mapa();
    fake.hits = [{ geometry: linea, properties: { idTramo: 7, indice: 0.5, clase: "Media" } }];
    const obtenerGeometria = vi.fn(async () => ({ type: "FeatureCollection" as const, features: [{ type: "Feature" as const, id: 7, geometry: linea, properties: { idTramo: 7 } }], desconocidos: [] }));
    const { result } = renderHook(() => useTooltipTramo({
      map, capas: ["sala-restricciones-line", "analisis-susceptibilidad-line", "no-existe"],
      restricciones: [{ idTramo: 7, tipo: "Bloqueo", factor: null, desde: "2026-12-10T19:00:00Z", hasta: null }],
      infoTramo: (id) => (id === 7 ? { idTramo: 7, nombre: "Calle Junín" } : undefined),
      obtenerGeometria,
    }));
    mover(fake);
    expect(result.current).toEqual({ x: 216, y: 196, titulo: "Calle Junín · tramo 7", detalle: "Índice de susceptibilidad 0,50 (media) · Bloqueo vigente" });
    await waitFor(() => expect(result.current?.detalle).toBe("Índice de susceptibilidad 0,50 (media) · 1112 m · Bloqueo vigente"));
    expect(result.current).toMatchObject({ x: 216, y: 196, titulo: "Calle Junín · tramo 7" });
    expect(fake.sources.get("sala-tramo-hover").data.features[0].geometry).toEqual(linea);
  });

  it("asks /api/tramos for a segment without geometry, once", async () => {
    const { fake, map } = mapa();
    fake.hits = [{ geometry: { type: "Point", coordinates: [0, 0] }, properties: { idTramo: 12 } }];
    const obtenerGeometria = vi.fn(async () => ({ type: "FeatureCollection" as const, features: [{ type: "Feature" as const, id: 12, geometry: linea, properties: { idTramo: 12 } }], desconocidos: [] }));
    const { result } = renderHook(() => useTooltipTramo({ map, capas: ["sala-restricciones-line"], restricciones: [], obtenerGeometria }));
    mover(fake);
    await waitFor(() => expect(result.current?.detalle).toBe("1112 m"));
    mover(fake, 210, 125);
    expect(obtenerGeometria).toHaveBeenCalledTimes(1);
    expect(obtenerGeometria).toHaveBeenCalledWith([12]);
  });

  it("hides with no segment under the pointer and when the pointer leaves the map", () => {
    const { fake, map } = mapa();
    fake.hits = [{ geometry: linea, properties: { idTramo: 7 } }];
    const { result } = renderHook(() => useTooltipTramo({ map, capas: ["sala-restricciones-line"], restricciones: [], obtenerGeometria: () => new Promise(() => {}) }));
    mover(fake);
    expect(result.current).not.toBeNull();
    fake.hits = [{ geometry: linea, properties: { otro: 1 } }];
    mover(fake);
    expect(result.current).toBeNull();
    expect(fake.sources.get("sala-tramo-hover").data.features).toHaveLength(0);
    fake.hits = [{ geometry: linea, properties: { idTramo: 7 } }];
    mover(fake);
    act(() => { fake.emit("mouseout"); });
    expect(result.current).toBeNull();
  });

  it("stops listening when disabled or unmounted", () => {
    const { fake, map } = mapa();
    fake.hits = [{ geometry: linea, properties: { idTramo: 7 } }];
    const { result, rerender, unmount } = renderHook(({ activo }) => useTooltipTramo({ map, capas: ["sala-restricciones-line"], restricciones: [], activo, obtenerGeometria: () => new Promise(() => {}) }), { initialProps: { activo: false } });
    mover(fake);
    expect(result.current).toBeNull();
    rerender({ activo: true });
    mover(fake);
    expect(result.current).not.toBeNull();
    unmount();
    expect(fake.handlers.get("mousemove")?.size ?? 0).toBe(0);
  });
});
