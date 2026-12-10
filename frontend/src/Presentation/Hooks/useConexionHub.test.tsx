import { act, renderHook } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import { MonitorConexion } from "@/Infrastructure/Realtime/operacionHub";
import { useConexionHub } from "./useConexionHub";

vi.mock("@microsoft/signalr", async () => (await import("@/test/signalrMock")).signalrMock);

/** Hub connection state for the Sala chrome (T54, S29 phase 1 item 9). */

describe("useConexionHub", () => {
  it("follows the monitor's state and data time", () => {
    const monitor = new MonitorConexion(() => new Date("2026-12-10T20:00:00Z"));
    const { result } = renderHook(() => useConexionHub(monitor));
    expect(result.current).toMatchObject({ estado: "reconectando", ultimoDato: null, reintentando: false });
    act(() => monitor.alEstado("en-vivo"));
    expect(result.current).toMatchObject({ estado: "conectado", ultimoDato: new Date("2026-12-10T20:00:00Z") });
    act(() => monitor.alEstado("desconectado"));
    expect(result.current.estado).toBe("desconectado");
  });

  it("retries through the monitor", async () => {
    const monitor = new MonitorConexion();
    const reintento = vi.fn(async () => { monitor.alEstado("en-vivo"); });
    monitor.registrarReintento(reintento);
    const { result } = renderHook(() => useConexionHub(monitor));
    await act(async () => { await result.current.reintentar(); });
    expect(reintento).toHaveBeenCalledTimes(1);
    expect(result.current.estado).toBe("conectado");
  });

  it("uses the shared monitor by default", () => {
    const { result } = renderHook(() => useConexionHub());
    expect(["conectado", "reconectando", "desconectado"]).toContain(result.current.estado);
  });
});
