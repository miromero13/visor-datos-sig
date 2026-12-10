import { act, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { MemoryRouter } from "react-router-dom";
import { afterEach, beforeAll, beforeEach, describe, expect, it, vi } from "vitest";
import { SalaDeSituacion, VISTA_CIUDAD_SALA } from "./SalaDeSituacion";
import { engine, resetEngine } from "@/test/maplibreMock";
import { resetSignalr, signalr } from "@/test/signalrMock";
import { alertaCoreMock, resetCore } from "@/test/alertaCoreMock";
import { cacheEnMemoria } from "@/Infrastructure/Storage/grafoCache";
import type { AlertaCoreModule } from "@/Infrastructure/Engine/motorEscenarios";

vi.mock("maplibre-gl", async () => (await import("@/test/maplibreMock")).maplibreMock);
vi.mock("@microsoft/signalr", async () => (await import("@/test/signalrMock")).signalrMock);
vi.stubGlobal("ResizeObserver", class { observe = vi.fn(); disconnect = vi.fn(); });

/**
 * T68 (S31 plan phase 16, D13, D15, P8, P9, P12): links moved to «Tu cuenta» and ⌘K, whole-city framing (Plan 3000),
 * skip link «Saltar a la bandeja», clicking a restricted segment opens «Validados», «Validar reporte actual» in ⌘K,
 * and auto-dismissing live announcements. Fixtures are test data only.
 */

beforeAll(() => {
  const proto = HTMLDialogElement.prototype as unknown as Record<string, unknown>;
  proto.showModal = function (this: HTMLDialogElement) { this.setAttribute("open", ""); };
  proto.close = function (this: HTMLDialogElement) { if (!this.hasAttribute("open")) return; this.removeAttribute("open"); this.dispatchEvent(new Event("close")); };
});

const json = (status: number, body: unknown) => new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });
const cuentaAdmin = { id: "c1", email: "admin@example.com", nombre: "Admin", roles: ["Administrador", "Validador"], estado: "Activa", vinculadaLocal: true };
const p1 = {
  id: "p1", codigoSeguimiento: "AC-P16A", idTipo: 3, tipo: "Canal desbordado", categoria: "AguaDrenaje", restriccionRuteo: "Bloqueo",
  estado: "Pendiente", lat: -17.78, lon: -63.18, descripcion: null, origen: "Ciudadano", tieneFoto: false, fotoUrl: null,
  fechaReporte: "2026-12-09T14:05:00Z", fechaValidacion: null, vigenteHasta: null, derivadoA: null, fechaDerivacion: null,
  ultimaEvidenciaEn: null, idIncidenteFusion: null, fechaCierre: null, calle: "Quinto Anillo", barrio: "Malvinas",
};
const v1 = { ...p1, id: "v1", codigoSeguimiento: "AC-V16A", estado: "Validado", fechaValidacion: "2026-12-09T14:10:00Z" };
const sugerido = { type: "Feature", id: 77, geometry: { type: "LineString", coordinates: [[-63.18, -17.78], [-63.178, -17.78]] }, properties: { idTramo: 77, nombre: "Quinto Anillo", barrio: "Malvinas", longitudM: 210 } };

let bandejaItems: unknown[] = [p1];
const fetchMock = vi.fn(async (input: string, init?: RequestInit) => {
  const url = String(input);
  if (url.startsWith("/api/sala/eventos")) return json(200, { data: { items: [] }, meta: {} });
  if (url === "/api/cuadrillas/en-turno") return json(200, { data: { items: [] }, meta: {} });
  if (url.startsWith("/api/sala/linea-tiempo")) return json(200, { data: { desde: "2026-12-09T08:00:00Z", hasta: "2026-12-09T14:00:00Z", cubetas: [], incidentes: [], restricciones: [], lluviaObservada: [] } });
  if (url === "/api/public/tipos-incidente") return json(200, { data: { categorias: [{ categoria: "AguaDrenaje", nombre: "Agua y drenaje", tipos: [{ idTipo: 3, codigo: "canal", nombre: "Canal desbordado", restriccionRuteo: "Bloqueo", vigenciaPorDefectoHoras: 12, vigenciaHastaResolver: false, muestraAvisoSeguridad: false }] }], avisoSeguridad: { texto: "", numerosEmergencia: [], numerosVerificados: false } } });
  if (url.startsWith("/api/incidentes?") && url.includes("pageSize=200")) return json(200, { data: { items: [...bandejaItems, v1], total: bandejaItems.length + 1, page: 1, pageSize: 200, restriccionesSinRemapear: 0 } });
  if (url.startsWith("/api/incidentes?")) return json(200, { data: { items: bandejaItems, total: bandejaItems.length, page: 1, pageSize: 50, restriccionesSinRemapear: 0 } });
  if (url === "/api/incidentes/duplicados") return json(200, { data: { items: [] }, meta: {} });
  if (url.startsWith("/api/restricciones/vigentes")) return json(200, { data: { restricciones: [{ idTramo: 77, tipo: "Bloqueo", factor: null, desde: "2026-12-09T14:00:00Z", hasta: null, geometria: sugerido.geometry }] } });
  if (url === "/api/restricciones/sin-remapear") return json(200, { data: { restricciones: [] } });
  if (url === "/api/incidentes/p1") return json(200, { data: { incidente: p1, tramosSugeridos: [77], tramosSugeridosGeometria: { type: "FeatureCollection", features: [sugerido] }, sugerenciaFusion: null, restricciones: [], tipoRestriccionSugerido: "Bloqueo", factorPenalizacion: null } });
  if (url === "/api/incidentes/v1") return json(200, { data: { incidente: v1, tramosSugeridos: [], tramosSugeridosGeometria: { type: "FeatureCollection", features: [] }, sugerenciaFusion: null, restricciones: [{ idRestriccion: 1, idTramo: 77, idInstantanea: 1, tipo: "Bloqueo", factor: null, desde: "", hasta: null, activa: true }], tipoRestriccionSugerido: "Bloqueo", factorPenalizacion: null } });
  if (init?.method === "POST" && url === "/api/incidentes/p1/validar") return json(200, { data: { incidente: v1, restricciones: [] } });
  return json(404, {});
});

