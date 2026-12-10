import { fireEvent, render, screen, within } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import { LineaTiempoSala } from "./LineaTiempoSala";
import type { LineaTiempoSala as Datos } from "@/Application/Services/alertaSala";

/** Bottom timeline of the Sala (design 01 `.scrubber`, S30 C6; T58). Times are America/La_Paz (UTC−4). Fixtures are test data only. */

const DESDE = "2026-12-10T14:45:00Z";
const cubetas = Array.from({ length: 36 }, (_, i) => ({ inicio: new Date(Date.parse(DESDE) + i * 600_000).toISOString(), reportes: i % 6 === 0 ? 2 : 0 }));
const datos: Datos = {
  desde: DESDE, hasta: "2026-12-10T20:45:00Z", cubetas, incidentes: [], restricciones: [],
  lluviaObservada: [{ hora: "2026-12-10T16:00:00Z", mm: 3 }, { hora: "2026-12-10T17:00:00Z", mm: 7.5 }],
};

const montar = (props: Partial<Parameters<typeof LineaTiempoSala>[0]> = {}) => {
  const handlers = { onRepetir: vi.fn(), onIrA: vi.fn(), onEnVivo: vi.fn() };
  const utils = render(<LineaTiempoSala datos={datos} error="" minuto={360} enVivo reproduciendo={false} {...handlers} {...props} />);
  return { ...utils, ...handlers };
};

describe("LineaTiempoSala", () => {
  it("draws 36 bars of 10 min, the observed rain curve with its source and the four time marks", () => {
    const { container } = montar();
    const linea = screen.getByRole("region", { name: "Línea de tiempo de las últimas 6 horas" });
    expect(container.querySelectorAll("[data-barra]")).toHaveLength(36);
    expect(container.querySelector("[data-curva-lluvia]")).not.toBeNull();
    expect(within(linea).getByText("12 reportes · punteada: lluvia observada (Open-Meteo)")).toBeInTheDocument();
    expect(within(linea).getByText("10:45 · 12:45 · 14:45 · 16:45")).toBeInTheDocument();
    expect(within(linea).getByText(/© OpenStreetMap contributors/)).toBeInTheDocument();
    expect(linea.textContent).not.toMatch(/demo/i);
    expect(within(linea).getByText("En vivo", { selector: "b" })).toBeInTheDocument();
    expect(within(linea).getByText("· reportes cada 10 min", { exact: false })).toBeInTheDocument();
    expect(within(linea).getByRole("button", { name: "En vivo G" })).toBeDisabled();
    expect(within(linea).getByRole("slider", { name: "Momento a mostrar en el mapa" })).toHaveAttribute("aria-valuetext", "En vivo");
  });

  it("hides the rain curve when Open-Meteo has no observed hours", () => {
    const { container } = montar({ datos: { ...datos, lluviaObservada: [] } });
    expect(container.querySelector("[data-curva-lluvia]")).toBeNull();
    expect(screen.getByText("12 reportes")).toBeInTheDocument();
    expect(screen.queryByText(/lluvia observada/)).toBeNull();
  });

  it("shows the replay moment, colours the bars already played and sends the scrub, play and live", () => {
    const { container, onRepetir, onIrA, onEnVivo } = montar({ minuto: 95, enVivo: false, reproduciendo: true });
    expect(screen.getByText("Reproduciendo 12:20")).toBeInTheDocument();
    expect(screen.getByText("· acciones en pausa", { exact: false })).toBeInTheDocument();
    expect(screen.getByRole("slider")).toHaveAttribute("aria-valuetext", "Reproduciendo 12:20");
    expect([...container.querySelectorAll("[data-barra]")].filter((b) => b.getAttribute("data-pasada") === "true")).toHaveLength(10);
    fireEvent.click(screen.getByRole("button", { name: "Pausar" }));
    expect(onRepetir).toHaveBeenCalledTimes(1);
    fireEvent.change(screen.getByRole("slider"), { target: { value: "200" } });
    expect(onIrA).toHaveBeenCalledWith(200);
    fireEvent.click(screen.getByRole("button", { name: "En vivo G" }));
    expect(onEnVivo).toHaveBeenCalledTimes(1);
  });

  it("offers «Repetir 6 h» when not playing", () => {
    const { onRepetir } = montar();
    fireEvent.click(screen.getByRole("button", { name: "Repetir 6 h" }));
    expect(onRepetir).toHaveBeenCalledTimes(1);
  });

  it("says when it is loading and shows the API error", () => {
    const { rerender } = render(<LineaTiempoSala datos={null} error="" minuto={360} enVivo reproduciendo={false} onRepetir={vi.fn()} onIrA={vi.fn()} onEnVivo={vi.fn()} />);
    expect(screen.getByText("Cargando la línea de tiempo…")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Repetir 6 h" })).toBeDisabled();
    rerender(<LineaTiempoSala datos={null} error="La base de datos no responde." minuto={360} enVivo reproduciendo={false} onRepetir={vi.fn()} onIrA={vi.fn()} onEnVivo={vi.fn()} />);
    expect(screen.getByText("La base de datos no responde.")).toBeInTheDocument();
  });
});
