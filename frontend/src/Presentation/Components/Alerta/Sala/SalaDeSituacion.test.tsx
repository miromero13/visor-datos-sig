import { act, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { MemoryRouter } from "react-router-dom";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { SalaDeSituacion } from "./SalaDeSituacion";
import { engine, resetEngine } from "@/test/maplibreMock";
import { resetSignalr, signalr } from "@/test/signalrMock";

vi.mock("maplibre-gl", async () => (await import("@/test/maplibreMock")).maplibreMock);
vi.mock("@microsoft/signalr", async () => (await import("@/test/signalrMock")).signalrMock);
vi.stubGlobal("ResizeObserver", class { observe = vi.fn(); disconnect = vi.fn(); });

const json = (status: number, body: unknown) => new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });
const tipo = (idTipo: number, nombre: string, restriccionRuteo: string, vigenciaPorDefectoHoras: number, vigenciaHastaResolver = false) =>
  ({ idTipo, codigo: nombre.toLowerCase(), nombre, restriccionRuteo, vigenciaPorDefectoHoras, vigenciaHastaResolver, muestraAvisoSeguridad: false });
const catalogo = {
  categorias: [
    { categoria: "AguaDrenaje", nombre: "Agua y drenaje", tipos: [tipo(3, "Calle anegada", "Bloqueo", 12)] },
    { categoria: "TransitoVias", nombre: "Tránsito y vías", tipos: [tipo(4, "Calle bloqueada", "Bloqueo", 24, true), tipo(7, "Bache", "Ninguna", 720)] },
  ],
  avisoSeguridad: { texto: "", numerosEmergencia: [], numerosVerificados: false },
};
const incidente = (id: string, codigo: string, estado: string, extra: Record<string, unknown> = {}) => ({
  id, codigoSeguimiento: codigo, idTipo: 3, tipo: "Calle anegada", categoria: "AguaDrenaje", restriccionRuteo: "Bloqueo", estado, lat: -17.78, lon: -63.18,
  descripcion: "Agua hasta la rodilla", origen: "Ciudadano", tieneFoto: false, fotoUrl: null, fechaReporte: "2026-12-09T14:05:00Z", fechaValidacion: null,
  vigenteHasta: null, derivadoA: null, fechaDerivacion: null, ultimaEvidenciaEn: null, idIncidenteFusion: null, fechaCierre: null, ...extra,
});
const p1 = incidente("p1", "AC-PEND1-00001", "Pendiente", { tieneFoto: true, fotoUrl: "/api/incidentes/p1/foto" });
const v1 = incidente("v1", "AC-VALI1-00001", "Validado", { vigenteHasta: "2026-12-10T02:00:00Z" });
const sugerencia = { id: "p0", codigoSeguimiento: "AC-PREV0-00001", distanciaM: 35.2, fechaReporte: "2026-12-09T13:50:00Z" };

let bandeja: unknown[] = [];
let restriccionesStatus = 200;
let entidades: { status: number; items: unknown[] } = { status: 200, items: [] };
let accionStatus = 200;
const fetchMock = vi.fn(async (input: string, init?: RequestInit) => {
  const url = String(input);
  const method = init?.method ?? "GET";
  if (url === "/api/public/tipos-incidente") return json(200, { data: catalogo });
  if (url.startsWith("/api/incidentes?") && url.includes("pageSize=200")) return json(200, { data: { items: [p1, v1], total: 2, page: 1, pageSize: 200, restriccionesSinRemapear: 1 } });
  if (url.startsWith("/api/incidentes?")) return json(200, { data: { items: bandeja, total: bandeja.length, page: 1, pageSize: 50, restriccionesSinRemapear: 1 } });
  if (url === "/api/restricciones/vigentes") return restriccionesStatus === 200 ? json(200, { data: { restricciones: [{ idTramo: 1, tipo: "Bloqueo", factor: null }, { idTramo: 2, tipo: "Penalizacion", factor: 1500 }] } }) : json(restriccionesStatus, { detail: "sin grafo" });
  if (url === "/api/restricciones/sin-remapear") return restriccionesStatus === 200 ? json(200, { data: { idInstantanea: 2, restricciones: [{ idRestriccion: 9, idTramo: 550001, idInstantanea: 1, tipo: "Bloqueo", factor: null, desde: "", hasta: null, incidente: v1 }] } }) : json(restriccionesStatus, {});
  if (url === "/api/incidentes/p1") return json(200, { data: { incidente: p1, tramosSugeridos: [120001], sugerenciaFusion: sugerencia, restricciones: [] } });
  if (url === "/api/incidentes/v1") return json(200, { data: { incidente: v1, tramosSugeridos: [], sugerenciaFusion: null, restricciones: [{ idRestriccion: 4, idTramo: 1, idInstantanea: 2, tipo: "Bloqueo", factor: null, desde: "", hasta: "2026-12-10T02:00:00Z", activa: true }] } });
  if (url === "/api/incidentes/p1/foto") return new Response(new Blob(["jpeg"], { type: "image/jpeg" }), { status: 200 });
  if (url === "/api/admin/entidades") return entidades.status === 200 ? json(200, { data: { items: entidades.items } }) : json(entidades.status, {});
  if (method === "POST" && url.startsWith("/api/incidentes/")) {
    return accionStatus === 200 ? json(200, { data: { incidente: p1, restricciones: [] } }) : json(accionStatus, { detail: "El incidente cambió mientras lo revisabas. Actualizá la bandeja y volvé a intentar." });
  }
  return json(404, {});
});
const posts = () => fetchMock.mock.calls.filter(([, init]) => init?.method === "POST").map(([url, init]) => [String(url), JSON.parse(String(init!.body))]);
const bandejaCalls = () => fetchMock.mock.calls.filter(([url]) => String(url).startsWith("/api/incidentes?") && !String(url).includes("pageSize=200")).length;