async function abrirSala() {
  render(<MemoryRouter><SalaDeSituacion cuenta={cuentaAdmin} dependenciasMotor={{ cargarMotor: async () => alertaCoreMock as unknown as AlertaCoreModule, cache: cacheEnMemoria() }} /></MemoryRouter>);
  await waitFor(() => expect(engine.maps).toHaveLength(1));
  const map = engine.maps[0];
  await act(async () => { map.emit("style.load"); map.emit("load"); });
  await waitFor(() => expect(signalr.connections).toHaveLength(1));
  return { map, hub: signalr.connections[0] };
}

beforeEach(() => {
  resetEngine();
  resetSignalr();
  resetCore();
  fetchMock.mockClear();
  bandejaItems = [p1];
  vi.stubGlobal("fetch", fetchMock);
});

afterEach(() => {
  vi.useRealTimers();
  vi.unstubAllGlobals();
});

describe("Sala · pulido fase 16 (D13, D15, P12)", () => {
  it("frames the whole city including Plan 3000 (D15), provides «Saltar a la bandeja», and puts panel links inside «Tu cuenta» (D13)", async () => {
    const { map } = await abrirSala();
    expect(map.options.center).toEqual(VISTA_CIUDAD_SALA.center);
    expect(map.options.zoom).toBe(VISTA_CIUDAD_SALA.zoom);

    const skip = screen.getByRole("link", { name: "Saltar a la bandeja" });
    expect(skip).toHaveAttribute("href", "#bandeja-de-reportes");

    const cuentaMenu = screen.getByText("Tu cuenta").closest("details")!;
    const nav = within(cuentaMenu).getByRole("navigation", { name: "Otros paneles", hidden: true });
    expect(within(nav).getByRole("link", { name: "Mesa de escenarios", hidden: true })).toHaveAttribute("href", "/panel/escenarios");
    expect(within(nav).getByRole("link", { name: "Administración", hidden: true })).toHaveAttribute("href", "/panel/admin");
    expect(within(nav).getByRole("link", { name: "Mapa público", hidden: true })).toHaveAttribute("href", "/");
  });

  it("offers «Validar reporte actual» in the ⌘K palette and runs it", async () => {
    await abrirSala();
    const card = await screen.findByRole("article", { name: "Incidente AC-P16A" });
    await within(card).findByRole("checkbox", { name: "Quinto Anillo · Malvinas" });
    fireEvent.click(screen.getByRole("button", { name: /Buscar o ejecutar/ }));
    const opcion = await screen.findByRole("option", { name: /Validar reporte actual/ });
    fireEvent.click(opcion);
    expect(await screen.findByText(/AC-P16A validado/)).toBeInTheDocument();
  });

  it("opens the «Validados» tab when clicking a restricted segment without an active pending card", async () => {
    bandejaItems = [];
    const { map } = await abrirSala();
    await screen.findByText("Bandeja al día");
    map.hits = [{ layer: { id: "sala-restricciones-line" }, properties: { idTramo: 77 } }];
    act(() => { map.emit("click", { lngLat: { lat: -17.78, lng: -63.18 }, point: { x: 100, y: 100 } }); });
    expect(await screen.findByRole("tab", { name: /Validados/ })).toHaveAttribute("aria-selected", "true");
  });

  it("auto-dismisses live announcements after 6 s so they never stay stuck", async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true });
    const { hub } = await abrirSala();
    await screen.findByRole("article", { name: "Incidente AC-P16A" });
    act(() => {
      hub.emit("IncidenteReportado", { incidente: { ...p1, id: "n9", codigoSeguimiento: "AC-AUTO" }, sugerenciaFusion: null });
    });
    expect(screen.getByText(/Nuevo reporte:.*AC-AUTO/)).toBeInTheDocument();
    await act(async () => { vi.advanceTimersByTime(6100); });
    expect(screen.queryByText(/Nuevo reporte:.*AC-AUTO/)).not.toBeInTheDocument();
  });
});
