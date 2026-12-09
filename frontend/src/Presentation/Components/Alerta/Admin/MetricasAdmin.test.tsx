import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { MetricasAdmin } from "./MetricasAdmin";

/** «Métricas» of the administration (`GET /api/admin/metricas`, T35, D37, D41). Fixtures are test data only. */

const json = (status: number, body: unknown) => new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });
const sinMedida = { muestras: 0, p50: null, p90: null };
const estados = (valores: Partial<Record<string, number>> = {}) =>
  Object.fromEntries(["Pendiente", "Validado", "Derivado", "Resuelto", "Expirado", "Rechazado", "Fusionado"].map((e) => [e, valores[e] ?? 0]));
const tipo = (idTipo: number, nombre: string, categoria: string, cantidad: number, vigencia: number, medidas: Partial<Record<string, unknown>> = {}) => ({
  idTipo, codigo: nombre, nombre, categoria, cantidad, vigenciaPorDefectoHoras: vigencia,
  horasHastaValidar: sinMedida, horasHastaDerivar: sinMedida, horasHastaResolver: sinMedida, ...medidas,
});
const categorias = (c: number[]) => [
  { categoria: "AguaDrenaje", nombre: "Agua y drenaje", cantidad: c[0] },
  { categoria: "TransitoVias", nombre: "Tránsito y vías", cantidad: c[1] },
  { categoria: "ServiciosLimpieza", nombre: "Servicios y limpieza", cantidad: c[2] },
  { categoria: "Riesgo", nombre: "Riesgo", cantidad: c[3] },
];
const metricas = {
  periodo: { desde: "2026-11-09T12:00:00Z", hasta: "2026-12-09T12:00:00Z" },
  incidentes: {
    total: 5,
    porEstado: estados({ Pendiente: 1, Derivado: 1, Resuelto: 2, Expirado: 1 }),
    porCategoria: categorias([4, 1, 0, 0]),
    porTipo: [
      tipo(2, "Sumidero tapado", "AguaDrenaje", 4, 168, {
        horasHastaValidar: { muestras: 4, p50: 1.5, p90: 3.4 },
        horasHastaDerivar: { muestras: 1, p50: 5, p90: 5 },
        horasHastaResolver: { muestras: 2, p50: 15, p90: 19 },
      }),
      tipo(6, "Bache", "TransitoVias", 1, 720),
    ],
  },
  rutas: { total: 9, items: [{ canal: "App", motor: "grafo", resultado: "Ruta", cantidad: 7 }, { canal: "Web", motor: "osrm", resultado: "SinRuta", cantidad: 2 }] },
  ordenesCuadrilla: { total: 6, porEstado: { Asignada: 3, Observada: 0, Completada: 3, Cancelada: 0 }, porTipo: { Correctiva: 5, Preventiva: 1 } },
};
const vacias = {
  periodo: metricas.periodo,
  incidentes: { total: 0, porEstado: estados(), porCategoria: categorias([0, 0, 0, 0]), porTipo: [tipo(2, "Sumidero tapado", "AguaDrenaje", 0, 168)] },
  rutas: { total: 0, items: [] },
  ordenesCuadrilla: { total: 0, porEstado: { Asignada: 0, Observada: 0, Completada: 0, Cancelada: 0 }, porTipo: { Correctiva: 0, Preventiva: 0 } },
};

let respuesta: { status: number; body: unknown };
const fetchMock = vi.fn(async () => json(respuesta.status, respuesta.body));
const urls = () => fetchMock.mock.calls.map((call) => String((call as unknown[])[0]));

beforeEach(() => {
  vi.useFakeTimers({ toFake: ["Date"] });
  vi.setSystemTime(new Date("2026-12-09T12:00:00Z"));
  fetchMock.mockClear();
  respuesta = { status: 200, body: { data: metricas } };
  vi.stubGlobal("fetch", fetchMock);
});
afterEach(() => {
  vi.unstubAllGlobals();
  vi.useRealTimers();
});

