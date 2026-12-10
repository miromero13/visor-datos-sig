import { useRef } from "react";
import { act, render, waitFor } from "@testing-library/react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { engine, resetEngine } from "@/test/maplibreMock";
import { useBaseMap, type BaseMapOptions } from "./useBaseMap";
import { basemapStyle, LIMITES_BOLIVIA, MAP_ATTRIBUTION, mapStyleUrl, ZOOM_MINIMO_BOLIVIA } from "@/Infrastructure/Maps/mapServer";

vi.mock("maplibre-gl", async () => (await import("@/test/maplibreMock")).maplibreMock);

/** Alerta maps stay inside Bolivia (T42, S19); other maps keep their previous options. */
function Mapa(props: Partial<BaseMapOptions>) {
  const ref = useRef<HTMLDivElement>(null);
  useBaseMap(ref, { center: [-63.18, -17.78], zoom: 12, ...props });
  return <div ref={ref} />;
}

beforeEach(() => resetEngine());

describe("useBaseMap bounds (T42, S19)", () => {
  it("passes maxBounds and minZoom to MapLibre when given", async () => {
    render(<Mapa maxBounds={LIMITES_BOLIVIA} minZoom={ZOOM_MINIMO_BOLIVIA} />);
    await waitFor(() => expect(engine.maps).toHaveLength(1));
    await act(async () => { engine.maps[0].emit("load"); });
    expect(engine.maps[0].options.maxBounds).toEqual([[-69.656754, -22.925511], [-57.434807, -9.63866]]);
    expect(engine.maps[0].options.minZoom).toBe(5);
  });

  it("leaves the map unbounded when they are not given (water module maps)", async () => {
    render(<Mapa />);
    await waitFor(() => expect(engine.maps).toHaveLength(1));
    expect(engine.maps[0].options.maxBounds).toBeUndefined();
    expect(engine.maps[0].options.minZoom).toBeUndefined();
  });

  it("keeps the default attribution, theme swap, blank fallback and cleanup for other maps", async () => {
    const view = render(<Mapa />);
    await waitFor(() => expect(engine.maps).toHaveLength(1));
    const map = engine.maps[0];
    expect(map.options.style).toBe(mapStyleUrl("bright"));
    expect(map.options.attributionControl).toEqual({ compact: false, customAttribution: MAP_ATTRIBUTION });
    expect(map.options).not.toHaveProperty("transformStyle");
    act(() => map.emit("load"));
    view.rerender(<Mapa theme="dark" />);
    expect(map.setStyle).toHaveBeenLastCalledWith(mapStyleUrl("dark"));
    map.isStyleLoaded = () => false;
    const warn = vi.spyOn(console, "warn").mockImplementation(() => {});
    try {
      act(() => map.emit("error", { error: new Error("fixture") }));
      expect(map.setStyle).toHaveBeenLastCalledWith(basemapStyle("none"));
    } finally { warn.mockRestore(); }
    view.unmount();
    expect(map.remove).toHaveBeenCalledTimes(1);
  });

  it("loads the blank fallback directly even if an opted-in style never loaded", async () => {
    const view = render(<Mapa transformStyle={(_previous, next) => next} />);
    await waitFor(() => expect(engine.maps).toHaveLength(1));
    const map = engine.maps[0];
    map.isStyleLoaded = () => false;
    const warn = vi.spyOn(console, "warn").mockImplementation(() => {});
    try {
      act(() => map.emit("error", { error: new Error("fixture") }));
      expect(map.setStyle).toHaveBeenLastCalledWith(basemapStyle("none"), { diff: false, transformStyle: undefined });
    } finally { warn.mockRestore(); }
    view.unmount();
    expect(map.remove).toHaveBeenCalledTimes(1);
  });
});

const capasOscuras = () => [
  { id: "highway_major_inner", type: "line", source: "openmaptiles", "source-layer": "transportation", paint: { "line-color": "#222", "line-width": { stops: [[10, 1], [16, 4]] } } },
  { id: "place_suburb", type: "symbol", source: "openmaptiles", "source-layer": "place", paint: { "text-color": "#888" } },
];
const estiloOscuro = () => ({ id: "dark", version: 8, sources: { openmaptiles: { type: "vector" } }, layers: capasOscuras() });

describe("useBaseMap dark adjustment on every Alerta map (T75, S35)", () => {
  it("adjusts the map server dark style on the client for a themed map and reloads it whole on every theme swap", async () => {
    const view = render(<Mapa theme="bright" />);
    await waitFor(() => expect(engine.maps).toHaveLength(1));
    const map = engine.maps[0];
    expect(map.options.style).toBe(mapStyleUrl("bright"));
    const ajustar = map.options.transformStyle;
    const oscuro = estiloOscuro();
    expect(ajustar(undefined, oscuro).layers.map((c: { paint: unknown }) => c.paint)).toEqual([
      { "line-color": "#596677", "line-width": { stops: [[10, 2.8], [16, 4]] } },
      { "text-color": "#e5edf7" },
    ]);
    expect(oscuro.layers).toEqual(capasOscuras());
    const claro = { ...estiloOscuro(), id: "bright" };
    expect(ajustar(undefined, claro)).toBe(claro);
    act(() => map.emit("load"));
    view.rerender(<Mapa theme="dark" />);
    expect(map.setStyle).toHaveBeenLastCalledWith(mapStyleUrl("dark"), { diff: false });
    view.rerender(<Mapa theme="bright" />);
    expect(map.setStyle).toHaveBeenLastCalledWith(mapStyleUrl("bright"), { diff: false });
  });

  it("keeps a map's own transform when it gives one (the Sala)", async () => {
    const propia = (_previous: unknown, next: unknown) => next;
    render(<Mapa theme="dark" transformStyle={propia as BaseMapOptions["transformStyle"]} />);
    await waitFor(() => expect(engine.maps).toHaveLength(1));
    expect(engine.maps[0].options.transformStyle).toBe(propia);
  });

  it("leaves maps without a theme (water module: monitoring, assignment) untouched", async () => {
    render(<Mapa />);
    await waitFor(() => expect(engine.maps).toHaveLength(1));
    expect(engine.maps[0].options.style).toBe(mapStyleUrl("bright"));
    expect(engine.maps[0].options).not.toHaveProperty("transformStyle");
  });
});
