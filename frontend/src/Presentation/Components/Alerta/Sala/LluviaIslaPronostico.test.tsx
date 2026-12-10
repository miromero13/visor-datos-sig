import { fireEvent, render, screen } from "@testing-library/react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { LluviaIsla } from "./LluviaIsla";

/** «Ver pronóstico» on the rain island (T54, S29 phase 1 item 12; design 01 `#island-btn`). Fixtures are test data only. */

const json = (status: number, body: unknown) => new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });
const alerta = { nivel: "Normal", alertaActiva: false, aplicaA: "AguaDrenaje", mensaje: "", lluviaObservadaMm: null, precipitacionMm: null, precipitacionMaxHorariaMm: null, umbralMm: null, fuenteUmbral: null, fuente: "Open-Meteo", fechaPronostico: null, vigenteDesde: null, vigenteHasta: null, desactualizado: false, atribucion: "" };
beforeEach(() => { vi.stubGlobal("fetch", vi.fn(async () => json(200, { data: alerta }))); });

describe("LluviaIsla «Ver pronóstico»", () => {
  it("is a toggle button for the forecast popover", async () => {
    const onVerPronostico = vi.fn();
    const { rerender } = render(<LluviaIsla version={0} onVerPronostico={onVerPronostico} pronosticoAbierto={false} />);
    await screen.findByText("Sin alerta");
    const boton = screen.getByRole("button", { name: "Ver pronóstico" });
    expect(boton).toHaveAttribute("aria-expanded", "false");
    fireEvent.click(boton);
    expect(onVerPronostico).toHaveBeenCalledTimes(1);
    rerender(<LluviaIsla version={0} onVerPronostico={onVerPronostico} pronosticoAbierto />);
    expect(screen.getByRole("button", { name: "Ver pronóstico" })).toHaveAttribute("aria-expanded", "true");
    expect(screen.queryByRole("button", { name: "Ver lluvia" })).toBeNull();
  });

  it("keeps «Ver lluvia» when only onAbrir is given", async () => {
    render(<LluviaIsla version={0} onAbrir={vi.fn()} />);
    await screen.findByText("Sin alerta");
    expect(screen.getByRole("button", { name: "Ver lluvia" })).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Ver pronóstico" })).toBeNull();
  });
});
