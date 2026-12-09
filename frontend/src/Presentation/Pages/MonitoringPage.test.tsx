import { act, render, screen, waitFor } from "@testing-library/react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { MonitoringPage } from "./MonitoringPage";
import { engine, liveMarkers, resetEngine } from "@/test/maplibreMock";

const operations = vi.hoisted(() => ({ getOperators: vi.fn(), getAssignments: vi.fn(), getAssignmentDetails: vi.fn(), getTrackingHistory: vi.fn() }));
vi.mock("@/Application/Services/operations", () => operations);
vi.mock("@/Application/Services/layers", () => ({ getFixedStateColor: () => "#ff0000" }));
vi.mock("@/Presentation/Layouts/AuthenticatedLayout", () => ({ AuthenticatedLayout: ({ children }: { children: React.ReactNode }) => <>{children}</> }));
vi.mock("maplibre-gl", async () => (await import("@/test/maplibreMock")).maplibreMock);
vi.stubGlobal("ResizeObserver", class { observe = vi.fn(); disconnect = vi.fn(); });

const point = (idTracking: number, latitud: number, longitud: number) => ({ idTracking, idUsuario: 7, operador: "Pedro", idAsignacion: null, latitud, longitud, velocidadKmh: null, fechaHora: "2026-12-08T10:00:00Z", evento: null });

beforeEach(() => {
  vi.clearAllMocks();
  resetEngine();
  vi.stubEnv("VITE_MAP_SERVER_URL", "https://maps.devhooh.com");
  operations.getOperators.mockResolvedValue([]);
  operations.getAssignments.mockResolvedValue([]);
  operations.getAssignmentDetails.mockResolvedValue([]);
  operations.getTrackingHistory.mockResolvedValue([point(1, -16.39, -60.97), point(2, -16.385, -60.965), point(3, -16.38, -60.96)]);
});

describe("MonitoringPage map", () => {
  it("replays the planned route over the map server style with P0, waypoints and the operator", async () => {
    render(<MonitoringPage />);
    await waitFor(() => expect(engine.maps).toHaveLength(1));
    const map = engine.maps[0];
    expect(map.options.style).toBe("https://maps.devhooh.com/styles/bright.json");
    expect(map.options.attributionControl.customAttribution.join(" ")).toMatch(/OpenStreetMap<\/a> contributors[\s\S]*OpenMapTiles/);
    await act(async () => map.emit("load"));
    await waitFor(() => expect(map.getSource("monitoring-planned")?.data.features).toHaveLength(1));
    expect(map.getSource("monitoring-planned").data.features[0].geometry.coordinates).toEqual([[-60.97, -16.39], [-60.965, -16.385], [-60.96, -16.38]]);
    expect(map.getLayer("monitoring-planned-line").paint["line-dasharray"]).toEqual([1.5, 1.5]);
    expect(map.getSource("monitoring-traveled").data.features).toEqual([]);
    expect(liveMarkers().map((marker) => marker.options?.element?.textContent)).toEqual(["P0", "2", "3", "OP"]);
    expect(map.fitBounds).toHaveBeenCalledWith([[-60.97, -16.39], [-60.96, -16.38]], { padding: 40, maxZoom: 15 });
  });

  it("shows an empty state, with no demonstration trajectory, when there are no dispatches or tracking (T34)", async () => {
    operations.getTrackingHistory.mockResolvedValue([]);
    render(<MonitoringPage />);
    await waitFor(() => expect(engine.maps).toHaveLength(1));
    const map = engine.maps[0];
    await act(async () => map.emit("load"));
    expect(await screen.findByText("No hay recorridos registrados para este operador y fecha.")).toBeInTheDocument();
    await waitFor(() => expect(map.getSource("monitoring-planned")?.data.features).toEqual([]));
    expect(liveMarkers()).toHaveLength(0);
    expect(screen.getByText("0/0")).toBeInTheDocument();
    expect(document.body.innerHTML).not.toMatch(/-16\.3912|Traveling towards/);
  });

  it("says so when the tracking history cannot be loaded (T34)", async () => {
    operations.getTrackingHistory.mockRejectedValue(new Error("La solicitud falló (HTTP 503)."));
    render(<MonitoringPage />);
    expect(await screen.findByRole("alert")).toHaveTextContent("No pudimos cargar el recorrido. La solicitud falló (HTTP 503).");
  });
});
