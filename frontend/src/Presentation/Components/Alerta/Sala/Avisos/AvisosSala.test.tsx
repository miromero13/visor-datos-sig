import { fireEvent, render, screen, within } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import { AvisosSala } from "./AvisosSala";

/** Stacked notices of the Sala (T54, S29; design 01 `.toasts`): bottom center, polite status region, an optional action button. */

describe("AvisosSala", () => {
  it("is an empty polite status region without notices", () => {
    render(<AvisosSala avisos={[]} onAccion={vi.fn()} />);
    const region = screen.getByRole("status");
    expect(region).toHaveAttribute("aria-live", "polite");
    expect(region).toBeEmptyDOMElement();
  });

  it("stacks the messages in order with their action buttons", () => {
    const onAccion = vi.fn();
    render(<AvisosSala avisos={[
      { id: 1, mensaje: "AC-0012 validado. Bloqueo en 2 tramos; el ruteo ya lo evita.", accion: { etiqueta: "Deshacer", ejecutar: vi.fn() } },
      { id: 2, mensaje: "Capa activada: Cuadrillas" },
    ]} onAccion={onAccion} />);
    const region = screen.getByRole("status");
    expect(region.children).toHaveLength(2);
    expect(region.children[0]).toHaveTextContent("AC-0012 validado. Bloqueo en 2 tramos; el ruteo ya lo evita.");
    expect(within(region.children[1] as HTMLElement).queryByRole("button")).toBeNull();
    fireEvent.click(within(region).getByRole("button", { name: "Deshacer" }));
    expect(onAccion).toHaveBeenCalledWith(1);
  });

  it("closes a notice with an action (a delayed send then leaves at once, D2); a plain notice has no close button", () => {
    const onCerrar = vi.fn();
    render(<AvisosSala avisos={[
      { id: 4, mensaje: "AC-0012 rechazado: fuera de zona. No se publica.", accion: { etiqueta: "Deshacer", ejecutar: vi.fn() } },
      { id: 5, mensaje: "Capa activada: Cuadrillas" },
    ]} onAccion={vi.fn()} onCerrar={onCerrar} />);
    const botones = screen.getAllByRole("button", { name: "Cerrar aviso" });
    expect(botones).toHaveLength(1);
    fireEvent.click(botones[0]);
    expect(onCerrar).toHaveBeenCalledWith(4);
  });
});
