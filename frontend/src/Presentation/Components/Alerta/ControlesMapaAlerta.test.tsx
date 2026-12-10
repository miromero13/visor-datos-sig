import { act, fireEvent, render, screen, within } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import type { Map as GLMap } from "maplibre-gl";
import { FakeMap, engine, liveMarkers, maplibreMock, resetEngine } from "@/test/maplibreMock";
import type { MapLibreModule } from "@/Infrastructure/Maps/overlays";
import { ControlesMapaAlerta } from "./ControlesMapaAlerta";

vi.mock("maplibre-gl", async () => (await import("@/test/maplibreMock")).maplibreMock);

const lib = maplibreMock as unknown as MapLibreModule;

/** A fake map whose bearing and pitch follow `easeTo` and emit `rotate`/`pitch` like MapLibre. */
function mapaFalso(bearing = 0, pitch = 0) {
  const map = new FakeMap({});
  const camara = { bearing, pitch };
  map.getBearing = () => camara.bearing;
  map.getPitch = () => camara.pitch;
  const mover = (cambio: { bearing?: number; pitch?: number }) => {
    act(() => {
      if (cambio.bearing !== undefined) { camara.bearing = cambio.bearing; map.emit("rotate"); }
      if (cambio.pitch !== undefined) { camara.pitch = cambio.pitch; map.emit("pitch"); }
    });
  };
  return { map, glMap: map as unknown as GLMap, mover };
}

function dibujar(props: Partial<Parameters<typeof ControlesMapaAlerta>[0]> & { map: GLMap | null }) {
  const onAviso = vi.fn();
  const utils = render(<ControlesMapaAlerta lib={lib} zoomInicio={12} onAviso={onAviso} {...props} />);
  return { ...utils, onAviso, grupo: screen.getByRole("group", { name: "Controles del mapa" }) };
}

const boton = (nombre: string) => screen.getByRole("button", { name: nombre });

