import { fireEvent, render, screen, within } from "@testing-library/react";
import { beforeAll, describe, expect, it, vi } from "vitest";
import { AtajosSala } from "./AtajosSala";

/** Keyboard shortcuts help of the Sala (T41c, S15). jsdom has no showModal: a minimal polyfill for this file only. */

beforeAll(() => {
  const proto = HTMLDialogElement.prototype as unknown as Record<string, unknown>;
  proto.showModal = function (this: HTMLDialogElement) { this.setAttribute("open", ""); };
  proto.close = function (this: HTMLDialogElement) { if (!this.hasAttribute("open")) return; this.removeAttribute("open"); this.dispatchEvent(new Event("close")); };
});

function Envoltorio({ abierta, onCerrar }: { abierta: boolean; onCerrar: () => void }) {
  return <div><button type="button">Atajos</button><AtajosSala abierta={abierta} onCerrar={onCerrar} /></div>;
}

describe("AtajosSala", () => {
  it("is closed until opened", () => {
    render(<Envoltorio abierta={false} onCerrar={vi.fn()} />);
    expect(screen.queryByRole("dialog")).toBeNull();
  });

  it("lists exactly the shortcuts of the Sala", () => {
    render(<Envoltorio abierta onCerrar={vi.fn()} />);
    const dialogo = screen.getByRole("dialog", { name: "Atajos de teclado" });
    const filas = within(dialogo).getAllByRole("listitem").map((li) => li.textContent);
    expect(filas).toEqual([
      "Abrí la paleta de comandos⌘K / Ctrl K",
      "Pasá al reporte siguiente / anteriorJ / K",
      "Cerrá el detalle o el panel abiertoEsc",
      "Cambiá de vista: Bandeja, Órdenes, Análisis, Lluvia1 a 4",
      "Mostrá u ocultá las capas del mapaL",
      "Mirá esta ayuda?",
    ]);
  });

  it("closes with the Cerrar button and with Escape, returning focus to the opener", () => {
    const onCerrar = vi.fn();
    const { rerender } = render(<Envoltorio abierta={false} onCerrar={onCerrar} />);
    const abridor = screen.getByRole("button", { name: "Atajos" });
    abridor.focus();
    rerender(<Envoltorio abierta onCerrar={onCerrar} />);
    fireEvent.click(screen.getByRole("button", { name: "Cerrar" }));
    expect(onCerrar).toHaveBeenCalledTimes(1);
    const dialogo = screen.getByRole("dialog");
    const cancel = new Event("cancel", { cancelable: true });
    dialogo.dispatchEvent(cancel);
    expect(cancel.defaultPrevented).toBe(true);
    expect(onCerrar).toHaveBeenCalledTimes(2);
    rerender(<Envoltorio abierta={false} onCerrar={onCerrar} />);
    expect(screen.queryByRole("dialog")).toBeNull();
    expect(document.activeElement).toBe(abridor);
  });
});