const cuenta = (roles: string[]) => ({ id: "c1", email: "luis@example.com", nombre: "Luis", roles, estado: "Activa", vinculadaLocal: true });

async function abrirSala(roles = ["Ciudadano", "Validador"]) {
  render(<MemoryRouter><SalaDeSituacion cuenta={cuenta(roles)}><p>Caja de la cuenta</p></SalaDeSituacion></MemoryRouter>);
  await waitFor(() => expect(engine.maps).toHaveLength(1));
  const map = engine.maps[0];
  await act(async () => { map.emit("style.load"); map.emit("load"); });
  await waitFor(() => expect(signalr.connections).toHaveLength(1));
  return { map, hub: signalr.connections[0] };
}

async function abrirIncidente(codigo: string) {
  const lista = await screen.findByRole("list", { name: "Bandeja de incidentes" });
  fireEvent.click(await within(lista).findByRole("button", { name: new RegExp(codigo) }));
  return screen.findByRole("article", { name: `Incidente ${codigo}` });
}

beforeEach(() => {
  resetEngine();
  resetSignalr();
  fetchMock.mockClear();
  bandeja = [p1];
  restriccionesStatus = 200;
  entidades = { status: 200, items: [] };
  accionStatus = 200;
  vi.stubGlobal("fetch", fetchMock);
  vi.stubGlobal("URL", Object.assign(URL, { createObjectURL: vi.fn(() => "blob:foto-p1"), revokeObjectURL: vi.fn() }));
});
afterEach(() => vi.unstubAllEnvs());

