import { act, fireEvent, render, screen } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { BannerDesconexion } from "./BannerDesconexion";
import { IndicadorEnVivo } from "./IndicadorEnVivo";
import { horaLaPaz } from "./horaLaPaz";

/** Hub connection state in the Sala (T54, S29 phase 1 item 9; design 01 `.live`, `.banner`). Times are America/La_Paz (UTC−4). */

beforeEach(() => { vi.useFakeTimers(); vi.setSystemTime(new Date("2026-12-10T20:45:07Z")); });
afterEach(() => vi.useRealTimers());

describe("horaLaPaz", () => {
  it("formats in America/La_Paz, 24 h, with or without seconds", () => {
    expect(horaLaPaz(new Date("2026-12-10T20:45:07Z"))).toBe("16:45");
    expect(horaLaPaz(new Date("2026-12-10T20:45:07Z"), true)).toBe("16:45:07");
    expect(horaLaPaz(new Date("2026-12-11T03:05:00Z"))).toBe("23:05");
    expect(horaLaPaz(new Date("2026-12-11T04:00:00Z"))).toBe("00:00");
  });
});

describe("IndicadorEnVivo", () => {
  it("shows «En vivo» with a ticking La Paz clock while connected", () => {
    render(<IndicadorEnVivo estado="conectado" ultimoDato={new Date("2026-12-10T20:45:00Z")} />);
    const indicador = screen.getByRole("status");
    expect(indicador).toHaveTextContent("En vivo · 16:45:07");
    expect(indicador).toHaveAttribute("data-estado", "conectado");
    act(() => { vi.advanceTimersByTime(2_000); });
    expect(indicador).toHaveTextContent("En vivo · 16:45:09");
  });

  it("shows «Desconectado · datos de HH:MM» when the hub is down or reconnecting", () => {
    const { rerender } = render(<IndicadorEnVivo estado="desconectado" ultimoDato={new Date("2026-12-10T20:39:00Z")} />);
    expect(screen.getByRole("status")).toHaveTextContent("Desconectado · datos de 16:39");
    expect(screen.getByRole("status")).toHaveAttribute("data-estado", "desconectado");
    rerender(<IndicadorEnVivo estado="reconectando" ultimoDato={new Date("2026-12-10T20:39:00Z")} />);
    expect(screen.getByRole("status")).toHaveTextContent("Desconectado · datos de 16:39");
  });

  it("does not invent a data time before the first connection", () => {
    const { rerender } = render(<IndicadorEnVivo estado="reconectando" ultimoDato={null} />);
    expect(screen.getByRole("status")).toHaveTextContent("Conectando…");
    rerender(<IndicadorEnVivo estado="desconectado" ultimoDato={null} />);
    expect(screen.getByRole("status")).toHaveTextContent("Desconectado");
    expect(screen.getByRole("status").textContent).not.toMatch(/\d/);
  });
});

describe("BannerDesconexion", () => {
  it("is hidden while connected and during the first connection", () => {
    const { rerender, container } = render(<BannerDesconexion estado="conectado" ultimoDato={new Date()} reintentando={false} onReintentar={vi.fn()} />);
    expect(container).toBeEmptyDOMElement();
    rerender(<BannerDesconexion estado="reconectando" ultimoDato={null} reintentando={false} onReintentar={vi.fn()} />);
    expect(container).toBeEmptyDOMElement();
  });

  it("says since when the data may be stale, how long ago, and that validating waits for the connection", () => {
    render(<BannerDesconexion estado="desconectado" ultimoDato={new Date("2026-12-10T20:39:00Z")} reintentando={false} onReintentar={vi.fn()} />);
    expect(screen.getByRole("alert")).toHaveTextContent(
      "Sin conexión en tiempo real desde las 16:39. Lo que ves puede estar desactualizado (última actualización hace 6 min). Validar se habilita al reconectar.",
    );
    act(() => { vi.advanceTimersByTime(60_000); });
    expect(screen.getByRole("alert")).toHaveTextContent("hace 7 min");
  });

  it("speaks honestly when there was never a connection", () => {
    render(<BannerDesconexion estado="desconectado" ultimoDato={null} reintentando={false} onReintentar={vi.fn()} />);
    expect(screen.getByRole("alert")).toHaveTextContent("Sin conexión en tiempo real. Lo que ves puede estar desactualizado. Validar se habilita al reconectar.");
  });

  it("shows while an established connection is reconnecting", () => {
    render(<BannerDesconexion estado="reconectando" ultimoDato={new Date("2026-12-10T20:45:00Z")} reintentando={false} onReintentar={vi.fn()} />);
    expect(screen.getByRole("alert")).toHaveTextContent("Sin conexión en tiempo real desde las 16:45.");
    expect(screen.getByRole("alert")).toHaveTextContent("hace menos de 1 min");
  });

  it("retries now, and shows the retry in progress", () => {
    const onReintentar = vi.fn();
    const { rerender } = render(<BannerDesconexion estado="desconectado" ultimoDato={null} reintentando={false} onReintentar={onReintentar} />);
    fireEvent.click(screen.getByRole("button", { name: "Reintentar ahora" }));
    expect(onReintentar).toHaveBeenCalledTimes(1);
    rerender(<BannerDesconexion estado="desconectado" ultimoDato={null} reintentando onReintentar={onReintentar} />);
    const boton = screen.getByRole("button", { name: "Reconectando…" });
    expect(boton).toBeDisabled();
    expect(boton).toHaveAttribute("aria-busy", "true");
  });
});
