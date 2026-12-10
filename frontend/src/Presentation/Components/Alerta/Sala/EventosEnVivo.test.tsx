import { fireEvent, render, screen, within } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import { EventosEnVivo } from "./EventosEnVivo";
import type { EventoSala } from "@/Presentation/Hooks/useSala";

/** «Eventos en vivo» panel of the Sala (T41b). Fixtures are test data only. */

const ev = (id: string, extra: Partial<EventoSala>): EventoSala =>
  ({ id, at: "2026-12-09T18:05:00Z", grupo: "reportes", titulo: id, detalle: null, idIncidente: null, idOrden: null, ...extra });
const reporte = ev("e1", { titulo: "Nuevo reporte · Sumidero tapado", detalle: "AC-SUMI1-00001 · AguaDrenaje", idIncidente: "s1", at: "2026-12-09T18:05:00Z" });
const restriccion = ev("e2", { grupo: "restricciones", titulo: "Restricción activada", idIncidente: "s1", at: "2026-12-09T03:07:00Z" });
const orden = ev("e3", { grupo: "cuadrillas", titulo: "Orden Asignada · Ana Cuadrilla", detalle: "AC-SUMI2-00002", idIncidente: "s2", idOrden: "o2" });
const lluvia = ev("e4", { grupo: "lluvia", titulo: "Alerta de lluvia", detalle: "Lluvia fuerte prevista." });

const lista = () => screen.getByRole("list", { name: "Eventos en vivo" });
const titulos = () => within(lista()).queryAllByRole("listitem").map((li) => li.querySelector("[data-titulo]")?.textContent);

function montar(eventos: EventoSala[], extra: Partial<Parameters<typeof EventosEnVivo>[0]> = {}) {
  const onAbrirIncidente = vi.fn();
  const props = { eventos, conexion: "en-vivo" as const, onAbrirIncidente, ...extra };
  const view = render(<EventosEnVivo {...props} />);
  return { ...view, onAbrirIncidente, actualizar: (nuevos: EventoSala[]) => view.rerender(<EventosEnVivo {...props} eventos={nuevos} />) };
}

