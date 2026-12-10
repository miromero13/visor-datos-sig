import { act, render, renderHook, screen, waitFor } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import type { Map as GLMap } from "maplibre-gl";
import { FakeMap } from "@/test/maplibreMock";
import { longitudLineaM, textoTooltipTramo } from "./textoTramo";
import { useTooltipTramo } from "./useTooltipTramo";
import { TooltipTramo } from "./TooltipTramo";

/**
 * Tooltip of a segment under the pointer (T54; T65, S31 plan phase 12, user capture tooltip.png): «nombre · barrio»,
 * «Índice de susceptibilidad 0,35 (baja) · 439 m», the current restriction and the hint; on hover and on click.
 */

const linea: GeoJSON.LineString = { type: "LineString", coordinates: [[-63.18, -17.78], [-63.18, -17.77]] };

describe("longitudLineaM", () => {
  it("measures a LineString along the ground", () => {
    expect(Math.round(longitudLineaM(linea))).toBe(1112);
    expect(longitudLineaM({ type: "LineString", coordinates: [[-63.18, -17.78]] })).toBe(0);
  });
});

describe("textoTooltipTramo", () => {
  it("reads as the capture: «nombre · barrio», index with its level and length, as the prototype", () => {
    expect(textoTooltipTramo({ idTramo: 7, nombre: "Doble Vía Santa Cruz de la Sierra-Cotoca", barrio: "San José Obrero", indiceSusceptibilidad: 0.35, nivelSusceptibilidad: "baja", longitudM: 439.2, clase: "trunk" }, null)).toEqual({
      titulo: "Doble Vía Santa Cruz de la Sierra-Cotoca · San José Obrero",
      detalle: "Índice de susceptibilidad 0,35 (baja) · 439 m",
    });
  });

  it("adds the current restriction on its own line", () => {
    expect(textoTooltipTramo({ idTramo: 7, nombre: "Avenida Banzer", indiceSusceptibilidad: 0.724, nivelSusceptibilidad: "Alta", longitudM: 340.4 }, { tipo: "Bloqueo", factor: null, hasta: "2026-12-10T22:30:00Z" })).toEqual({
      titulo: "Avenida Banzer",
      detalle: "Índice de susceptibilidad 0,72 (alta) · 340 m",
      restriccion: "Bloqueo vigente hasta las 18:30",
    });
    expect(textoTooltipTramo({ idTramo: 8, nombre: null, clase: "secondary", longitudM: 90 }, { tipo: "Penalizacion", factor: 3000, hasta: null }))
      .toEqual({ titulo: "Calle sin nombre", detalle: "90 m", restriccion: "Penalización ×3 vigente" });
  });

  it("omits what is unknown, without inventing figures; «Calle sin nombre» only without a name", () => {
    expect(textoTooltipTramo({ idTramo: 9, geometria: linea }, null)).toEqual({ titulo: "Calle sin nombre", detalle: "1112 m" });
    expect(textoTooltipTramo({ idTramo: 9 }, null)).toEqual({ titulo: "Calle sin nombre", detalle: "" });
    expect(textoTooltipTramo({ idTramo: 9, barrio: "Malvinas", indiceSusceptibilidad: null, longitudM: 12 }, null)).toEqual({ titulo: "Calle sin nombre · Malvinas", detalle: "12 m" });
    expect(textoTooltipTramo({ idTramo: 9, nombre: "  ", barrio: "  " }, null).titulo).toBe("Calle sin nombre");
    expect(textoTooltipTramo({ idTramo: 9, nivelSusceptibilidad: "media" }, { tipo: "Penalizacion", factor: 1500, hasta: null })).toEqual({ titulo: "Calle sin nombre", detalle: "Susceptibilidad media", restriccion: "Penalización ×1,5 vigente" });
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
    render(<TooltipTramo tooltip={{ x: 100, y: 50, titulo: "Avenida Banzer · Equipetrol", detalle: "340 m", restriccion: "Bloqueo vigente", pista: "Clic para asociar" }} />);
    const tip = screen.getByRole("tooltip");
    expect(tip).toHaveTextContent("Avenida Banzer · Equipetrol340 mBloqueo vigenteClic para asociar");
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
    expect(result.current).toEqual({ x: 216, y: 196, titulo: "Calle Junín", detalle: "Índice de susceptibilidad 0,50 (media)", restriccion: "Bloqueo vigente" });
    await waitFor(() => expect(result.current?.detalle).toBe("Índice de susceptibilidad 0,50 (media) · 1112 m"));
    expect(result.current).toMatchObject({ x: 216, y: 196, titulo: "Calle Junín", restriccion: "Bloqueo vigente" });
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

  it("falls back to the street under the pointer (hit layer of the area, phase 12) with its metadata, on hover and on click", () => {
    const { fake, map } = mapa();
    fake.hits = [];
    const buscarEnPixel = vi.fn((p: { x: number; y: number }) => (p.x === 200
      ? { idTramo: 31, geometria: linea, info: { idTramo: 31, nombre: "Doble Vía Santa Cruz de la Sierra-Cotoca", barrio: "San José Obrero", longitudM: 439, indiceSusceptibilidad: 0.35, nivelSusceptibilidad: "baja" } }
      : null));
    const obtenerGeometria = vi.fn(() => new Promise<never>(() => {}));
    const { result } = renderHook(() => useTooltipTramo({
      map, capas: ["sala-restricciones-line"], restricciones: [], buscarEnPixel, obtenerGeometria, pista: "Clic para asociar o quitar del reporte actual",
    }));
    mover(fake);
    expect(result.current).toEqual({
      x: 216, y: 196, titulo: "Doble Vía Santa Cruz de la Sierra-Cotoca · San José Obrero",
      detalle: "Índice de susceptibilidad 0,35 (baja) · 439 m", pista: "Clic para asociar o quitar del reporte actual",
    });
    expect(fake.sources.get("sala-tramo-hover").data.features[0].geometry).toEqual(linea);
    expect(obtenerGeometria).not.toHaveBeenCalled();
    mover(fake, 5, 5);
    expect(result.current).toBeNull();
    act(() => { fake.emit("click", { point: { x: 200, y: 120 }, originalEvent: { clientX: 210, clientY: 130 } }); });
    expect(result.current).toMatchObject({ x: 210, y: 130, titulo: "Doble Vía Santa Cruz de la Sierra-Cotoca · San José Obrero" });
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
    expect(fake.handlers.get("click")?.size ?? 0).toBe(0);
  });

  it("hydrates street name, neighbourhood and susceptibility returned by /api/tramos when hovering a restriction layer", async () => {
    const { fake, map } = mapa();
    fake.hits = [{ geometry: linea, properties: { idTramo: 77, tipo: "Bloqueo" } }];
    const obtenerGeometria = vi.fn(async () => ({
      type: "FeatureCollection" as const,
      features: [{
        type: "Feature" as const,
        id: 77,
        geometry: linea,
        properties: { idTramo: 77, nombre: "Quinto Anillo", barrio: "Malvinas", longitudM: 243.4, indiceSusceptibilidad: 0.72, nivelSusceptibilidad: "alta" as const },
      }],
      desconocidos: [],
    }));
    const { result } = renderHook(() => useTooltipTramo({
      map,
      capas: ["sala-restricciones-line"],
      restricciones: [{ idTramo: 77, tipo: "Bloqueo", factor: null, desde: "2026-12-10T19:00:00Z", hasta: null }],
      obtenerGeometria,
    }));
    mover(fake);
    await waitFor(() => expect(result.current?.titulo).toBe("Quinto Anillo · Malvinas"));
    expect(result.current?.detalle).toBe("Índice de susceptibilidad 0,72 (alta) · 243 m");
    expect(result.current?.restriccion).toBe("Bloqueo vigente");
  });
});
