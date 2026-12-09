import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { conectarOperacion } from "./operacionHub";
import { resetSignalr, signalr } from "@/test/signalrMock";

vi.mock("@microsoft/signalr", async () => (await import("@/test/signalrMock")).signalrMock);

beforeEach(() => resetSignalr());
afterEach(() => vi.unstubAllGlobals());

describe("operacion hub", () => {
  it("connects to /hubs/operacion with the session cookies and forwards every team event", async () => {
    const onEvento = vi.fn();
    const onEstado = vi.fn();
    const conexion = conectarOperacion({ onEvento, onEstado, onReconectado: vi.fn() });
    await vi.waitFor(() => expect(onEstado).toHaveBeenLastCalledWith("en-vivo"));
    expect(signalr.urls).toEqual([{ url: "/hubs/operacion", options: { withCredentials: true } }]);
    const hub = signalr.connections[0];
    hub.emit("IncidenteReportado", { incidente: { id: "a" } });
    hub.emit("RestriccionLevantada", { idIncidente: "a", idsRestriccion: [1] });
    expect(onEvento.mock.calls).toEqual([["IncidenteReportado", { incidente: { id: "a" } }], ["RestriccionLevantada", { idIncidente: "a", idsRestriccion: [1] }]]);
    hub.reconnecting?.();
    expect(onEstado).toHaveBeenLastCalledWith("reconectando");
    await conexion.detener();
    expect(hub.stop).toHaveBeenCalled();
  });

  it("forwards the crew order events of the team (T23)", async () => {
    const onEvento = vi.fn();
    const onEstado = vi.fn();
    conectarOperacion({ onEvento, onEstado, onReconectado: vi.fn() });
    await vi.waitFor(() => expect(onEstado).toHaveBeenLastCalledWith("en-vivo"));
    const hub = signalr.connections[0];
    hub.emit("OrdenCuadrillaActualizada", { id: "o1", estado: "Asignada" });
    hub.emit("EjecucionCuadrillaRegistrada", { orden: { id: "o1", estado: "Observada" }, ejecucion: { id: "e1" } });
    expect(onEvento.mock.calls).toEqual([
      ["OrdenCuadrillaActualizada", { id: "o1", estado: "Asignada" }],
      ["EjecucionCuadrillaRegistrada", { orden: { id: "o1", estado: "Observada" }, ejecucion: { id: "e1" } }],
    ]);
  });

  it("renews the session once when the first start is refused", async () => {
    const fetchMock = vi.fn().mockResolvedValue(new Response("{}", { status: 200 }));
    vi.stubGlobal("fetch", fetchMock);
    signalr.failStarts = 1;
    const onEstado = vi.fn();
    conectarOperacion({ onEvento: vi.fn(), onEstado, onReconectado: vi.fn() });
    await vi.waitFor(() => expect(onEstado).toHaveBeenLastCalledWith("en-vivo"));
    expect(fetchMock.mock.calls[0][0]).toBe("/api/auth/alerta/refresh");
    expect(signalr.connections[0].start).toHaveBeenCalledTimes(2);
  });

  it("reports a closed connection", async () => {
    vi.stubGlobal("fetch", vi.fn().mockResolvedValue(new Response("{}", { status: 401 })));
    signalr.failStarts = 2;
    const onEstado = vi.fn();
    conectarOperacion({ onEvento: vi.fn(), onEstado, onReconectado: vi.fn() });
    await vi.waitFor(() => expect(onEstado).toHaveBeenLastCalledWith("desconectado"));
  });
});
