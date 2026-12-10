import { useRef } from "react";
import { act, render, waitFor } from "@testing-library/react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { engine, resetEngine } from "@/test/maplibreMock";
import { useBaseMap, type BaseMapOptions } from "./useBaseMap";
import { LIMITES_BOLIVIA, ZOOM_MINIMO_BOLIVIA } from "@/Infrastructure/Maps/mapServer";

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
});