describe("EventosEnVivo", () => {
  it("shows the heading, the events newest first with time in Santa Cruz and the detail", () => {
    montar([reporte, restriccion]);
    expect(screen.getByRole("heading", { level: 2, name: "Eventos en vivo" })).toBeInTheDocument();
    expect(titulos()).toEqual(["Nuevo reporte · Sumidero tapado", "Restricción activada"]);
    const items = within(lista()).getAllByRole("listitem");
    expect(within(items[0]).getByText("14:05").tagName).toBe("TIME");
    expect(within(items[0]).getByText("14:05")).toHaveAttribute("dateTime", "2026-12-09T18:05:00Z");
    expect(within(items[1]).getByText("23:07")).toBeInTheDocument();
    expect(within(items[0]).getByText("AC-SUMI1-00001 · AguaDrenaje")).toBeInTheDocument();
  });

  it("filters by group with pressed chips", () => {
    montar([reporte, restriccion, orden, lluvia]);
    const grupo = screen.getByRole("group", { name: "Filtrar eventos" });
    const chips = within(grupo).getAllByRole("button");
    expect(chips.map((b) => b.textContent)).toEqual(["Todos", "Reportes", "Restricciones", "Cuadrillas", "Lluvia"]);
    expect(within(grupo).getByRole("button", { name: "Todos" })).toHaveAttribute("aria-pressed", "true");
    fireEvent.click(within(grupo).getByRole("button", { name: "Cuadrillas" }));
    expect(within(grupo).getByRole("button", { name: "Cuadrillas" })).toHaveAttribute("aria-pressed", "true");
    expect(within(grupo).getByRole("button", { name: "Todos" })).toHaveAttribute("aria-pressed", "false");
    expect(titulos()).toEqual(["Orden Asignada · Ana Cuadrilla"]);
    fireEvent.click(within(grupo).getByRole("button", { name: "Lluvia" }));
    expect(titulos()).toEqual(["Alerta de lluvia"]);
    fireEvent.click(within(grupo).getByRole("button", { name: "Restricciones" }));
    expect(titulos()).toEqual(["Restricción activada"]);
    fireEvent.click(within(grupo).getByRole("button", { name: "Reportes" }));
    expect(titulos()).toEqual(["Nuevo reporte · Sumidero tapado"]);
    fireEvent.click(within(grupo).getByRole("button", { name: "Todos" }));
    expect(titulos()).toHaveLength(4);
  });

  it("says when a filter has no events", () => {
    montar([reporte]);
    fireEvent.click(screen.getByRole("button", { name: "Lluvia" }));
    expect(screen.getByText("Sin eventos de este tipo en esta sesión.")).toBeInTheDocument();
  });

  it("pauses the flow: the list stays frozen, counts the pending events and shows them on resume", () => {
    const { actualizar } = montar([restriccion]);
    const boton = screen.getByRole("button", { name: "Pausar flujo" });
    expect(boton).toHaveAttribute("aria-pressed", "false");
    fireEvent.click(boton);
    expect(screen.getByRole("button", { name: "Reanudar flujo" })).toHaveAttribute("aria-pressed", "true");
    actualizar([orden, reporte, restriccion]);
    expect(titulos()).toEqual(["Restricción activada"]);
    expect(screen.getByRole("status")).toHaveTextContent("2 eventos nuevos en pausa");
    actualizar([lluvia, orden, reporte, restriccion]);
    expect(screen.getByRole("status")).toHaveTextContent("3 eventos nuevos en pausa");
    fireEvent.click(screen.getByRole("button", { name: "Reanudar flujo" }));
    expect(screen.getByRole("button", { name: "Pausar flujo" })).toHaveAttribute("aria-pressed", "false");
    expect(titulos()).toEqual(["Alerta de lluvia", "Orden Asignada · Ana Cuadrilla", "Nuevo reporte · Sumidero tapado", "Restricción activada"]);
    expect(screen.queryByText(/en pausa/)).not.toBeInTheDocument();
  });

  it("says «1 evento nuevo en pausa» in singular", () => {
    const { actualizar } = montar([]);
    fireEvent.click(screen.getByRole("button", { name: "Pausar flujo" }));
    actualizar([reporte]);
    expect(screen.getByRole("status")).toHaveTextContent("1 evento nuevo en pausa");
  });

  it("starts empty and says the feed fills live", () => {
    montar([]);
    expect(screen.getByText("Todavía no llegaron eventos en esta sesión. Aparecen acá en el momento.")).toBeInTheDocument();
    expect(screen.queryByText(/Sin conexión en vivo/)).not.toBeInTheDocument();
  });

  it("adds the disconnected notice when the hub is down", () => {
    montar([], { conexion: "desconectado" });
    expect(screen.getByText("Todavía no llegaron eventos en esta sesión. Aparecen acá en el momento.")).toBeInTheDocument();
    expect(screen.getByText("Sin conexión en vivo: los eventos se retoman al reconectar.")).toBeInTheDocument();
  });

  it("opens the incident of an event", () => {
    const { onAbrirIncidente } = montar([reporte, lluvia]);
    fireEvent.click(within(lista()).getByRole("button", { name: /Nuevo reporte · Sumidero tapado/ }));
    expect(onAbrirIncidente).toHaveBeenCalledWith("s1");
    expect(within(lista()).queryByRole("button", { name: /Alerta de lluvia/ })).not.toBeInTheDocument();
  });

  it("opens the order when onAbrirOrden is given, otherwise its incident", () => {
    const onAbrirOrden = vi.fn();
    const { onAbrirIncidente, unmount } = montar([orden], { onAbrirOrden });
    fireEvent.click(within(lista()).getByRole("button", { name: /Orden Asignada/ }));
    expect(onAbrirOrden).toHaveBeenCalledWith("o2");
    expect(onAbrirIncidente).not.toHaveBeenCalled();
    unmount();
    const otro = montar([orden]);
    fireEvent.click(within(lista()).getByRole("button", { name: /Orden Asignada/ }));
    expect(otro.onAbrirIncidente).toHaveBeenCalledWith("s2");
  });
});
