import { fireEvent, render, screen, within } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import { CapasSala } from "./CapasSala";
import type { GrupoCapaSala } from "@/Infrastructure/Maps/alertaLayers";

/** Layers popover of the Sala (T41c, S15). */

const visibles: Record<GrupoCapaSala, boolean> = { incidentes: true, restricciones: false, ordenes: true, ejecuciones: true };
const todos: GrupoCapaSala[] = ["incidentes", "restricciones", "ordenes", "ejecuciones"];

function montar(props: Partial<Parameters<typeof CapasSala>[0]> = {}) {
  const onCerrar = vi.fn();
  const onCambiar = vi.fn();
  const utils = render(<div><button type="button">afuera</button><CapasSala abierta onCerrar={onCerrar} visibles={visibles} onCambiar={onCambiar} grupos={todos} {...props} /></div>);
  return { ...utils, onCerrar, onCambiar };
}

describe("CapasSala", () => {
  it("renders nothing when closed", () => {
    montar({ abierta: false });
    expect(screen.queryByRole("dialog")).toBeNull();
    expect(screen.queryByRole("button", { name: /Incidentes/ })).toBeNull();
  });

  it("lists one switch per group with its label, description and state", () => {
    montar();
    const panel = screen.getByRole("dialog", { name: "Capas del mapa" });
    const botones = within(panel).getAllByRole("button");
    expect(botones.map((b) => b.querySelector("span")?.textContent)).toEqual(["Incidentes", "Restricciones de ruteo", "Órdenes de cuadrilla", "Puntos GPS de ejecuciones"]);
    expect(botones.map((b) => b.getAttribute("aria-pressed"))).toEqual(["true", "false", "true", "true"]);
    botones.forEach((b) => expect(b.querySelector("small")?.textContent?.trim()).toBeTruthy());
  });

  it("only shows the requested groups", () => {
    montar({ grupos: ["incidentes", "restricciones"] });
    expect(within(screen.getByRole("dialog")).getAllByRole("button")).toHaveLength(2);
  });

  it("toggles a group", () => {
    const { onCambiar, onCerrar } = montar();
    fireEvent.click(screen.getByRole("button", { name: /Restricciones de ruteo/ }));
    fireEvent.click(screen.getByRole("button", { name: /Incidentes/ }));
    expect(onCambiar.mock.calls).toEqual([["restricciones", true], ["incidentes", false]]);
    expect(onCerrar).not.toHaveBeenCalled();
  });

  it("closes with Escape and with a click outside, not with a click inside", () => {
    const { onCerrar } = montar();
    fireEvent.pointerDown(screen.getByRole("button", { name: /Incidentes/ }));
    expect(onCerrar).not.toHaveBeenCalled();
    fireEvent.pointerDown(screen.getByRole("button", { name: "afuera" }));
    expect(onCerrar).toHaveBeenCalledTimes(1);
    fireEvent.keyDown(document, { key: "Escape" });
    expect(onCerrar).toHaveBeenCalledTimes(2);
  });

  it("does not listen while closed", () => {
    const { onCerrar } = montar({ abierta: false });
    fireEvent.pointerDown(screen.getByRole("button", { name: "afuera" }));
    fireEvent.keyDown(document, { key: "Escape" });
    expect(onCerrar).not.toHaveBeenCalled();
  });
});
