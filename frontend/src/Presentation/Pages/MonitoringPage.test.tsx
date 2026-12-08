import { act, render, waitFor } from "@testing-library/react";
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
});
