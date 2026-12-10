import { act, renderHook } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { useAvisosSala } from "./useAvisosSala";
import { useEnvioDemorado, type EnvioDemorado } from "./useEnvioDemorado";

/**
 * Delayed send of the Sala (D2, T58): Validar, Rechazar and Fusionar wait 8 s behind a notice with «Deshacer»; the request
 * leaves when the notice expires or closes, or at once (keepalive) when the page is hidden. Deshacer sends nothing.
 */

beforeEach(() => vi.useFakeTimers());
afterEach(() => vi.useRealTimers());

function montar() {
  const alHecho = vi.fn();
  const alFallar = vi.fn();
  const alDeshacer = vi.fn();
  const hook = renderHook(() => {
    const avisos = useAvisosSala();
    const envios = useEnvioDemorado({ avisar: avisos.avisar, cerrar: avisos.cerrar, alHecho, alFallar, alDeshacer });
    return { avisos, envios };
  });
  return { ...hook, alHecho, alFallar, alDeshacer };
}

const envio = (enviar: EnvioDemorado["enviar"], extra: Partial<EnvioDemorado> = {}): EnvioDemorado => ({
  idIncidente: "p1", codigo: "AC-PEND1-00001", accion: "validar", aviso: "AC-PEND1-00001 validado.", hecho: "Incidente AC-PEND1-00001 validado y publicado.", enviar, ...extra,
});

describe("useEnvioDemorado", () => {
  it("shows the notice with «Deshacer», keeps the report hidden and sends only after 8 s", async () => {
    const enviar = vi.fn().mockResolvedValue({});
    const { result, alHecho } = montar();
    act(() => result.current.envios.programar(envio(enviar)));
    expect(result.current.avisos.avisos.map((a) => [a.mensaje, a.accion?.etiqueta])).toEqual([["AC-PEND1-00001 validado.", "Deshacer"]]);
    expect(result.current.envios.ocultos).toEqual(["p1"]);
    act(() => { vi.advanceTimersByTime(7999); });
    expect(enviar).not.toHaveBeenCalled();
    await act(async () => { vi.advanceTimersByTime(1); });
    expect(enviar).toHaveBeenCalledTimes(1);
    expect(enviar).toHaveBeenCalledWith({ keepalive: false });
    expect(alHecho).toHaveBeenCalledWith(expect.objectContaining({ idIncidente: "p1" }));
    expect(result.current.envios.ocultos).toEqual([]);
  });

  it("sends at once when the notice is closed", async () => {
    const enviar = vi.fn().mockResolvedValue({});
    const { result } = montar();
    act(() => result.current.envios.programar(envio(enviar)));
    await act(async () => { result.current.avisos.cerrar(result.current.avisos.avisos[0].id); });
    expect(enviar).toHaveBeenCalledTimes(1);
  });

  it("«Deshacer» sends nothing, restores the report and says so", async () => {
    const enviar = vi.fn().mockResolvedValue({});
    const { result, alDeshacer, alHecho } = montar();
    act(() => result.current.envios.programar(envio(enviar)));
    act(() => result.current.avisos.ejecutarAccion(result.current.avisos.avisos[0].id));
    expect(result.current.envios.ocultos).toEqual([]);
    expect(alDeshacer).toHaveBeenCalledWith(expect.objectContaining({ idIncidente: "p1", accion: "validar" }));
    await act(async () => { vi.advanceTimersByTime(20_000); });
    expect(enviar).not.toHaveBeenCalled();
    expect(alHecho).not.toHaveBeenCalled();
  });

  it("sends every pending action with keepalive when the page is hidden, once", async () => {
    const a = vi.fn().mockResolvedValue({});
    const b = vi.fn().mockResolvedValue({});
    const { result } = montar();
    act(() => {
      result.current.envios.programar(envio(a));
      result.current.envios.programar(envio(b, { idIncidente: "p2", codigo: "AC-PEND2-00002", accion: "rechazar" }));
    });
    Object.defineProperty(document, "visibilityState", { configurable: true, get: () => "hidden" });
    try {
      await act(async () => { document.dispatchEvent(new Event("visibilitychange")); });
    } finally {
      Reflect.deleteProperty(document, "visibilityState");
    }
    expect(a).toHaveBeenCalledWith({ keepalive: true });
    expect(b).toHaveBeenCalledWith({ keepalive: true });
    await act(async () => { window.dispatchEvent(new Event("pagehide")); vi.advanceTimersByTime(10_000); });
    expect(a).toHaveBeenCalledTimes(1);
    expect(b).toHaveBeenCalledTimes(1);
    expect(result.current.avisos.avisos).toEqual([]);
  });

  it("on pagehide sends with keepalive", async () => {
    const enviar = vi.fn().mockResolvedValue({});
    const { result } = montar();
    act(() => result.current.envios.programar(envio(enviar)));
    await act(async () => { window.dispatchEvent(new Event("pagehide")); });
    expect(enviar).toHaveBeenCalledWith({ keepalive: true });
  });

  it("reports a failure after the delay with the API message and shows the report again", async () => {
    const enviar = vi.fn().mockRejectedValue(new Error("El incidente cambió mientras lo revisabas."));
    const { result, alFallar, alHecho } = montar();
    act(() => result.current.envios.programar(envio(enviar)));
    await act(async () => { vi.advanceTimersByTime(8000); });
    expect(alFallar).toHaveBeenCalledWith(expect.objectContaining({ idIncidente: "p1" }), "El incidente cambió mientras lo revisabas.");
    expect(alHecho).not.toHaveBeenCalled();
    expect(result.current.envios.ocultos).toEqual([]);
  });

  it("keeps the report hidden while the request is in flight", async () => {
    let soltar: (v: unknown) => void = () => {};
    const enviar = vi.fn(() => new Promise((resolve) => { soltar = resolve; }));
    const { result } = montar();
    act(() => result.current.envios.programar(envio(enviar)));
    await act(async () => { vi.advanceTimersByTime(8000); });
    expect(result.current.envios.ocultos).toEqual(["p1"]);
    await act(async () => { soltar({}); });
    expect(result.current.envios.ocultos).toEqual([]);
  });

  it("sends what is still pending when the Sala unmounts", () => {
    const enviar = vi.fn().mockResolvedValue({});
    const { result, unmount } = montar();
    act(() => result.current.envios.programar(envio(enviar)));
    unmount();
    expect(enviar).toHaveBeenCalledTimes(1);
  });
});
