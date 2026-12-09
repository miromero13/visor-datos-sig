import { render, screen } from "@testing-library/react";
import { MemoryRouter } from "react-router-dom";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { App } from "./App";
import { resetCore } from "@/test/alertaCoreMock";

vi.mock("maplibre-gl", async () => (await import("@/test/maplibreMock")).maplibreMock);
vi.mock("@microsoft/signalr", async () => (await import("@/test/signalrMock")).signalrMock);
vi.mock("@/Infrastructure/Engine/alertaCore", async () => ({ cargarAlertaCore: async () => (await import("@/test/alertaCoreMock")).alertaCoreMock }));
vi.stubGlobal("ResizeObserver", class { observe = vi.fn(); disconnect = vi.fn(); });

const json = (status: number, body: unknown) => new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });
let roles: string[] | null = null;

beforeEach(() => {
  resetCore();
  vi.stubGlobal("fetch", vi.fn(async (input: string) => {
    const url = String(input);
    if (url === "/api/cuentas/yo") return roles ? json(200, { data: { cuenta: { id: "c1", email: "e@example.com", nombre: "Equipo", roles, estado: "Activa", vinculadaLocal: true } } }) : json(401, {});
    if (url === "/api/auth/alerta/refresh") return json(401, {});
    if (url === "/api/grafo/vigente") return json(503, { detail: "sin grafo" });
    if (url === "/api/restricciones/vigentes") return json(503, { detail: "sin grafo" });
    return json(200, { data: { items: [], total: 0, page: 1, pageSize: 50, restriccionesSinRemapear: 0, categorias: [] } });
  }));
});
afterEach(() => { vi.unstubAllGlobals(); roles = null; });

const renderAt = (path: string) => render(<MemoryRouter initialEntries={[path]}><App hostname="alerta.devhooh.com" /></MemoryRouter>);

describe("/panel/escenarios route", () => {
  it("asks for the team sign-in without a session", async () => {
    renderAt("/panel/escenarios");
    expect(await screen.findByRole("heading", { name: "Panel del equipo" })).toBeInTheDocument();
    expect(screen.queryByRole("heading", { name: "Mesa de escenarios" })).not.toBeInTheDocument();
  });

  it("does not open for an account without a team role", async () => {
    roles = ["Ciudadano"];
    renderAt("/panel/escenarios");
    expect(await screen.findByText(/Tu cuenta todavía no tiene un rol del equipo/)).toBeInTheDocument();
    expect(screen.queryByRole("heading", { name: "Mesa de escenarios" })).not.toBeInTheDocument();
  });

  it.each(["Validador", "Cuadrilla", "Administrador"])("opens the Mesa (lazily) for %s", async (rol) => {
    roles = [rol];
    renderAt("/panel/escenarios");
    expect(await screen.findByRole("heading", { name: "Mesa de escenarios" })).toBeInTheDocument();
    expect(await screen.findByText(/Todavía no hay un grafo vial publicado/)).toBeInTheDocument();
  });

  it("the Sala de situación links to the Mesa", async () => {
    roles = ["Validador"];
    renderAt("/panel");
    expect(await screen.findByRole("link", { name: "Mesa de escenarios" })).toHaveAttribute("href", "/panel/escenarios");
  });
});
