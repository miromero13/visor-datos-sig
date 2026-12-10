import { act, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { MemoryRouter } from "react-router-dom";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { SalaDeSituacion } from "./SalaDeSituacion";
import { engine, resetEngine } from "@/test/maplibreMock";
import { resetSignalr, signalr } from "@/test/signalrMock";
import { alertaCoreMock } from "@/test/alertaCoreMock";
import { cacheEnMemoria } from "@/Infrastructure/Storage/grafoCache";
import type { AlertaCoreModule } from "@/Infrastructure/Engine/motorEscenarios";

vi.mock("maplibre-gl", async () => (await import("@/test/maplibreMock")).maplibreMock);
vi.mock("@microsoft/signalr", async () => (await import("@/test/signalrMock")).signalrMock);
vi.stubGlobal("ResizeObserver", class { observe = vi.fn(); disconnect = vi.fn(); });

/** Rain section of the Sala (T34, E9.4): prioritized drainage and preventive crew orders. Fixtures are test data only. */

const json = (status: number, body: unknown) => new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });
const alerta = (nivel: string, alertaActiva: boolean, mensaje: string) => ({
  nivel, alertaActiva, aplicaA: "AguaDrenaje", mensaje, lluviaObservadaMm: 8, precipitacionMm: 52, precipitacionMaxHorariaMm: 14, umbralMm: 45,
  fuenteUmbral: "Registro histórico 2015–2025", fuente: "Open-Meteo (https://open-meteo.com)", fechaPronostico: "2026-12-09T14:00:00Z",
  vigenteDesde: "2026-12-09T14:00:00Z", vigenteHasta: "2026-12-10T14:00:00Z", desactualizado: false, atribucion: "Open-Meteo (CC BY 4.0)",
});
const canal = { origen: "RedDrenaje", idElemento: "17", tipo: "canal", nombre: "Canal Isuto", lat: -17.79, lon: -63.17, idTramoCercano: 1234, susceptibilidadIndice: 0.82, susceptibilidadClase: "Muy alta", distanciaM: 35.2, prioridadSugerida: "Alta" };
const sumidero = { origen: "Incidente", idElemento: "s1", tipo: "Sumidero tapado", nombre: "Sumidero tapado (AC-SUMI1-00001)", lat: -17.78, lon: -63.18, idTramoCercano: 99, susceptibilidadIndice: 0.61, susceptibilidadClase: "Alta", distanciaM: 80, prioridadSugerida: "Media" };
const activa = { alertaActiva: true, mensaje: "Alerta Naranja activa: 2 elementos priorizados cerca de tramos de alta susceptibilidad.", alerta: alerta("Naranja", true, "Alerta Naranja por lluvia para zonas anegables (Agua y drenaje)."), items: [canal, sumidero] };
const inactiva = { alertaActiva: false, mensaje: "Sin umbral calibrado: configurá los umbrales con fuente antes de activar alertas.", alerta: alerta("SinUmbralCalibrado", false, "Sin umbral calibrado: los umbrales de lluvia todavía no fueron calibrados con eventos históricos."), items: [] };

let prioridades: { status: number; body: unknown } = { status: 200, body: { data: activa } };
let postStatus = 201;
let postDetail = "";
const fetchMock = vi.fn(async (input: string, init?: RequestInit) => {
  const url = String(input);
  const method = init?.method ?? "GET";
  // S30 C5, C6, C7 (T58): history, timeline and crews on shift; empty unless a test sets them.
  if (url.startsWith("/api/sala/eventos")) return json(200, { data: { items: [] }, meta: {} });
  if (url === "/api/cuadrillas/en-turno") return json(200, { data: { items: [] }, meta: {} });
  if (url.startsWith("/api/sala/linea-tiempo")) return json(200, { data: { desde: "2026-12-09T08:00:00Z", hasta: "2026-12-09T14:00:00Z", cubetas: [], incidentes: [], restricciones: [], lluviaObservada: [] } });
  if (url === "/api/public/tipos-incidente") return json(200, { data: { categorias: [], avisoSeguridad: { texto: "", numerosEmergencia: [], numerosVerificados: false } } });
  if (url.startsWith("/api/incidentes?")) return json(200, { data: { items: [], total: 0, page: 1, pageSize: 50, restriccionesSinRemapear: 0 } });
  if (url.startsWith("/api/restricciones/vigentes")) return json(200, { data: { restricciones: [] } });
  if (url === "/api/restricciones/sin-remapear") return json(200, { data: { restricciones: [] } });
  if (url.startsWith("/api/cuadrillas/ordenes?")) return json(200, { data: { items: [], total: 0, page: 1, pageSize: 200 } });
  if (url === "/api/cuadrillas/cuentas") return json(200, { data: { items: [{ idCuenta: "c-ana", nombre: "Ana Cuadrilla", ordenesAbiertas: 1 }, { idCuenta: "c-beto", nombre: "Beto Cuadrilla", ordenesAbiertas: 0 }] } });
  if (url === "/api/clima/alerta/prioridades") return json(prioridades.status, prioridades.body);
  if (method === "POST" && url === "/api/clima/alerta/ordenes-preventivas") return postStatus >= 400 ? json(postStatus, { detail: postDetail }) : json(201, { data: { id: "o-prev" } });
  return json(404, {});
});
const posts = () => fetchMock.mock.calls.filter(([, init]) => init?.method === "POST").map(([url, init]) => [String(url), JSON.parse(String(init!.body))]);
const llamadas = (url: string) => fetchMock.mock.calls.filter(([u]) => String(u) === url).length;
const cuenta = (roles: string[]) => ({ id: "c1", email: "luis@example.com", nombre: "Luis", roles, estado: "Activa", vinculadaLocal: true });

