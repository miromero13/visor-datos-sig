import { render, screen } from "@testing-library/react";
import { MemoryRouter } from "react-router-dom";
import { afterEach, describe, expect, it, vi } from "vitest";
import { App } from "./App";

afterEach(() => vi.unstubAllGlobals());

describe("/panel route", () => {
  it("opens the Alerta Cruceña team panel without touching the water-module login", async () => {
    vi.stubGlobal("fetch", vi.fn().mockResolvedValue(new Response("{}", { status: 401 })));
    render(<MemoryRouter initialEntries={["/panel"]}><App /></MemoryRouter>);
    expect(await screen.findByRole("heading", { name: "Panel del equipo" })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Ingresar con cuenta local" })).toBeInTheDocument();
    expect(screen.queryByRole("heading", { name: /ingresá a tu espacio/i })).not.toBeInTheDocument();
  });
});
