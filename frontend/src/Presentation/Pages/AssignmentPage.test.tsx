import { act, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { AssignmentPage } from "./AssignmentPage";
import { engine, liveMarkers, resetEngine } from "@/test/maplibreMock";

const mocks = vi.hoisted(() => ({
  getOperators: vi.fn(), getAssignments: vi.fn(), calculateOptimalRoute: vi.fn(),
  saveAssignment: vi.fn(), parseMapLinkOrCoordinates: vi.fn(),
}));
const photon = vi.hoisted(() => ({ reverseGeocode: vi.fn(), searchAddresses: vi.fn(), ADDRESS_SEARCH_DEBOUNCE_MS: 0, ADDRESS_SEARCH_MIN_LENGTH: 3 }));
vi.mock("@/Infrastructure/Maps/photon", () => photon);
vi.mock("maplibre-gl", async () => (await import("@/test/maplibreMock")).maplibreMock);
vi.mock("@/Application/Services/operations", () => mocks);
vi.mock("@/Application/Services/layers", () => ({
  getLayerExtent: vi.fn().mockResolvedValue(null), getFixedStateColor: () => "#ff0000",
}));
vi.mock("@/Presentation/Layouts/AuthenticatedLayout", () => ({
  AuthenticatedLayout: ({ children }: { children: React.ReactNode }) => <>{children}</>,
}));
vi.stubGlobal("ResizeObserver", class { observe = vi.fn(); disconnect = vi.fn(); });

const operator = { idUsuario: 7, nombre: "Pedro", rol: "Cortador", tareasPendientesHoy: 0, tareasCompletadasHoy: 0 };
const successMessage = "Asignación #42 guardada. Se asignó 1 parada a Pedro. Podés consultar el detalle en el historial.";
const assignment = { message: "Asignación guardada exitosamente.", idAsignacion: 42, operador: "Pedro", estado: "Asignada", cantidadCodigos: 1, completados: 0, pendientes: 1 };

async function loadedMap() {
  await waitFor(() => expect(engine.maps).toHaveLength(1));
  const map = engine.maps[0];
  await act(async () => map.emit("load"));
  return map;
}
const routeIds = (map: (typeof engine.maps)[number]) => (map.getSource("assignment-route")?.data?.features ?? []).map((feature: { id?: string }) => feature.id);

async function configure(mode: "Corte" | "Reconexion" = "Corte") {
  render(<AssignmentPage mode={mode} />);
  await screen.findByRole("option", { name: /Pedro/ });
  await loadedMap();
  fireEvent.change(screen.getByLabelText("Cantidad de órdenes"), { target: { value: "1" } });
  fireEvent.change(screen.getByLabelText("Pegar enlace de Google Maps o coordenadas"), { target: { value: "-16.39, -60.97" } });
  fireEvent.click(screen.getByRole("button", { name: "Ubicar" }));
  fireEvent.click(screen.getByRole("button", { name: "Confirmar P0" }));
  fireEvent.click(screen.getByRole("button", { name: "Calcular ruta óptima" }));
  await waitFor(() => expect(screen.getByRole("button", { name: "Guardar asignación" })).toBeEnabled());
}

beforeEach(() => {
  vi.clearAllMocks();
  resetEngine();
  vi.stubEnv("VITE_MAP_SERVER_URL", "https://maps.devhooh.com");
  photon.reverseGeocode.mockResolvedValue(null);
  photon.searchAddresses.mockResolvedValue([]);
  mocks.getAssignments.mockReset();
  mocks.saveAssignment.mockReset();
  mocks.getOperators.mockResolvedValue([operator]);
  mocks.getAssignments.mockResolvedValue([]);
  mocks.saveAssignment.mockResolvedValue(assignment);
  mocks.parseMapLinkOrCoordinates.mockReturnValue({ lat: -16.39, lon: -60.97 });
  mocks.calculateOptimalRoute.mockResolvedValue({ totalParadas: 1, distanciaTotalMeters: 100,
    rutaGeoJson: { type: "FeatureCollection", features: [
      { type: "Feature", id: "path", properties: { featureKind: "RoutePath" }, geometry: { type: "LineString", coordinates: [[-60.97, -16.39], [-60.96, -16.38]] } },
      { type: "Feature", id: "stop", properties: { featureKind: "Stop" }, geometry: { type: "Point", coordinates: [-60.96, -16.38] } },
    ] },
    paradas: [{ idCodigo: 11, orden: 1, nombre: "Cliente", codFijo: "CF11", lat: -16.39, lon: -60.97, distanciaDesdeAnteriorMeters: 100, distanciaAcumuladaMeters: 100 }],
  });
});

describe("AssignmentPage save lifecycle", () => {
  it.each(["Corte", "Reconexion"] as const)("clears a saved %s proposal and keeps confirmation and refreshed history", async (mode) => {
    await configure(mode);
    mocks.getAssignments.mockResolvedValue([assignment]);
    const map = engine.maps[0];
    expect(routeIds(map)).toEqual(["path"]);
    expect(liveMarkers().map((marker) => marker.options?.element?.textContent)).toEqual(["P0", "1"]);
    fireEvent.click(screen.getByRole("button", { name: "Guardar asignación" }));
    await screen.findByText(successMessage);
    expect(screen.getByRole("tab", { name: /Historial/ })).toHaveAttribute("aria-selected", "true");
    await screen.findByText("#42 · Pedro");
    expect(screen.getByRole("status")).toHaveTextContent(successMessage);
    const createButton = screen.getByRole("button", { name: "Preparar otra asignación" });
    expect(createButton).toBeEnabled();
    fireEvent.click(createButton);
    expect(screen.getByRole("tab", { name: /Configuración/ })).toHaveAttribute("aria-selected", "true");
    expect(screen.getByLabelText("Operador asignado")).toHaveValue("");
    expect(screen.getByLabelText("Cantidad de órdenes")).toHaveValue(null);
    expect(screen.getByLabelText("Pegar enlace de Google Maps o coordenadas")).toHaveValue("");
    expect(screen.queryByText("Origen P0 confirmado")).not.toBeInTheDocument();
    expect(routeIds(map)).toEqual([]);
    expect(liveMarkers()).toHaveLength(0);
    expect(screen.getByRole("button", { name: "Guardar asignación" })).toBeDisabled();
    fireEvent.click(screen.getByRole("button", { name: "Guardar asignación" }));
    expect(mocks.saveAssignment).toHaveBeenCalledTimes(1);
    expect(mocks.saveAssignment).toHaveBeenCalledWith({ idUsuario: 7, tipo: mode, puntoPartida: { lat: -16.39, lon: -60.97 }, idsCodigosFijos: [11] });
    fireEvent.click(screen.getByRole("tab", { name: /Historial/ }));
    await screen.findByText("#42 · Pedro");
    expect(screen.queryByRole("status")).not.toBeInTheDocument();
  });

  it("consumes the proposal even when history refresh fails", async () => {
    await configure();
    mocks.getAssignments.mockRejectedValueOnce(new Error("Sin conexión"));
    fireEvent.click(screen.getByRole("button", { name: "Guardar asignación" }));
    await screen.findByRole("alert");
    expect(screen.getByRole("status")).toHaveTextContent(successMessage);
    expect(screen.getByRole("tab", { name: /Historial/ })).toHaveAttribute("aria-selected", "true");
    fireEvent.click(screen.getByRole("button", { name: "Preparar otra asignación" }));
    expect(screen.getByRole("button", { name: "Guardar asignación" })).toBeDisabled();
    expect(mocks.saveAssignment).toHaveBeenCalledTimes(1);
    expect(screen.getByLabelText("Cantidad de órdenes")).toHaveValue(null);
  });

  it("preserves the proposal on failed save and allows retry", async () => {
    await configure();
    mocks.saveAssignment.mockRejectedValueOnce(new Error("El operador no está disponible."));
    fireEvent.click(screen.getByRole("button", { name: "Guardar asignación" }));
    expect(await screen.findByRole("alert")).toHaveTextContent("No se pudo guardar la asignación. El operador no está disponible.");
    expect(screen.queryByRole("status")).not.toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Guardar asignación" })).toBeEnabled();
    fireEvent.click(screen.getByRole("tab", { name: /Configuración/ }));
    expect(screen.getByLabelText("Cantidad de órdenes")).toHaveValue(1);
    expect(screen.getByLabelText("Operador asignado")).toHaveValue("7");
    expect(screen.getByText("Origen P0 confirmado")).toBeInTheDocument();
  });
});

describe("AssignmentPage map", () => {
  it("draws on the map server's bright style with the mandatory attribution and zoom controls", async () => {
    render(<AssignmentPage mode="Corte" />);
    const map = await loadedMap();
    expect(map.options.style).toBe("https://maps.devhooh.com/styles/bright.json");
    expect(map.options.attributionControl.customAttribution.join(" ")).toMatch(/OpenStreetMap<\/a> contributors[\s\S]*OpenMapTiles/);
    expect(map.options).toMatchObject({ center: [-60.97, -16.39], zoom: 14 });
    expect(map.controls).toHaveLength(1);
  });

  it("previews P0 from a map click, with its approximate Photon address", async () => {
    photon.reverseGeocode.mockResolvedValue({ id: "W1", label: "Calle Sucre, San Ignacio de Velasco", lat: -16.38, lon: -60.96 });
    render(<AssignmentPage mode="Corte" />);
    const map = await loadedMap();
    act(() => map.emit("click", { lngLat: { lat: -16.3812345678, lng: -60.9612345678 } }));
    expect(await screen.findByText("-16.381235, -60.961235")).toBeInTheDocument();
    expect(await screen.findByText("Calle Sucre, San Ignacio de Velasco")).toBeInTheDocument();
    expect(photon.reverseGeocode).toHaveBeenCalledWith(-16.381235, -60.961235, expect.any(AbortSignal));
    expect(liveMarkers()).toHaveLength(1);
    expect(liveMarkers()[0].lngLat).toEqual([-60.961235, -16.381235]);
    expect(liveMarkers()[0].popup?.isOpen()).toBe(true);
  });
});
