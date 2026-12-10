import { act, renderHook } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { DURACION_CON_ACCION_MS, DURACION_SIN_ACCION_MS, MAX_AVISOS, useAvisosSala } from "./useAvisosSala";

/** Stacked notices of the Sala (T54, S29 phase 1 item 10; design 01 `toast()`): max 3, 8 s with an action, 4.2 s without. */

beforeEach(() => vi.useFakeTimers());
afterEach(() => vi.useRealTimers());

describe("useAvisosSala", () => {
  it("uses the artboard timings and limit", () => {
    expect(MAX_AVISOS).toBe(3);
    expect(DURACION_CON_ACCION_MS).toBe(8000);
    expect(DURACION_SIN_ACCION_MS).toBe(4200);
  });

  it("removes a notice without action after 4.2 s", () => {
    const { result } = renderHook(() => useAvisosSala());
    act(() => { result.current.avisar("Capa activada: Reportes ciudadanos"); });
    expect(result.current.avisos.map((a) => a.mensaje)).toEqual(["Capa activada: Reportes ciudadanos"]);
    act(() => { vi.advanceTimersByTime(4199); });
    expect(result.current.avisos).toHaveLength(1);
    act(() => { vi.advanceTimersByTime(1); });
    expect(result.current.avisos).toHaveLength(0);
  });

  it("keeps a notice with an action 8 s and then calls alVencer (delayed send, D2)", () => {
    const alVencer = vi.fn();
    const ejecutar = vi.fn();
    const { result } = renderHook(() => useAvisosSala());
    act(() => { result.current.avisar("AC-0012 validado.", { accion: { etiqueta: "Deshacer", ejecutar }, alVencer }); });
    act(() => { vi.advanceTimersByTime(7999); });
    expect(result.current.avisos).toHaveLength(1);
    expect(alVencer).not.toHaveBeenCalled();
    act(() => { vi.advanceTimersByTime(1); });
    expect(result.current.avisos).toHaveLength(0);
    expect(alVencer).toHaveBeenCalledTimes(1);
    expect(ejecutar).not.toHaveBeenCalled();
  });

  it("runs the action once, removes the notice and does not call alVencer", () => {
    const alVencer = vi.fn();
    const ejecutar = vi.fn();
    const { result } = renderHook(() => useAvisosSala());
    let id = 0;
    act(() => { id = result.current.avisar("AC-0012 rechazado.", { accion: { etiqueta: "Deshacer", ejecutar }, alVencer }); });
    act(() => { result.current.ejecutarAccion(id); });
    act(() => { result.current.ejecutarAccion(id); });
    expect(ejecutar).toHaveBeenCalledTimes(1);
    expect(result.current.avisos).toHaveLength(0);
    act(() => { vi.advanceTimersByTime(10_000); });
    expect(alVencer).not.toHaveBeenCalled();
  });

  it("keeps at most 3, dropping the oldest, which counts as expired", () => {
    const alVencer = vi.fn();
    const { result } = renderHook(() => useAvisosSala());
    act(() => {
      result.current.avisar("uno", { accion: { etiqueta: "Deshacer", ejecutar: vi.fn() }, alVencer });
      result.current.avisar("dos");
      result.current.avisar("tres");
      result.current.avisar("cuatro");
    });
    expect(result.current.avisos.map((a) => a.mensaje)).toEqual(["dos", "tres", "cuatro"]);
    expect(alVencer).toHaveBeenCalledTimes(1);
  });

  it("closes a notice by id, which counts as expired", () => {
    const alVencer = vi.fn();
    const { result } = renderHook(() => useAvisosSala());
    let id = 0;
    act(() => { id = result.current.avisar("uno", { alVencer }); result.current.avisar("dos"); });
    act(() => { result.current.cerrar(id); });
    expect(result.current.avisos.map((a) => a.mensaje)).toEqual(["dos"]);
    expect(alVencer).toHaveBeenCalledTimes(1);
  });

  it("flushes pending delayed sends on unmount", () => {
    const alVencer = vi.fn();
    const { result, unmount } = renderHook(() => useAvisosSala());
    act(() => { result.current.avisar("AC-0012 validado.", { accion: { etiqueta: "Deshacer", ejecutar: vi.fn() }, alVencer }); });
    unmount();
    expect(alVencer).toHaveBeenCalledTimes(1);
    vi.advanceTimersByTime(10_000);
    expect(alVencer).toHaveBeenCalledTimes(1);
  });
});