describe("Sala de situación (PT-21)", () => {
  it("shows the live inbox, the map of pending and active incidents, and the restrictions to review", async () => {
    const { map } = await abrirSala();
    expect(screen.getByRole("heading", { level: 1, name: "Sala de situación" })).toBeInTheDocument();
    const lista = await screen.findByRole("list", { name: "Bandeja de incidentes" });
    await waitFor(() => expect(within(lista).getAllByRole("listitem")).toHaveLength(1));
    expect(within(lista).getByText("AC-PEND1-00001")).toBeInTheDocument();
    expect(fetchMock.mock.calls.map(([url]) => String(url))).toContain("/api/incidentes?estado=Pendiente&page=1&pageSize=50");
    expect(signalr.urls[0]).toEqual({ url: "/hubs/operacion", options: { withCredentials: true } });
    expect(await screen.findByText("En vivo")).toBeInTheDocument();
    await waitFor(() => expect(map.getSource("sala-incidentes")?.data.features).toHaveLength(2));
    expect(map.getSource("sala-incidentes").data.features.map((f: { properties: { id: string; restringe: boolean } }) => [f.properties.id, f.properties.restringe])).toEqual([["p1", false], ["v1", true]]);
    expect(await screen.findByText(/Tramos con restricción vigente: 2 \(Bloqueo 1 · Penalización 1\)/)).toBeInTheDocument();
    const alerta = screen.getByRole("alert");
    expect(alerta).toHaveTextContent("1 restricción no se pudo re-mapear a la red vial nueva. El ruteo no las aplica.");
    expect(within(alerta).getByText("550001")).toBeInTheDocument();
    fireEvent.click(within(alerta).getByRole("button", { name: "Abrir AC-VALI1-00001" }));
    expect(await screen.findByRole("article", { name: "Incidente AC-VALI1-00001" })).toBeInTheDocument();
    expect(screen.getByText("Caja de la cuenta")).toBeInTheDocument();
  });

  it("adds a report pushed by the hub at once and announces it", async () => {
    const { map, hub } = await abrirSala();
    await screen.findByText("AC-PEND1-00001");
    const nuevo = incidente("n1", "AC-NUEVO-00001", "Pendiente");
    act(() => hub.emit("IncidenteReportado", { incidente: nuevo, sugerenciaFusion: null }));
    const lista = screen.getByRole("list", { name: "Bandeja de incidentes" });
    expect(within(lista).getAllByRole("listitem")[0]).toHaveTextContent("AC-NUEVO-00001");
    expect(within(lista).getAllByRole("listitem")[0]).toHaveTextContent("Nuevo");
    expect(screen.getByText("Nuevo reporte: Calle anegada (AC-NUEVO-00001).")).toBeInTheDocument();
    await waitFor(() => expect(map.getSource("sala-incidentes").data.features.map((f: { id: string }) => f.id)).toContain("n1"));
  });

  it("reloads the lists after a state change pushed by the hub", async () => {
    const { hub } = await abrirSala();
    await screen.findByText("AC-PEND1-00001");
    const antes = bandejaCalls();
    act(() => hub.emit("IncidenteEstadoCambiado", { id: "p1", estadoAnterior: "Pendiente", estado: "Rechazado" }));
    await waitFor(() => expect(bandejaCalls()).toBe(antes + 1));
  });

  it("validates with the photo, the suggested segment and an adjusted duration", async () => {
    await abrirSala();
    const detalle = await abrirIncidente("AC-PEND1-00001");
    expect(await within(detalle).findByRole("img", { name: "Foto del reporte AC-PEND1-00001" })).toHaveAttribute("src", "blob:foto-p1");
    expect(within(detalle).getByText("Agua hasta la rodilla")).toBeInTheDocument();
    const form = within(detalle).getByRole("form", { name: "Validar" });
    expect(within(form).getByRole("radio", { name: "La del tipo (12 h)" })).toBeChecked();
    expect(within(form).queryByRole("radio", { name: "Hasta que se resuelva" })).not.toBeInTheDocument();
    expect(within(form).getByRole("checkbox", { name: "Tramo 120001" })).toBeChecked();
    fireEvent.click(within(form).getByRole("radio", { name: "Otra duración" }));
    fireEvent.change(within(form).getByLabelText("Horas"), { target: { value: "6" } });
    const antes = bandejaCalls();
    fireEvent.click(within(form).getByRole("button", { name: "Validar y publicar" }));
    expect(await screen.findByText("Incidente AC-PEND1-00001 validado y publicado.")).toBeInTheDocument();
    expect(posts()).toEqual([["/api/incidentes/p1/validar", { vigenciaHoras: 6, tramos: [120001] }]]);
    await waitFor(() => expect(bandejaCalls()).toBeGreaterThan(antes));
  });

  it("sends the corrected type without segments and offers 'hasta resolver' only where the type allows it", async () => {
    await abrirSala();
    const detalle = await abrirIncidente("AC-PEND1-00001");
    const form = within(detalle).getByRole("form", { name: "Validar" });
    fireEvent.change(within(form).getByRole("combobox", { name: "Tipo de incidente" }), { target: { value: "4" } });
    fireEvent.click(within(form).getByRole("radio", { name: "Hasta que se resuelva" }));
    expect(within(form).queryByRole("checkbox", { name: "Tramo 120001" })).not.toBeInTheDocument();
    fireEvent.click(within(form).getByRole("button", { name: "Validar y publicar" }));
    await waitFor(() => expect(posts()).toEqual([["/api/incidentes/p1/validar", { idTipo: 4, hastaResolver: true }]]));
  });

  it("validates with the type default and shows the API message on 409", async () => {
    accionStatus = 409;
    await abrirSala();
    const detalle = await abrirIncidente("AC-PEND1-00001");
    const form = within(detalle).getByRole("form", { name: "Validar" });
    fireEvent.change(within(form).getByRole("combobox", { name: "Tipo de incidente" }), { target: { value: "7" } });
    expect(within(form).getByText("Este tipo no crea restricciones de ruteo.")).toBeInTheDocument();
    fireEvent.click(within(form).getByRole("button", { name: "Validar y publicar" }));
    expect(await within(form).findByRole("alert")).toHaveTextContent("El incidente cambió mientras lo revisabas. Actualizá la bandeja y volvé a intentar.");
    expect(posts()).toEqual([["/api/incidentes/p1/validar", { idTipo: 7 }]]);
  });

  it("merges with the suggested report and rejects with a reason", async () => {
    await abrirSala();
    const detalle = await abrirIncidente("AC-PEND1-00001");
    expect(within(detalle).getByText(/a 35 m/)).toBeInTheDocument();
    fireEvent.click(within(detalle).getByRole("button", { name: "Fusionar con AC-PREV0-00001" }));
    await screen.findByText("Incidente AC-PEND1-00001 fusionado con AC-PREV0-00001.");
    fireEvent.change(within(detalle).getByLabelText(/Motivo/), { target: { value: "Fuera del área" } });
    fireEvent.click(within(detalle).getByRole("button", { name: "Rechazar reporte" }));
    await screen.findByText("Incidente AC-PEND1-00001 rechazado.");
    expect(posts()).toEqual([["/api/incidentes/p1/fusionar", { idIncidenteDestino: "p0" }], ["/api/incidentes/p1/rechazar", { motivo: "Fuera del área" }]]);
  });

  it("tells a validator that only an administrator can list the entities to derive", async () => {
    entidades = { status: 403, items: [] };
    bandeja = [v1];
    await abrirSala();
    const detalle = await abrirIncidente("AC-VALI1-00001");
    expect(await within(detalle).findByText("Solo una persona administradora puede ver el catálogo de entidades por ahora. Pedile que derive este incidente.")).toBeInTheDocument();
    expect(within(detalle).getByText(/Bloqueo · tramo/)).toHaveTextContent("Bloqueo · tramo 1 · hasta 09/12/2026 22:00");
  });

  it("lets an administrator derive to an active entity", async () => {
    entidades = { status: 200, items: [{ idEntidad: 2, nombre: "Entidad de prueba", canalOficialUrl: null, canalOficialTexto: null, verificado: false, activa: true }, { idEntidad: 3, nombre: "Inactiva", verificado: true, activa: false }] };
    bandeja = [v1];
    await abrirSala(["Administrador"]);
    const detalle = await abrirIncidente("AC-VALI1-00001");
    const form = await within(detalle).findByRole("form", { name: "Derivar" });
    const select = within(form).getByRole("combobox", { name: "Entidad responsable" });
    expect(within(select).getAllByRole("option").map((o) => o.textContent)).toEqual(["Elegí una entidad", "Entidad de prueba (sin verificar)"]);
    fireEvent.change(select, { target: { value: "2" } });
    fireEvent.click(within(form).getByRole("button", { name: "Derivar" }));
    await waitFor(() => expect(posts()).toEqual([["/api/incidentes/v1/derivar", { idEntidad: 2 }]]));
  });

  it("lets a crew member resolve but not review", async () => {
    bandeja = [p1, v1];
    await abrirSala(["Cuadrilla"]);
    const pendiente = await abrirIncidente("AC-PEND1-00001");
    expect(within(pendiente).queryByRole("form", { name: "Validar" })).not.toBeInTheDocument();
    expect(within(pendiente).getByText("Validar, fusionar y rechazar son tareas de las personas validadoras.")).toBeInTheDocument();
    const validado = await abrirIncidente("AC-VALI1-00001");
    expect(within(validado).queryByRole("form", { name: "Derivar" })).not.toBeInTheDocument();
    fireEvent.click(within(validado).getByRole("button", { name: "Marcar como resuelto" }));
    await waitFor(() => expect(posts()).toEqual([["/api/incidentes/v1/resolver", {}]]));
  });

  it("selects an incident by clicking it on the map", async () => {
    const { map } = await abrirSala();
    await waitFor(() => expect(map.getSource("sala-incidentes")?.data.features).toHaveLength(2));
    map.hits = [{ properties: { id: "v1" } }];
    act(() => map.emit("click", { lngLat: { lat: -17.78, lng: -63.18 }, point: { x: 10, y: 10 } }));
    expect(await screen.findByRole("article", { name: "Incidente AC-VALI1-00001" })).toBeInTheDocument();
  });

  it("says honestly when there is nothing pending and no road graph loaded", async () => {
    bandeja = [];
    restriccionesStatus = 503;
    await abrirSala();
    expect(await screen.findByText("No hay reportes pendientes. Cuando llegue uno aparece acá en el momento.")).toBeInTheDocument();
    expect(await screen.findByText("El ruteo todavía no tiene un grafo vial cargado: no hay restricciones que revisar.")).toBeInTheDocument();
  });
});
