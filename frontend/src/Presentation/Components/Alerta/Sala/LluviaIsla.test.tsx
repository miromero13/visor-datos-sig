import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { LluviaIsla } from "./LluviaIsla";

/** Rain island of the Sala top bar (T41a): the public rain state exactly as the API gives it. Fixtures are test data only. */

const json = (status: number, body: unknown) => new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });
const alerta = (nivel: string, alertaActiva: boolean, extra: Record<string, unknown> = {}) => ({
  nivel, alertaActiva, aplicaA: "AguaDrenaje", mensaje: "", lluviaObservadaMm: null, precipitacionMm: null, precipitacionMaxHorariaMm: null, umbralMm: null,
  fuenteUmbral: null, fuente: "Open-Meteo", fechaPronostico: null, vigenteDesde: null, vigenteHasta: null, desactualizado: false, atribucion: "Open-Meteo (CC BY 4.0)", ...extra,
});

let respuesta: Response;
const fetchMock = vi.fn(async (input: string) => (String(input) === "/api/public/clima/alerta" ? respuesta.clone() : json(404, {})));
const llamadas = () => fetchMock.mock.calls.filter(([url]) => String(url) === "/api/public/clima/alerta").length;

beforeEach(() => {
  fetchMock.mockClear();
  vi.stubGlobal("fetch", fetchMock);
});

describe("LluviaIsla", () => {
  it("shows the level and the rain figures the API gives, as an active alert", async () => {
    respuesta = json(200, { data: alerta("Naranja", true, { lluviaObservadaMm: 8, precipitacionMm: 52, precipitacionMaxHorariaMm: 14 }) });
    render(<LluviaIsla version={0} />);
    const nivel = await screen.findByText("Alerta naranja");
    expect(screen.getByText("Lluvia observada: 8 mm · Pronóstico: 52 mm (máx. 14 mm por hora)")).toBeInTheDocument();
    expect(nivel.closest("[data-alerta-activa]")).toHaveAttribute("data-alerta-activa", "true");
    expect(screen.queryByRole("button")).not.toBeInTheDocument();
  });

  it("shows an honest state without figures when the threshold is not calibrated", async () => {
    respuesta = json(200, { data: alerta("SinUmbralCalibrado", false) });
    render(<LluviaIsla version={0} />);
    const nivel = await screen.findByText("Sin umbral calibrado");
    expect(nivel.closest("[data-alerta-activa]")).toHaveAttribute("data-alerta-activa", "false");
    expect(screen.queryByText(/mm/)).not.toBeInTheDocument();
  });

  it("says there is no data when the API fails", async () => {
    respuesta = json(503, { detail: "caído" });
    render(<LluviaIsla version={0} />);
    expect(await screen.findByText("Lluvia: sin datos ahora")).toBeInTheDocument();
  });

  it("is a «Ver lluvia» button when it can open the rain view", async () => {
    respuesta = json(200, { data: alerta("Normal", false) });
    const onAbrir = vi.fn();
    render(<LluviaIsla version={0} onAbrir={onAbrir} />);
    await screen.findByText("Sin alerta");
    fireEvent.click(screen.getByRole("button", { name: "Ver lluvia" }));
    expect(onAbrir).toHaveBeenCalledTimes(1);
  });

  it("reads the API again when the Sala version changes", async () => {
    respuesta = json(200, { data: alerta("Normal", false) });
    const { rerender } = render(<LluviaIsla version={0} />);
    await screen.findByText("Sin alerta");
    expect(llamadas()).toBe(1);
    respuesta = json(200, { data: alerta("Roja", true) });
    rerender(<LluviaIsla version={1} />);
    expect(await screen.findByText("Alerta roja")).toBeInTheDocument();
    await waitFor(() => expect(llamadas()).toBe(2));
  });
});