async function abrirLluvia(roles = ["Validador"]) {
  render(<MemoryRouter><SalaDeSituacion cuenta={cuenta(roles)} dependenciasMotor={{ cargarMotor: async () => alertaCoreMock as unknown as AlertaCoreModule, cache: cacheEnMemoria() }} /></MemoryRouter>);
  await waitFor(() => expect(engine.maps).toHaveLength(1));
  const map = engine.maps[0];
  await act(async () => { map.emit("style.load"); map.emit("load"); });
  // D3 (T58): the prioritized list opens from the forecast popover of the rain island (the former «Lluvia» tab).
  fireEvent.click(await screen.findByRole("button", { name: "Ver pronóstico" }));
  fireEvent.click(await screen.findByRole("button", { name: "Ver la lista priorizada" }));
  return map;
}

beforeEach(() => {
  resetEngine();
  resetSignalr();
  fetchMock.mockClear();
  prioridades = { status: 200, body: { data: activa } };
  postStatus = 201;
  postDetail = "";
  vi.stubGlobal("fetch", fetchMock);
});

describe("Sala de situación: lluvia (T34)", () => {
  it("lists the prioritized drainage with susceptibility, distance and suggested priority, and centers the map on one", async () => {
    const map = await abrirLluvia();
    expect(screen.queryByRole("link", { name: "Administración" })).not.toBeInTheDocument();
    expect(await screen.findByText("Alerta Naranja activa: 2 elementos priorizados cerca de tramos de alta susceptibilidad.")).toBeInTheDocument();
    expect(screen.getByText("Alerta naranja")).toBeInTheDocument();
    const lista = screen.getByRole("list", { name: "Elementos priorizados" });
    const items = within(lista).getAllByRole("listitem");
    expect(items).toHaveLength(2);
    expect(within(items[0]).getByText("Canal Isuto")).toBeInTheDocument();
    expect(within(items[0]).getByText("canal · red de drenaje")).toBeInTheDocument();
    expect(within(items[0]).getByText("Susceptibilidad Muy alta (0,82) · a 35 m del tramo 1234")).toBeInTheDocument();
    expect(within(items[0]).getByText("Prioridad sugerida: Alta")).toBeInTheDocument();
    expect(within(items[1]).getByText("Sumidero tapado · incidente abierto")).toBeInTheDocument();
    fireEvent.click(within(items[0]).getByRole("button", { name: "Ver en el mapa" }));
    expect(map.easeTo).toHaveBeenCalledWith({ center: [-63.17, -17.79], zoom: 17 });
  });

  it("creates a preventive order for an element with crew, suggested priority and instructions", async () => {
    await abrirLluvia(["Administrador"]);
    expect(screen.getByRole("link", { name: "Administración" })).toHaveAttribute("href", "/panel/admin");
    const lista = await screen.findByRole("list", { name: "Elementos priorizados" });
    fireEvent.click(within(lista).getAllByRole("button", { name: "Orden preventiva" })[1]);
    const form = await screen.findByRole("form", { name: "Orden preventiva para Sumidero tapado (AC-SUMI1-00001)" });
    const crew = within(form).getByLabelText("Cuadrilla");
    await waitFor(() => expect(within(crew).getAllByRole("option")).toHaveLength(3));
    expect(within(form).getByLabelText("Prioridad")).toHaveValue("Media");
    fireEvent.change(crew, { target: { value: "c-beto" } });
    fireEvent.change(within(form).getByLabelText(/Indicaciones/), { target: { value: "  Limpiar rejilla  " } });
    fireEvent.click(within(form).getByRole("button", { name: "Crear orden preventiva" }));
    await waitFor(() => expect(posts()).toEqual([["/api/clima/alerta/ordenes-preventivas", { idCuenta: "c-beto", prioridad: "Media", idElemento: "s1", tipoElemento: "Sumidero tapado", nombreElemento: "Sumidero tapado (AC-SUMI1-00001)", indicaciones: "Limpiar rejilla" }]]));
    expect(await screen.findByText("Orden preventiva creada para Beto Cuadrilla (Sumidero tapado (AC-SUMI1-00001)).")).toBeInTheDocument();
  });

  it("shows the API refusal as returned", async () => {
    postStatus = 409;
    postDetail = "No hay una alerta de lluvia activa para crear órdenes preventivas.";
    await abrirLluvia();
    const lista = await screen.findByRole("list", { name: "Elementos priorizados" });
    fireEvent.click(within(lista).getAllByRole("button", { name: "Orden preventiva" })[0]);
    const form = await screen.findByRole("form", { name: "Orden preventiva para Canal Isuto" });
    const crew = within(form).getByLabelText("Cuadrilla");
    await waitFor(() => expect(within(crew).getAllByRole("option")).toHaveLength(3));
    fireEvent.change(crew, { target: { value: "c-ana" } });
    fireEvent.click(within(form).getByRole("button", { name: "Crear orden preventiva" }));
    expect(await within(form).findByRole("alert")).toHaveTextContent("No hay una alerta de lluvia activa para crear órdenes preventivas.");
  });

  it("without an active alert shows the API message and no list", async () => {
    prioridades = { status: 200, body: { data: inactiva } };
    await abrirLluvia();
    expect(await screen.findByText("Sin umbral calibrado: configurá los umbrales con fuente antes de activar alertas.")).toBeInTheDocument();
    expect(screen.getByText("Sin umbral calibrado")).toBeInTheDocument();
    expect(screen.queryByRole("list", { name: "Elementos priorizados" })).not.toBeInTheDocument();
  });

  it("shows a load error as the API gives it and reloads on the hub rain event", async () => {
    prioridades = { status: 503, body: { detail: "El servicio de alerta de lluvia no está disponible. Volvé a intentar en unos minutos." } };
    await abrirLluvia();
    expect(await screen.findByRole("alert")).toHaveTextContent("El servicio de alerta de lluvia no está disponible. Volvé a intentar en unos minutos.");
    prioridades = { status: 200, body: { data: activa } };
    const antes = llamadas("/api/clima/alerta/prioridades");
    act(() => signalr.connections[0].emit("AlertaLluviaActualizada", alerta("Naranja", true, "Alerta Naranja por lluvia para zonas anegables (Agua y drenaje).")));
    expect(await screen.findByText("Alerta de lluvia: Alerta Naranja por lluvia para zonas anegables (Agua y drenaje).")).toBeInTheDocument();
    await waitFor(() => expect(llamadas("/api/clima/alerta/prioridades")).toBeGreaterThan(antes));
    expect(await screen.findByRole("list", { name: "Elementos priorizados" })).toBeInTheDocument();
  });

  it("a crew account sees no rain tab and never asks for the priorities", async () => {
    render(<MemoryRouter><SalaDeSituacion cuenta={cuenta(["Cuadrilla"])} dependenciasMotor={{ cargarMotor: async () => alertaCoreMock as unknown as AlertaCoreModule, cache: cacheEnMemoria() }} /></MemoryRouter>);
    await waitFor(() => expect(engine.maps).toHaveLength(1));
    await screen.findByText(/No hay reportes pendientes/);
    expect(screen.queryByRole("tab", { name: "Lluvia" })).not.toBeInTheDocument();
    fireEvent.click(await screen.findByRole("button", { name: "Ver pronóstico" }));
    expect(screen.queryByRole("button", { name: "Ver la lista priorizada" })).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Revisar órdenes preventivas" })).not.toBeInTheDocument();
    expect(llamadas("/api/clima/alerta/prioridades")).toBe(0);
    expect(screen.queryByRole("link", { name: "Administración" })).not.toBeInTheDocument();
  });
});