describe("MetricasAdmin", () => {
  it("reads the last 30 days and shows counts and the observed times per type", async () => {
    render(<MetricasAdmin />);
    expect(await screen.findByText("Incidentes reportados en el período: 5")).toBeInTheDocument();
    expect(urls()).toEqual(["/api/admin/metricas?desde=2026-11-09T12%3A00%3A00.000Z&hasta=2026-12-09T12%3A00%3A00.000Z"]);
    expect(within(screen.getByRole("list", { name: "Incidentes por estado" })).getAllByRole("listitem").map((li) => li.textContent)).toEqual([
      "Pendiente: 1", "Validado: 0", "Derivado: 1", "Resuelto: 2", "Expirado: 1", "Rechazado: 0", "Fusionado: 0",
    ]);
    expect(within(screen.getByRole("list", { name: "Incidentes por categoría" })).getAllByRole("listitem").map((li) => li.textContent)).toEqual([
      "Agua y drenaje: 4", "Tránsito y vías: 1", "Servicios y limpieza: 0", "Riesgo: 0",
    ]);
    const tabla = screen.getByRole("table", { name: "Tiempo observado por tipo" });
    const fila = within(tabla).getByRole("row", { name: /Sumidero tapado/ });
    expect(within(fila).getAllByRole("cell").map((c) => c.textContent)).toEqual([
      "Sumidero tapado", "4", "168 h", "p50 1,5 h · p90 3,4 h (n = 4)", "p50 5 h · p90 5 h (n = 1)", "p50 15 h · p90 19 h (n = 2)",
    ]);
    const bache = within(tabla).getByRole("row", { name: /Bache/ });
    expect(within(bache).getAllByRole("cell").map((c) => c.textContent)).toEqual(["Bache", "1", "720 h", "Sin datos", "Sin datos", "Sin datos"]);
    expect(screen.getByText("Rutas pedidas en el período: 9")).toBeInTheDocument();
    expect(within(screen.getByRole("list", { name: "Rutas pedidas" })).getAllByRole("listitem").map((li) => li.textContent)).toEqual(["App · grafo · Ruta: 7", "Web · osrm · SinRuta: 2"]);
    expect(screen.getByText("Órdenes de cuadrilla asignadas en el período: 6")).toBeInTheDocument();
    expect(within(screen.getByRole("list", { name: "Órdenes por estado" })).getAllByRole("listitem").map((li) => li.textContent)).toEqual([
      "Asignada: 3", "Observada: 0", "Completada: 3", "Cancelada: 0",
    ]);
    expect(within(screen.getByRole("list", { name: "Órdenes por tipo" })).getAllByRole("listitem").map((li) => li.textContent)).toEqual(["Correctiva: 5", "Preventiva: 1"]);
  });

  it("changes the window", async () => {
    render(<MetricasAdmin />);
    await screen.findByText("Incidentes reportados en el período: 5");
    fireEvent.change(screen.getByLabelText("Período"), { target: { value: "7" } });
    await waitFor(() => expect(urls()).toHaveLength(2));
    expect(urls()[1]).toBe("/api/admin/metricas?desde=2026-12-02T12%3A00%3A00.000Z&hasta=2026-12-09T12%3A00%3A00.000Z");
  });

  it("says there is no data instead of inventing figures", async () => {
    respuesta = { status: 200, body: { data: vacias } };
    render(<MetricasAdmin />);
    expect(await screen.findByText("Incidentes reportados en el período: 0")).toBeInTheDocument();
    expect(screen.getByText("No se pidieron rutas en el período.")).toBeInTheDocument();
    const fila = within(screen.getByRole("table", { name: "Tiempo observado por tipo" })).getByRole("row", { name: /Sumidero tapado/ });
    expect(within(fila).getAllByRole("cell").map((c) => c.textContent)).toEqual(["Sumidero tapado", "0", "168 h", "Sin datos", "Sin datos", "Sin datos"]);
  });

  it("shows the API message when the metrics cannot be read", async () => {
    respuesta = { status: 503, body: { detail: "Las métricas no están disponibles. Volvé a intentar en unos minutos." } };
    render(<MetricasAdmin />);
    expect(await screen.findByRole("alert")).toHaveTextContent("Las métricas no están disponibles. Volvé a intentar en unos minutos.");
    expect(screen.queryByRole("table")).not.toBeInTheDocument();
  });
});
