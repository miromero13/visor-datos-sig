import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { PronosticoLluvia } from "./PronosticoLluvia";

/** «Ver pronóstico» popover of the rain island (T54, S29 phase 1 item 12; design 01 `.island-pop`). Fixtures are test data only. */

const json = (status: number, body: unknown) => new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });
const horas = [
  { hora: "2026-12-10T19:00:00Z", precipitacionMm: 1.2, observada: true },
  { hora: "2026-12-10T20:00:00Z", precipitacionMm: 9.6, observada: false },
  { hora: "2026-12-10T21:00:00Z", precipitacionMm: 3, observada: false },
];
let respuesta: Response;
const fetchMock = vi.fn(async (_url: string) => respuesta.clone());
beforeEach(() => { fetchMock.mockClear(); vi.stubGlobal("fetch", fetchMock); });

describe("PronosticoLluvia", () => {
  it("draws one bar per hour, highlights the ones over the threshold and names the source", async () => {
    respuesta = json(200, { data: { generadoEn: "2026-12-10T20:05:00Z", fuente: "Open-Meteo", umbralMmHora: 8, horas } });
    render(<PronosticoLluvia onCerrar={vi.fn()} />);
    const barras = await screen.findAllByTestId("barra-lluvia");
    expect(barras).toHaveLength(3);
    expect(barras.map((b) => b.getAttribute("data-sobre-umbral"))).toEqual(["false", "true", "false"]);
    expect(barras.map((b) => b.getAttribute("data-observada"))).toEqual(["true", "false", "false"]);
    expect(screen.getByText("16:00, 9,6 milímetros previstos")).toBeInTheDocument();
    expect(screen.getByText("umbral 8 mm/h")).toBeInTheDocument();
    expect(screen.getByText(/Fuente Open-Meteo · actualizado a las 16:05/)).toBeInTheDocument();
    expect(screen.getByRole("region", { name: "Pronóstico horario de lluvia" })).toBeInTheDocument();
    expect(fetchMock.mock.calls[0][0]).toBe("/api/public/clima/pronostico");
  });

  it("says the threshold is not calibrated instead of drawing one", async () => {
    respuesta = json(200, { data: { generadoEn: "2026-12-10T20:05:00Z", fuente: "Open-Meteo", umbralMmHora: null, horas } });
    render(<PronosticoLluvia onCerrar={vi.fn()} />);
    expect(await screen.findByText(/umbral sin calibrar/)).toBeInTheDocument();
    expect(screen.queryByText(/mm\/h/)).toBeNull();
    expect((await screen.findAllByTestId("barra-lluvia")).every((b) => b.getAttribute("data-sobre-umbral") === "false")).toBe(true);
  });

  it("says there is no hourly data yet with an empty series", async () => {
    respuesta = json(200, { data: { generadoEn: "2026-12-10T20:05:00Z", fuente: "Open-Meteo", umbralMmHora: null, horas: [] } });
    render(<PronosticoLluvia onCerrar={vi.fn()} />);
    expect(await screen.findByText("Todavía no hay lluvia horaria registrada de Open-Meteo.")).toBeInTheDocument();
    expect(screen.queryAllByTestId("barra-lluvia")).toHaveLength(0);
  });

  it("shows the API error with a retry", async () => {
    respuesta = json(503, { detail: "El pronóstico no está disponible." });
    render(<PronosticoLluvia onCerrar={vi.fn()} />);
    expect(await screen.findByRole("alert")).toHaveTextContent("El pronóstico no está disponible.");
    respuesta = json(200, { data: { generadoEn: "2026-12-10T20:05:00Z", fuente: "Open-Meteo", umbralMmHora: 8, horas } });
    fireEvent.click(screen.getByRole("button", { name: "Reintentar" }));
    await waitFor(() => expect(screen.getAllByTestId("barra-lluvia")).toHaveLength(3));
  });

  it("offers «Revisar órdenes preventivas» only when it can open them, and closes with Escape", async () => {
    respuesta = json(200, { data: { generadoEn: "2026-12-10T20:05:00Z", fuente: "Open-Meteo", umbralMmHora: 8, horas } });
    const onCerrar = vi.fn();
    const onRevisarOrdenes = vi.fn();
    const { rerender } = render(<PronosticoLluvia onCerrar={onCerrar} />);
    await screen.findAllByTestId("barra-lluvia");
    expect(screen.queryByRole("button", { name: "Revisar órdenes preventivas" })).toBeNull();
    rerender(<PronosticoLluvia onCerrar={onCerrar} onRevisarOrdenes={onRevisarOrdenes} />);
    fireEvent.click(screen.getByRole("button", { name: "Revisar órdenes preventivas" }));
    expect(onRevisarOrdenes).toHaveBeenCalledTimes(1);
    fireEvent.keyDown(document, { key: "Escape" });
    expect(onCerrar).toHaveBeenCalledTimes(1);
  });
});
