import { fireEvent, render, renderHook } from "@testing-library/react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { useAtajosSala } from "./useAtajosSala";

/** Keyboard shortcuts of the Sala (T41c, S15). */

const h = { siguiente: vi.fn(), anterior: vi.fn(), cerrar: vi.fn(), vista: vi.fn(), capas: vi.fn(), ayuda: vi.fn(), paleta: vi.fn() };
const llamadas = () => Object.fromEntries(Object.entries(h).map(([k, f]) => [k, f.mock.calls]));
const ninguna = { siguiente: [], anterior: [], cerrar: [], vista: [], capas: [], ayuda: [], paleta: [] };
const tecla = (key: string, init: KeyboardEventInit = {}, target: EventTarget = window) => {
  const e = new KeyboardEvent("keydown", { key, bubbles: true, cancelable: true, ...init });
  target.dispatchEvent(e);
  return e;
};

beforeEach(() => { Object.values(h).forEach((f) => f.mockReset()); document.body.innerHTML = ""; });

describe("useAtajosSala", () => {
  it("maps J/K, Escape, 1-4, L and ? to their handlers", () => {
    renderHook(() => useAtajosSala(h));
    tecla("j"); tecla("K", { shiftKey: true }); tecla("Escape"); tecla("1"); tecla("4"); tecla("l"); tecla("?", { shiftKey: true });
    expect(llamadas()).toEqual({ ...ninguna, siguiente: [[]], anterior: [[]], cerrar: [[]], vista: [[1], [4]], capas: [[]], ayuda: [[]] });
  });

  it("opens the palette with Meta+K and Ctrl+K and prevents the browser default", () => {
    renderHook(() => useAtajosSala(h));
    const meta = tecla("k", { metaKey: true });
    const ctrl = tecla("K", { ctrlKey: true });
    expect(meta.defaultPrevented).toBe(true);
    expect(ctrl.defaultPrevented).toBe(true);
    expect(llamadas()).toEqual({ ...ninguna, paleta: [[], []] });
  });

  it("ignores other modifier combos and unmapped keys", () => {
    renderHook(() => useAtajosSala(h));
    tecla("j", { ctrlKey: true }); tecla("l", { metaKey: true }); tecla("1", { altKey: true }); tecla("5"); tecla("x");
    expect(llamadas()).toEqual(ninguna);
  });

  it("inside a text field only Escape and Ctrl+K work", () => {
    renderHook(() => useAtajosSala(h));
    const { container } = render(<div><input aria-label="campo" /><textarea aria-label="area" /><select aria-label="sel" /><div contentEditable suppressContentEditableWarning><span>texto</span></div></div>);
    for (const el of [container.querySelector("input")!, container.querySelector("textarea")!, container.querySelector("select")!, container.querySelector("span")!]) {
      fireEvent.keyDown(el, { key: "j" }); fireEvent.keyDown(el, { key: "2" }); fireEvent.keyDown(el, { key: "l" }); fireEvent.keyDown(el, { key: "?" });
    }
    expect(llamadas()).toEqual(ninguna);
    fireEvent.keyDown(container.querySelector("input")!, { key: "Escape" });
    fireEvent.keyDown(container.querySelector("textarea")!, { key: "k", ctrlKey: true });
    expect(llamadas()).toEqual({ ...ninguna, cerrar: [[]], paleta: [[]] });
  });

  it("while a dialog is open only Escape and Meta+K work", () => {
    renderHook(() => useAtajosSala(h));
    const dialogo = document.createElement("dialog");
    dialogo.setAttribute("open", "");
    document.body.appendChild(dialogo);
    tecla("j"); tecla("3"); tecla("l"); tecla("?");
    expect(llamadas()).toEqual(ninguna);
    tecla("Escape"); tecla("k", { metaKey: true });
    expect(llamadas()).toEqual({ ...ninguna, cerrar: [[]], paleta: [[]] });
    dialogo.removeAttribute("open");
    tecla("j");
    expect(h.siguiente).toHaveBeenCalledTimes(1);
  });

  it("does nothing when inactive and stops listening on unmount", () => {
    const { rerender, unmount } = renderHook(({ activo }) => useAtajosSala(h, activo), { initialProps: { activo: false } });
    const k = tecla("k", { metaKey: true });
    tecla("j");
    expect(k.defaultPrevented).toBe(false);
    expect(llamadas()).toEqual(ninguna);
    rerender({ activo: true });
    tecla("j");
    unmount();
    tecla("j");
    expect(h.siguiente).toHaveBeenCalledTimes(1);
  });

  it("goes back live with G and opens the palette with /, but not while typing (T58)", () => {
    const enVivo = vi.fn();
    renderHook(() => useAtajosSala({ ...h, enVivo }));
    const barra = tecla("/");
    tecla("g");
    expect(barra.defaultPrevented).toBe(true);
    expect(h.paleta).toHaveBeenCalledTimes(1);
    expect(enVivo).toHaveBeenCalledTimes(1);
    const { container } = render(<input aria-label="campo" />);
    fireEvent.keyDown(container.querySelector("input")!, { key: "/" });
    fireEvent.keyDown(container.querySelector("input")!, { key: "g" });
    expect(h.paleta).toHaveBeenCalledTimes(1);
    expect(enVivo).toHaveBeenCalledTimes(1);
  });

  it("uses the latest handlers without re-subscribing", () => {
    const primero = { ...h, siguiente: vi.fn() };
    const segundo = { ...h, siguiente: vi.fn() };
    const { rerender } = renderHook(({ hs }) => useAtajosSala(hs), { initialProps: { hs: primero } });
    rerender({ hs: segundo });
    tecla("j");
    expect(primero.siguiente).not.toHaveBeenCalled();
    expect(segundo.siguiente).toHaveBeenCalledTimes(1);
  });

  it("goes back live with G and opens the palette with /, but not while typing (T58)", () => {
    const enVivo = vi.fn();
    renderHook(() => useAtajosSala({ ...h, enVivo }));
    const barra = tecla("/");
    tecla("g");
    expect(barra.defaultPrevented).toBe(true);
    expect(h.paleta).toHaveBeenCalledTimes(1);
    expect(enVivo).toHaveBeenCalledTimes(1);
    const { container } = render(<input aria-label="campo" />);
    fireEvent.keyDown(container.querySelector("input")!, { key: "/" });
    fireEvent.keyDown(container.querySelector("input")!, { key: "g" });
    expect(h.paleta).toHaveBeenCalledTimes(1);
    expect(enVivo).toHaveBeenCalledTimes(1);
  });
});
