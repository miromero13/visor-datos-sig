import { render, screen, within } from "@testing-library/react";
import { MemoryRouter } from "react-router-dom";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { DashboardPage } from "./DashboardPage";

/** T34 (S11): the dashboard shows only what `/api/dashboard/summary` returns; no fallback figures. Fixtures are test data only. */

const layers = vi.hoisted(() => ({ getDashboardSummary: vi.fn() }));
vi.mock("@/Application/Services/layers", async (original) => ({ ...(await original<object>()), getDashboardSummary: layers.getDashboardSummary }));
vi.mock("@/Presentation/Layouts/AuthenticatedLayout", () => ({ AuthenticatedLayout: ({ children }: { children: React.ReactNode }) => <>{children}</> }));
const auth = vi.hoisted(() => ({ user: null as null | { id: number; login: string; name: string; roles: string[] } }));
vi.mock("@/Presentation/Components/AuthProvider", () => ({ useAuth: () => ({ user: auth.user }) }));

/** The figures the page used to invent when the API failed or had no data. */
const INVENTADOS = ["863", "15.281", "6.271", "578", "3.136", "941", "1.254", "627", "313"];
const renderPage = () => render(<MemoryRouter><DashboardPage /></MemoryRouter>);
const sinInventados = () => {
  for (const valor of INVENTADOS) expect(screen.queryByText(valor)).not.toBeInTheDocument();
  expect(screen.queryByText(/Lucía/)).not.toBeInTheDocument();
};

beforeEach(() => {
  layers.getDashboardSummary.mockReset();
  auth.user = { id: 1, login: "operador", name: "", roles: ["Operador"] };
});

describe("DashboardPage (T34: only real API values)", () => {
  it("shows an error and no invented figures when the summary cannot be loaded", async () => {
    layers.getDashboardSummary.mockRejectedValue(new Error("La solicitud falló (HTTP 503)."));
    renderPage();
    expect(await screen.findByRole("alert")).toHaveTextContent("No pudimos cargar el resumen del panel. La solicitud falló (HTTP 503).");
    sinInventados();
    expect(screen.getAllByText("Sin dato").length).toBeGreaterThan(0);
    expect(screen.getByText("Hola · Resumen del padrón catastral y órdenes de servicio")).toBeInTheDocument();
  });

  it("shows the empty state with zeros from the API instead of fallback numbers", async () => {
    layers.getDashboardSummary.mockResolvedValue({
      data: { totales: { manzanas: 0, lotes: 0, codigosFijos: 0, vias: 0, totalEntidades: 0, operadoresActivos: 0 }, estados: [] },
    });
    renderPage();
    expect(await screen.findByText("Todavía no hay códigos fijos cargados. Cargalos desde Migración.")).toBeInTheDocument();
    sinInventados();
    const capas = screen.getByRole("region", { name: "Capas territoriales del sistema" });
    expect(within(capas).getAllByText("0")).toHaveLength(4);
    // Without daily progress from the API the counters say so; "Para corte" is not passed off as "pending today".
    expect(screen.getAllByText("Sin dato").length).toBeGreaterThanOrEqual(3);
  });

  it("shows exactly the API values", async () => {
    auth.user = { id: 1, login: "ana", name: "Ana Rojas", roles: ["Operador"] };
    layers.getDashboardSummary.mockResolvedValue({
      data: {
        totales: { manzanas: 12, lotes: 340, codigosFijos: 25, vias: 7, totalEntidades: 384, operadoresActivos: 2 },
        progresoDiario: { completados: 4, pendientes: 6, observados: 1 },
        estados: [{ valor: 1, label: "Normal", cantidad: 20, color: "#000" }, { valor: 3, label: "Cortado", cantidad: 5, color: "#000" }],
      },
    });
    renderPage();
    const capas = await screen.findByRole("region", { name: "Capas territoriales del sistema" });
    expect(await within(capas).findByText("12")).toBeInTheDocument();
    expect(within(capas).getByText("340")).toBeInTheDocument();
    expect(within(capas).getByText("7")).toBeInTheDocument();
    expect(screen.getByText("Hola, Ana · Resumen del padrón catastral y órdenes de servicio")).toBeInTheDocument();
    expect(screen.getByText("25 suministros")).toBeInTheDocument();
    expect(screen.getByText("Operadores activos:").nextSibling).toHaveTextContent("2");
    expect(screen.getByText("Pendientes hoy:").nextSibling).toHaveTextContent("6");
    expect(screen.getByText("Completadas hoy:").nextSibling).toHaveTextContent("4");
    sinInventados();
  });
});
