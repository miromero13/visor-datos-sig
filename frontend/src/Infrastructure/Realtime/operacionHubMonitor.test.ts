import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { EVENTOS_OPERACION, MonitorConexion, conectarOperacion, estadoHub, monitorOperacion } from "./operacionHub";
import { resetSignalr, signalr } from "@/test/signalrMock";

vi.mock("@microsoft/signalr", async () => (await import("@/test/signalrMock")).signalrMock);

/** Connection state of the team hub for the Sala (T54, S29 phase 1 item 9): conectado / reconectando / desconectado + last data time. */

beforeEach(() => resetSignalr());
afterEach(() => vi.unstubAllGlobals());

const reloj = () => { let t = Date.parse("2026-12-10T20:00:00Z"); return { ahora: () => new Date(t), avanzar: (ms: number) => { t += ms; } }; };

describe("estadoHub", () => {
  it("maps the connection states to the three Sala states", () => {
    expect(estadoHub("en-vivo")).toBe("conectado");
    expect(estadoHub("conectando")).toBe("reconectando");
    expect(estadoHub("reconectando")).toBe("reconectando");
    expect(estadoHub("desconectado")).toBe("desconectado");
  });
});

describe("hub events", () => {
  it("also listens to the crew position and end-of-shift events (C7)", () => {
    expect(EVENTOS_OPERACION).toContain("PosicionCuadrillaActualizada");
    expect(EVENTOS_OPERACION).toContain("TurnoCuadrillaTerminado");
  });
});

describe("MonitorConexion", () => {
  it("starts connecting without data", () => {
    const m = new MonitorConexion();
    expect(m.obtener()).toEqual({ estado: "reconectando", ultimoDato: null, reintentando: false });
  });

  it("stamps the data time while connected and keeps the last live moment after a drop", () => {
    const r = reloj();
    const m = new MonitorConexion(r.ahora);
    const cambios = vi.fn();
    m.suscribir(cambios);
    m.alEstado("en-vivo");
    expect(m.obtener()).toEqual({ estado: "conectado", ultimoDato: new Date("2026-12-10T20:00:00Z"), reintentando: false });
    r.avanzar(60_000);
    m.alDato();
    expect(m.obtener().ultimoDato).toEqual(new Date("2026-12-10T20:01:00Z"));
    r.avanzar(30_000);
    m.alEstado("reconectando");
    expect(m.obtener()).toEqual({ estado: "reconectando", ultimoDato: new Date("2026-12-10T20:01:30Z"), reintentando: false });
    r.avanzar(60_000);
    m.alDato();
    m.alEstado("desconectado");
    expect(m.obtener()).toEqual({ estado: "desconectado", ultimoDato: new Date("2026-12-10T20:01:30Z"), reintentando: false });
    expect(cambios).toHaveBeenCalledTimes(4);
  });

  it("keeps the same snapshot until something changes", () => {
    const m = new MonitorConexion();
    const a = m.obtener();
    m.alEstado("conectando");
    expect(m.obtener()).toBe(a);
  });

  it("retries through the registered connection and marks the retry", async () => {
    const m = new MonitorConexion();
    let terminar: () => void = () => {};
    const reintento = vi.fn(() => new Promise<void>((resolve) => { terminar = resolve; }));
    const quitar = m.registrarReintento(reintento);
    const promesa = m.reintentar();
    expect(m.obtener().reintentando).toBe(true);
    terminar();
    await promesa;
    expect(reintento).toHaveBeenCalledTimes(1);
    expect(m.obtener().reintentando).toBe(false);
    quitar();
    await m.reintentar();
    expect(reintento).toHaveBeenCalledTimes(1);
  });

  it("clears the retry mark when the retry fails", async () => {
    const m = new MonitorConexion();
    m.registrarReintento(() => Promise.reject(new Error("caída")));
    await m.reintentar();
    expect(m.obtener().reintentando).toBe(false);
  });
});

describe("conectarOperacion feeds a monitor", () => {
  it("reports states and events to the given monitor and registers its retry", async () => {
    const r = reloj();
    const monitor = new MonitorConexion(r.ahora);
    const onEstado = vi.fn();
    const conexion = conectarOperacion({ onEvento: vi.fn(), onEstado, onReconectado: vi.fn() }, { monitor });
    await vi.waitFor(() => expect(monitor.obtener().estado).toBe("conectado"));
    expect(onEstado).toHaveBeenLastCalledWith("en-vivo");
    const hub = signalr.connections[0];
    r.avanzar(5_000);
    hub.emit("IncidenteReportado", { incidente: { id: "a" } });
    expect(monitor.obtener().ultimoDato).toEqual(new Date("2026-12-10T20:00:05Z"));
    hub.closed?.();
    expect(monitor.obtener().estado).toBe("desconectado");
    await monitor.reintentar();
    expect(hub.start).toHaveBeenCalledTimes(2);
    expect(monitor.obtener().estado).toBe("conectado");
    await conexion.detener();
    await monitor.reintentar();
    expect(hub.start).toHaveBeenCalledTimes(2);
  });

  it("feeds the shared monitor by default", async () => {
    conectarOperacion({ onEvento: vi.fn(), onEstado: vi.fn(), onReconectado: vi.fn() });
    await vi.waitFor(() => expect(monitorOperacion.obtener().estado).toBe("conectado"));
  });
});