describe("ControlesMapaAlerta", () => {
  beforeEach(() => resetEngine());
  afterEach(() => {
    Reflect.deleteProperty(document, "fullscreenEnabled");
    Reflect.deleteProperty(document, "fullscreenElement");
    Reflect.deleteProperty(document, "exitFullscreen");
    Reflect.deleteProperty(document.documentElement, "requestFullscreen");
  });

  it("keeps every button disabled until the map exists", () => {
    const { grupo } = dibujar({ map: null });
    const botones = within(grupo).getAllByRole("button");
    expect(botones.map((b) => b.getAttribute("aria-label"))).toEqual([
      "Acercar", "Alejar", "Orientar al norte", "Vista inclinada (3D)", "Mi ubicación", "Volver a Santa Cruz",
    ]);
    for (const b of botones) expect(b).toBeDisabled();
  });

  it("zooms in and out", () => {
    const { map, glMap } = mapaFalso();
    dibujar({ map: glMap });
    fireEvent.click(boton("Acercar"));
    expect(map.zoomIn).toHaveBeenCalledTimes(1);
    fireEvent.click(boton("Alejar"));
    expect(map.zoomOut).toHaveBeenCalledTimes(1);
  });

  it("rotates the compass needle with the map bearing and resets bearing and pitch", () => {
    const { map, glMap, mover } = mapaFalso(30, 0);
    const { unmount } = dibujar({ map: glMap });
    const norte = boton("Orientar al norte");
    const aguja = norte.querySelector("[data-aguja]") as HTMLElement;
    expect(aguja.style.transform).toBe("rotate(-30deg)");
    expect(norte).toHaveAttribute("aria-pressed", "true");
    mover({ bearing: 90 });
    expect(aguja.style.transform).toBe("rotate(-90deg)");
    fireEvent.click(norte);
    expect(map.easeTo).toHaveBeenCalledWith({ bearing: 0, pitch: 0 });
    mover({ bearing: 0 });
    expect(aguja.style.transform).toBe("rotate(0deg)");
    expect(norte).toHaveAttribute("aria-pressed", "false");
    expect(norte).toBeEnabled();
    mover({ pitch: 40 });
    expect(norte).toHaveAttribute("aria-pressed", "true");
    unmount();
    expect(map.handlers.get("rotate")?.size ?? 0).toBe(0);
    expect(map.handlers.get("pitch")?.size ?? 0).toBe(0);
  });

  it("toggles the tilted 3D view and follows the real pitch", () => {
    const { map, glMap, mover } = mapaFalso(0, 0);
    dibujar({ map: glMap });
    const vista = boton("Vista inclinada (3D)");
    expect(vista).toHaveAttribute("aria-pressed", "false");
    fireEvent.click(vista);
    expect(map.easeTo).toHaveBeenLastCalledWith({ pitch: 55 });
    mover({ pitch: 55 });
    expect(vista).toHaveAttribute("aria-pressed", "true");
    fireEvent.click(vista);
    expect(map.easeTo).toHaveBeenLastCalledWith({ pitch: 0 });
    mover({ pitch: 0 });
    expect(vista).toHaveAttribute("aria-pressed", "false");
    mover({ pitch: 30 });
    expect(vista).toHaveAttribute("aria-pressed", "true");
  });

  it("goes back to Santa Cruz with the page's start zoom", () => {
    const { map, glMap } = mapaFalso();
    dibujar({ map: glMap, zoomInicio: 13 });
    fireEvent.click(boton("Volver a Santa Cruz"));
    expect(map.easeTo).toHaveBeenCalledWith({ center: [-63.1821, -17.7833], zoom: 13 });
  });

  describe("Mi ubicación", () => {
    type Exito = (p: { coords: { latitude: number; longitude: number; accuracy: number } }) => void;
    type Fallo = (e: { code: number }) => void;
    let pendiente: { ok: Exito; error: Fallo; opciones: PositionOptions } | null;
    beforeEach(() => {
      pendiente = null;
      Object.defineProperty(navigator, "geolocation", {
        configurable: true,
        value: { getCurrentPosition: vi.fn((ok: Exito, error: Fallo, opciones: PositionOptions) => { pendiente = { ok, error, opciones }; }) },
      });
    });
    afterEach(() => { Reflect.deleteProperty(navigator, "geolocation"); });

    it("flies to the position with high accuracy and leaves a dot marker, busy while locating", () => {
      const { map, glMap } = mapaFalso();
      const { onAviso, unmount } = dibujar({ map: glMap });
      const ubicacion = boton("Mi ubicación");
      expect(ubicacion).toHaveAttribute("aria-busy", "false");
      fireEvent.click(ubicacion);
      expect(pendiente?.opciones).toEqual(expect.objectContaining({ enableHighAccuracy: true, timeout: 10000 }));
      expect(ubicacion).toHaveAttribute("aria-busy", "true");
      act(() => pendiente!.ok({ coords: { latitude: -17.78, longitude: -63.18, accuracy: 12.4 } }));
      expect(ubicacion).toHaveAttribute("aria-busy", "false");
      expect(map.flyTo).toHaveBeenCalledWith({ center: [-63.18, -17.78], zoom: 16 });
      expect(liveMarkers()).toHaveLength(1);
      const [marcador] = liveMarkers();
      expect(marcador.lngLat).toEqual([-63.18, -17.78]);
      expect(marcador.map).toBe(map);
      expect(marcador.options?.element?.getAttribute("aria-label")).toBe("Tu ubicación (precisión de 12 m)");
      expect(onAviso).not.toHaveBeenCalled();
      // A second fix moves the single dot instead of piling markers.
      fireEvent.click(ubicacion);
      act(() => pendiente!.ok({ coords: { latitude: -17.79, longitude: -63.17, accuracy: 5 } }));
      expect(liveMarkers()).toHaveLength(1);
      expect(liveMarkers()[0].lngLat).toEqual([-63.17, -17.79]);
      unmount();
      expect(liveMarkers()).toHaveLength(0);
    });

    it("warns when the position is outside Bolivia and does not move the map", () => {
      const { map, glMap } = mapaFalso();
      const { onAviso } = dibujar({ map: glMap });
      fireEvent.click(boton("Mi ubicación"));
      act(() => pendiente!.ok({ coords: { latitude: -34.6, longitude: -58.38, accuracy: 20 } }));
      expect(onAviso).toHaveBeenCalledWith("Tu ubicación está fuera de Bolivia: el mapa solo muestra Bolivia.");
      expect(map.flyTo).not.toHaveBeenCalled();
      expect(engine.markers).toHaveLength(0);
    });

    it("asks to allow the location when it is denied", () => {
      const { glMap } = mapaFalso();
      const { onAviso } = dibujar({ map: glMap });
      fireEvent.click(boton("Mi ubicación"));
      act(() => pendiente!.error({ code: 1 }));
      expect(onAviso).toHaveBeenCalledWith("Permití la ubicación en tu navegador para usar este botón.");
      expect(boton("Mi ubicación")).toHaveAttribute("aria-busy", "false");
    });

    it.each([[2], [3]])("reports an unavailable position or a timeout (code %i)", (code) => {
      const { map, glMap } = mapaFalso();
      const { onAviso } = dibujar({ map: glMap });
      fireEvent.click(boton("Mi ubicación"));
      act(() => pendiente!.error({ code }));
      expect(onAviso).toHaveBeenCalledWith("No pudimos obtener tu ubicación. Probá de nuevo.");
      expect(map.flyTo).not.toHaveBeenCalled();
    });
  });

  it("toggles full screen and follows fullscreenchange", async () => {
    let activo: Element | null = null;
    const request = vi.fn(async () => { activo = document.documentElement; document.dispatchEvent(new Event("fullscreenchange")); });
    const exit = vi.fn(async () => { activo = null; document.dispatchEvent(new Event("fullscreenchange")); });
    Object.defineProperty(document, "fullscreenEnabled", { configurable: true, value: true });
    Object.defineProperty(document, "fullscreenElement", { configurable: true, get: () => activo });
    Object.defineProperty(document, "exitFullscreen", { configurable: true, value: exit });
    Object.defineProperty(document.documentElement, "requestFullscreen", { configurable: true, value: request });
    const { glMap } = mapaFalso();
    dibujar({ map: glMap });
    const completa = boton("Pantalla completa");
    expect(completa).toHaveAttribute("aria-pressed", "false");
    await act(async () => { fireEvent.click(completa); });
    expect(request).toHaveBeenCalledTimes(1);
    expect(completa).toHaveAttribute("aria-pressed", "true");
    await act(async () => { fireEvent.click(completa); });
    expect(exit).toHaveBeenCalledTimes(1);
    expect(completa).toHaveAttribute("aria-pressed", "false");
  });

  it("hides full screen when the browser has no Fullscreen API", () => {
    const { glMap } = mapaFalso();
    dibujar({ map: glMap });
    expect(screen.queryByRole("button", { name: "Pantalla completa" })).not.toBeInTheDocument();
  });

  it("keeps the page position classes and 40 px targets", () => {
    const { grupo } = dibujar({ map: null, className: "absolute right-2" });
    expect(grupo.className).toContain("absolute right-2");
    for (const b of within(grupo).getAllByRole("button")) {
      expect(b.className).toContain("size-10");
      expect(b).toHaveAttribute("title", b.getAttribute("aria-label"));
    }
  });
});
