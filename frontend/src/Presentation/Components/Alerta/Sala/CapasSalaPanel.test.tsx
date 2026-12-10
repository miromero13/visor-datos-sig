import { fireEvent, render, screen, within } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import { CapasSala } from "./CapasSala";

/** «Capas del mapa» with the artboard rows (T54, S29 phase 1 item 11; design 01 `LAYERS`); Sentinel only with a real source. */

const montar = (panel: Partial<NonNullable<Parameters<typeof CapasSala>[0]["panel"]>> = {}) => {
  const onCambiar = vi.fn();
  const utils = render(<CapasSala abierta onCerrar={vi.fn()} panel={{ visibles: { reportes: true, restricciones: true, cuadrillas: false }, onCambiar, ...panel }} />);
  return { ...utils, onCambiar };
};
const filas = () => within(screen.getByRole("dialog", { name: "Capas del mapa" })).getAllByRole("checkbox");

describe("CapasSala panel rows", () => {
  it("lists the real layers of the artboard with their descriptions; no Sentinel without a source", () => {
    montar();
    expect(filas().map((c) => c.closest("label")?.querySelector("span > span")?.textContent)).toEqual([
      "Reportes ciudadanos",
      "Restricciones vigentes",
      "Cuadrillas",
      "Servicios de emergencia",
      "Índice de susceptibilidad por tramo",
      "Concentración de reportes (Gi*)",
      "Accesibilidad a hospitales",
    ]);
    expect(screen.getByText("Pendientes (contorno) y validados (relleno)")).toBeInTheDocument();
    expect(screen.getByText("Posición GPS en vivo")).toBeInTheDocument();
    expect(screen.getByText("Evaluación multicriterio AHP · es un índice, no una predicción")).toBeInTheDocument();
    expect(screen.getByText("Minutos por hexágono con las restricciones vigentes")).toBeInTheDocument();
    expect(screen.queryByText(/Sentinel/)).toBeNull();
  });

  it("checks the visible rows and reports changes", () => {
    const { onCambiar } = montar();
    expect(filas().map((c) => (c as HTMLInputElement).checked)).toEqual([true, true, false, false, false, false, false]);
    fireEvent.click(screen.getByRole("checkbox", { name: /Cuadrillas/ }));
    fireEvent.click(screen.getByRole("checkbox", { name: /Reportes ciudadanos/ }));
    fireEvent.click(screen.getByRole("checkbox", { name: /Concentración de reportes/ }));
    expect(onCambiar.mock.calls).toEqual([["cuadrillas", true], ["reportes", false], ["concentracion", true]]);
  });

  it("shows a Sentinel row only for a configured source, with its real scene date", () => {
    montar({ sentinel: { sentinel1: { fecha: "2026-11-21" } } });
    expect(screen.getByRole("checkbox", { name: /Sentinel-1 GRD · agua detectada/ })).toBeInTheDocument();
    expect(screen.getByText("Escena 2026-11-21 · Contiene datos modificados de Copernicus Sentinel")).toBeInTheDocument();
    expect(screen.queryByText(/Sentinel-2/)).toBeNull();
  });

  it("shows loading and error notes of a row", () => {
    montar({ estados: { susceptibilidad: { cargando: true }, accesibilidad: { error: "No pudimos cargar la accesibilidad." } } });
    expect(screen.getByText("Cargando…")).toBeInTheDocument();
    expect(screen.getByText("No pudimos cargar la accesibilidad.")).toBeInTheDocument();
  });
});
