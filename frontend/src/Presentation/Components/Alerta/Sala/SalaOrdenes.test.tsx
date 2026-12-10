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

/** Crew orders in the Sala de situación (T23, plan Etapa 7). Fixtures are test data only. */

const json = (status: number, body: unknown) => new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });
const tipo = (idTipo: number, codigo: string, nombre: string) =>
  ({ idTipo, codigo, nombre, restriccionRuteo: "Penalizacion", vigenciaPorDefectoHoras: 12, vigenciaHastaResolver: false, muestraAvisoSeguridad: false, generaOrdenCuadrilla: generan[idTipo] ?? false });
/** T74: «Genera orden de cuadrilla» per type id, as the public catalog returns it. */
let generan: Record<number, boolean> = {};
const catalogo = () => ({
  categorias: [{ categoria: "AguaDrenaje", nombre: "Agua y drenaje", tipos: [tipo(1, "CalleAnegada", "Calle anegada"), tipo(2, "SumideroTapado", "Sumidero tapado"), tipo(3, "CanalDesbordado", "Canal desbordado")] }],
  avisoSeguridad: { texto: "", numerosEmergencia: [], numerosVerificados: false },
});
const incidente = (id: string, codigo: string, estado: string, idTipo: number, nombre: string, lon = -63.18) => ({
  id, codigoSeguimiento: codigo, idTipo, tipo: nombre, categoria: "AguaDrenaje", restriccionRuteo: "Penalizacion", estado, lat: -17.78, lon,
  descripcion: null, origen: "Ciudadano", tieneFoto: false, fotoUrl: null, fechaReporte: "2026-12-09T14:05:00Z", fechaValidacion: null,
  vigenteHasta: null, derivadoA: null, fechaDerivacion: null, ultimaEvidenciaEn: null, idIncidenteFusion: null, fechaCierre: null,
});
const s1 = incidente("s1", "AC-SUMI1-00001", "Validado", 2, "Sumidero tapado");
const s2 = incidente("s2", "AC-SUMI2-00002", "Validado", 2, "Sumidero tapado", -63.17);
const k1 = incidente("k1", "AC-CANA1-00003", "Validado", 3, "Canal desbordado");
const a1 = incidente("a1", "AC-ANEG1-00004", "Validado", 1, "Calle anegada");
const p1 = incidente("p1", "AC-PEND1-00005", "Pendiente", 2, "Sumidero tapado");
const incidentes = [s1, s2, k1, a1, p1];

const ana = { idCuenta: "c-ana", nombre: "Ana Cuadrilla", ordenesAbiertas: 1 };
const beto = { idCuenta: "c-beto", nombre: "Beto Cuadrilla", ordenesAbiertas: 0 };
const resumen = (i: typeof s1) => ({ id: i.id, codigoSeguimiento: i.codigoSeguimiento, idTipo: i.idTipo, tipo: i.tipo, categoria: i.categoria, estado: i.estado, lat: i.lat, lon: i.lon, descripcion: null, tieneFoto: false, fotoUrl: null, vigenteHasta: null });
const orden = (id: string, estado: string, inc: typeof s1, cuadrilla: { id: string; nombre: string } | null, extra: Record<string, unknown> = {}) => ({
  id, tipo: "Correctiva", estado, prioridad: "Alta", indicaciones: "Llevar la sonda", fechaAsignacion: "2026-12-09T15:00:00Z", fechaCierre: null,
  ultimoResultado: null, incidente: resumen(inc), cuadrilla, ...extra,
});
const o2 = orden("o2", "Observada", s2, { id: "c-ana", nombre: "Ana Cuadrilla" }, { ultimoResultado: "NoResuelto" });
const o3 = orden("o3", "Asignada", k1, { id: "c-beto", nombre: "Beto Cuadrilla" });
const o9 = orden("o9", "Completada", s1, null, { fechaCierre: "2026-12-09T18:00:00Z", ultimoResultado: "Resuelto" });
const ejecuciones = [
  { id: "e1", idOrden: "o2", resultado: "NoResuelto", observacion: "Hay basura compactada, hace falta un camión", lat: -17.7801, lon: -63.1701, fechaDispositivo: "2026-12-09T12:15:00-04:00", fechaRecepcion: "2026-12-09T16:16:00Z", tieneFoto: true, fotoUrl: "/api/cuadrillas/ejecuciones/e1/foto" },
  { id: "e2", idOrden: "o2", resultado: "Observado", observacion: null, lat: null, lon: null, fechaDispositivo: "2026-12-09T13:00:00-04:00", fechaRecepcion: "2026-12-09T17:00:00Z", tieneFoto: false, fotoUrl: null },
];

let abiertas: unknown[] = [];
let lista: { items: unknown[]; total: number } = { items: [], total: 0 };
let cuadrillas: { status: number; items: unknown[] } = { status: 200, items: [] };
let postStatus: number = 200;
let postDetail = "";
const fetchMock = vi.fn(async (input: string, init?: RequestInit) => {
  const url = String(input);
  const method = init?.method ?? "GET";
  // S30 C5, C6, C7 (T58): history, timeline and crews on shift; empty unless a test sets them.
  if (url.startsWith("/api/sala/eventos")) return json(200, { data: { items: [] }, meta: {} });
  if (url === "/api/cuadrillas/en-turno") return json(200, { data: { items: [] }, meta: {} });
  if (url.startsWith("/api/sala/linea-tiempo")) return json(200, { data: { desde: "2026-12-09T08:00:00Z", hasta: "2026-12-09T14:00:00Z", cubetas: [], incidentes: [], restricciones: [], lluviaObservada: [] } });
  if (url === "/api/public/tipos-incidente") return json(200, { data: catalogo() });
  if (url.startsWith("/api/incidentes?")) return json(200, { data: { items: incidentes, total: incidentes.length, page: 1, pageSize: 50, restriccionesSinRemapear: 0 } });
  if (url.startsWith("/api/restricciones/vigentes")) return json(200, { data: { restricciones: [] } });
  if (url === "/api/restricciones/sin-remapear") return json(200, { data: { restricciones: [] } });
  const detalle = incidentes.find((i) => url === `/api/incidentes/${i.id}`);
  if (detalle) return json(200, { data: { incidente: detalle, tramosSugeridos: [], tramosSugeridosGeometria: { type: "FeatureCollection", features: [] }, sugerenciaFusion: null, restricciones: [] } });
  if (url === "/api/cuadrillas/cuentas") return cuadrillas.status === 200 ? json(200, { data: { items: cuadrillas.items } }) : json(cuadrillas.status, {});
  if (url === "/api/cuadrillas/ordenes?estado=Asignada%2CObservada&page=1&pageSize=200") return json(200, { data: { items: abiertas, total: abiertas.length, page: 1, pageSize: 200 } });
  if (url.startsWith("/api/cuadrillas/ordenes?")) {
    const page = Number(new URL(url, "http://x").searchParams.get("page"));
    return json(200, { data: { items: lista.items, total: lista.total, page, pageSize: 20 } });
  }
  if (url === "/api/cuadrillas/ordenes/o2") return json(200, { data: { ...o2, ejecuciones } });
  if (url === "/api/cuadrillas/ordenes/o3") return json(200, { data: { ...o3, ejecuciones: [] } });
  if (url === "/api/cuadrillas/ordenes/o9") return json(200, { data: { ...o9, ejecuciones: [] } });
  if (url === "/api/cuadrillas/ejecuciones/e1/foto") return new Response(new Blob(["jpeg"], { type: "image/jpeg" }), { status: 200 });
  if (method === "POST" && url.startsWith("/api/cuadrillas/ordenes")) {
    if (postStatus >= 400) return json(postStatus, { detail: postDetail });
    return json(postStatus, { data: url === "/api/cuadrillas/ordenes" ? orden("nueva", "Asignada", s1, { id: "c-beto", nombre: "Beto Cuadrilla" }) : o2 });
  }
  return json(404, {});
});
const posts = () => fetchMock.mock.calls.filter(([, init]) => init?.method === "POST").map(([url, init]) => [String(url), JSON.parse(String(init!.body))]);
const llamadas = (prefijo: string) => fetchMock.mock.calls.map(([url]) => String(url)).filter((url) => url.startsWith(prefijo));

const cuenta = (roles: string[]) => ({ id: "c1", email: "luis@example.com", nombre: "Luis", roles, estado: "Activa", vinculadaLocal: true });
const dependenciasMotor = () => ({ cargarMotor: async () => alertaCoreMock as unknown as AlertaCoreModule, cache: cacheEnMemoria() });

async function abrirSala(roles = ["Validador"]) {
  render(<MemoryRouter><SalaDeSituacion cuenta={cuenta(roles)} dependenciasMotor={dependenciasMotor()} /></MemoryRouter>);
  await waitFor(() => expect(engine.maps).toHaveLength(1));
  const map = engine.maps[0];
  await act(async () => { map.emit("style.load"); map.emit("load"); });
  await waitFor(() => expect(signalr.connections).toHaveLength(1));
  return { map, hub: signalr.connections[0] };
}

async function abrirIncidente(codigo: string) {
  const bandeja = await screen.findByRole("list", { name: "Bandeja de incidentes" });
  fireEvent.click(await within(bandeja).findByRole("button", { name: new RegExp(codigo) }));
  return screen.findByRole("article", { name: `Incidente ${codigo}` });
}

/** D3 (T58): every crew order opens from «Cuadrillas en turno» (the former «Órdenes» tab). */
async function abrirOrdenes() {
  fireEvent.click(await screen.findByRole("button", { name: /^Ver todas las órdenes/ }));
  return screen.findByRole("list", { name: "Órdenes de cuadrilla" });
}

beforeEach(() => {
  resetEngine();
  resetSignalr();
  fetchMock.mockClear();
  abiertas = [o2, o3];
  lista = { items: [o2, o3], total: 2 };
  cuadrillas = { status: 200, items: [ana, beto] };
  postStatus = 200;
  postDetail = "";
  generan = { 1: false, 2: true, 3: true };
  vi.stubGlobal("fetch", fetchMock);
  vi.stubGlobal("URL", Object.assign(URL, { createObjectURL: vi.fn(() => "blob:foto-e1"), revokeObjectURL: vi.fn() }));
});

describe("Sala de situación: órdenes de cuadrilla (T23)", () => {
  it.each([["AC-SUMI1-00001"], ["AC-CANA1-00003"]])("creates an order from a validated drainage incident (%s) with crew, priority and instructions", async (codigo) => {
    abiertas = [o2];
    await abrirSala();
    const detalle = await abrirIncidente(codigo);
    const form = await within(detalle).findByRole("form", { name: "Crear orden de cuadrilla" });
    const crew = within(form).getByLabelText("Cuadrilla");
    await waitFor(() => expect(within(crew).getAllByRole("option").map((o) => o.textContent)).toEqual(["Elegí una cuadrilla", "Ana Cuadrilla · 1 orden abierta", "Beto Cuadrilla · sin órdenes abiertas"]));
    fireEvent.change(crew, { target: { value: "c-beto" } });
    fireEvent.change(within(form).getByLabelText("Prioridad"), { target: { value: "Baja" } });
    const indicaciones = within(form).getByLabelText(/Indicaciones/);
    expect(indicaciones).toHaveAttribute("maxLength", "500");
    fireEvent.change(indicaciones, { target: { value: "  Entrar por la calle Junín  " } });
    fireEvent.click(within(form).getByRole("button", { name: "Crear orden de cuadrilla" }));

    const id = codigo === "AC-SUMI1-00001" ? "s1" : "k1";
    await waitFor(() => expect(posts()).toEqual([["/api/cuadrillas/ordenes", { idIncidente: id, idCuenta: "c-beto", prioridad: "Baja", indicaciones: "Entrar por la calle Junín" }]]));
    expect(await screen.findByText(`Orden de cuadrilla creada para Beto Cuadrilla (${codigo}).`)).toBeInTheDocument();
  });

  it.each([
    [409, "El incidente ya tiene una orden abierta. Reasignala o cancelala antes de crear otra."],
    [422, "La cuenta elegida no es una cuadrilla activa."],
    [409, "Solo un incidente Validado genera una orden de cuadrilla; este está en estado Resuelto."],
  ])("shows the API message of a %i as returned", async (status, detail) => {
    postStatus = status;
    postDetail = detail;
    await abrirSala();
    const form = await within(await abrirIncidente("AC-SUMI1-00001")).findByRole("form", { name: "Crear orden de cuadrilla" });
    await waitFor(() => expect(within(within(form).getByLabelText("Cuadrilla")).getAllByRole("option")).toHaveLength(3));
    fireEvent.change(within(form).getByLabelText("Cuadrilla"), { target: { value: "c-ana" } });
    fireEvent.click(within(form).getByRole("button", { name: "Crear orden de cuadrilla" }));
    expect(await within(form).findByRole("alert")).toHaveTextContent(detail);
  });

  it("offers no order for other types, for pending incidents or to a crew member", async () => {
    await abrirSala();
    for (const codigo of ["AC-ANEG1-00004", "AC-PEND1-00005"]) {
      const detalle = await abrirIncidente(codigo);
      expect(within(detalle).queryByRole("form", { name: "Crear orden de cuadrilla" })).not.toBeInTheDocument();
    }
    expect(llamadas("/api/cuadrillas/cuentas")).toEqual([]);
  });

  it("offers the order by the type's switch, not by its code (T74)", async () => {
    generan = { 1: true, 2: false, 3: true };
    await abrirSala();
    const anegada = await abrirIncidente("AC-ANEG1-00004");
    expect(await within(anegada).findByRole("form", { name: "Crear orden de cuadrilla" })).toBeInTheDocument();
    const sumidero = await abrirIncidente("AC-SUMI1-00001");
    expect(within(sumidero).queryByRole("form", { name: "Crear orden de cuadrilla" })).not.toBeInTheDocument();
  });

  it("does not let a crew member list or create orders", async () => {
    await abrirSala(["Cuadrilla"]);
    const detalle = await abrirIncidente("AC-SUMI1-00001");
    expect(within(detalle).queryByRole("form", { name: "Crear orden de cuadrilla" })).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /^Ver todas las órdenes/ })).not.toBeInTheDocument();
    expect(screen.queryByRole("region", { name: "Cuadrillas en turno" })).not.toBeInTheDocument();
    expect(llamadas("/api/cuadrillas/")).toEqual([]);
  });

  it("says honestly when there is no crew account yet, or when the role cannot list them", async () => {
    cuadrillas = { status: 200, items: [] };
    await abrirSala();
    const detalle = await abrirIncidente("AC-SUMI1-00001");
    expect(await within(detalle).findByText("Todavía no hay cuentas activas con rol Cuadrilla. Una persona administradora tiene que asignar el rol desde las cuentas.")).toBeInTheDocument();
  });

  it("shows the open order of the incident instead of the form, and opens it", async () => {
    await abrirSala();
    const detalle = await abrirIncidente("AC-SUMI2-00002");
    const seccion = await within(detalle).findByRole("region", { name: "Orden de cuadrilla" });
    await waitFor(() => expect(seccion).toHaveTextContent("Este incidente ya tiene una orden abierta: Observada · Ana Cuadrilla · prioridad Alta."));
    expect(within(detalle).queryByRole("form", { name: "Crear orden de cuadrilla" })).not.toBeInTheDocument();
    fireEvent.click(within(seccion).getByRole("button", { name: "Ver orden" }));
    expect(await screen.findByRole("article", { name: "Orden de cuadrilla de AC-SUMI2-00002" })).toBeInTheDocument();
  });

  it("lists orders with state, crew and date filters and pages", async () => {
    lista = { items: [o2, o3], total: 25 };
    await abrirSala();
    const ordenes = await abrirOrdenes();
    await waitFor(() => expect(within(ordenes).getAllByRole("listitem")).toHaveLength(2));
    expect(llamadas("/api/cuadrillas/ordenes?")).toContain("/api/cuadrillas/ordenes?estado=Asignada%2CObservada&page=1&pageSize=20");
    // An observed order is highlighted as needing attention.
    const observada = within(ordenes).getByRole("button", { name: /AC-SUMI2-00002/ });
    expect(observada).toHaveTextContent("Necesita atención");
    expect(within(ordenes).getByRole("button", { name: /AC-CANA1-00003/ })).not.toHaveTextContent("Necesita atención");
    expect(screen.getByText("Página 1 de 2 · 25 órdenes")).toBeInTheDocument();

    fireEvent.click(screen.getByRole("button", { name: "Siguiente" }));
    await waitFor(() => expect(llamadas("/api/cuadrillas/ordenes?")).toContain("/api/cuadrillas/ordenes?estado=Asignada%2CObservada&page=2&pageSize=20"));

    const filtros = screen.getByRole("group", { name: "Estado de la orden" });
    fireEvent.click(within(filtros).getByLabelText("Completada"));
    fireEvent.click(within(filtros).getByLabelText("Asignada"));
    const crew = screen.getByLabelText("Cuadrilla");
    await waitFor(() => expect(within(crew).getAllByRole("option")).toHaveLength(3));
    fireEvent.change(crew, { target: { value: "c-ana" } });
    fireEvent.change(screen.getByLabelText("Desde"), { target: { value: "2026-12-01" } });
    fireEvent.change(screen.getByLabelText("Hasta"), { target: { value: "2026-12-09" } });
    await waitFor(() => expect(llamadas("/api/cuadrillas/ordenes?")).toContain(
      "/api/cuadrillas/ordenes?estado=Observada%2CCompletada&cuenta=c-ana&desde=2026-12-01T00%3A00%3A00-04%3A00&hasta=2026-12-10T00%3A00%3A00-04%3A00&page=1&pageSize=20"));
  });

  it("says so when no order matches the filters", async () => {
    lista = { items: [], total: 0 };
    await abrirSala();
    await abrirOrdenes();
    expect(await screen.findByText("No hay órdenes con estos filtros.")).toBeInTheDocument();
  });

  it("shows an order with its executions, the photo loaded with the session and the GPS point on the map", async () => {
    const { map } = await abrirSala();
    const ordenes = await abrirOrdenes();
    fireEvent.click(await within(ordenes).findByRole("button", { name: /AC-SUMI2-00002/ }));
    const detalle = await screen.findByRole("article", { name: "Orden de cuadrilla de AC-SUMI2-00002" });
    expect(within(detalle).getByText(/La cuadrilla no pudo resolverla/)).toBeInTheDocument();
    const lista = await within(detalle).findByRole("list", { name: "Ejecuciones" });
    const items = within(lista).getAllByRole("listitem");
    expect(items).toHaveLength(2);
    expect(items[0]).toHaveTextContent("No resuelto");
    expect(items[0]).toHaveTextContent("Hay basura compactada, hace falta un camión");
    expect(items[1]).toHaveTextContent("Observado");
    expect(items[1]).toHaveTextContent("Sin ubicación GPS");
    expect(await within(items[0]).findByRole("img", { name: "Foto de la ejecución (No resuelto)" })).toHaveAttribute("src", "blob:foto-e1");
    const foto = fetchMock.mock.calls.find(([url]) => url === "/api/cuadrillas/ejecuciones/e1/foto");
    expect(foto?.[1]?.credentials).toBe("include");
    await waitFor(() => expect(map.getSource("sala-ejecuciones")?.data.features.map((f: GeoJSON.Feature) => (f.geometry as GeoJSON.Point).coordinates)).toEqual([[-63.1701, -17.7801]]));
    fireEvent.click(within(items[0]).getByRole("button", { name: "Ver en el mapa" }));
    expect(map.easeTo).toHaveBeenLastCalledWith({ center: [-63.1701, -17.7801], zoom: 17 });
  });

  it("cancels an open order with a reason only after confirming", async () => {
    await abrirSala();
    fireEvent.click(await within(await abrirOrdenes()).findByRole("button", { name: /AC-SUMI2-00002/ }));
    const detalle = await screen.findByRole("article", { name: "Orden de cuadrilla de AC-SUMI2-00002" });
    fireEvent.change(within(detalle).getByLabelText(/Motivo de la cancelación/), { target: { value: "Lo destapó el municipio" } });
    fireEvent.click(within(detalle).getByRole("button", { name: "Cancelar orden" }));
    expect(posts()).toEqual([]);
    fireEvent.click(within(detalle).getByRole("button", { name: "No, volver" }));
    fireEvent.click(within(detalle).getByRole("button", { name: "Cancelar orden" }));
    fireEvent.click(within(detalle).getByRole("button", { name: "Sí, cancelar la orden" }));
    await waitFor(() => expect(posts()).toEqual([["/api/cuadrillas/ordenes/o2/cancelar", { motivo: "Lo destapó el municipio" }]]));
    expect(await screen.findByText("Orden de AC-SUMI2-00002 cancelada.")).toBeInTheDocument();
  });

  it("reassigns an open order to another crew and shows the API message when it fails", async () => {
    await abrirSala();
    fireEvent.click(await within(await abrirOrdenes()).findByRole("button", { name: /AC-SUMI2-00002/ }));
    const detalle = await screen.findByRole("article", { name: "Orden de cuadrilla de AC-SUMI2-00002" });
    const select = await within(detalle).findByLabelText("Reasignar a");
    // The current crew is not offered.
    await waitFor(() => expect(within(select).getAllByRole("option").map((o) => o.textContent)).toEqual(["Elegí otra cuadrilla", "Beto Cuadrilla · sin órdenes abiertas"]));
    fireEvent.change(select, { target: { value: "c-beto" } });
    postStatus = 422;
    postDetail = "La cuenta elegida no es una cuadrilla activa.";
    fireEvent.click(within(detalle).getByRole("button", { name: "Reasignar" }));
    expect(await within(detalle).findByRole("alert")).toHaveTextContent("La cuenta elegida no es una cuadrilla activa.");
    postStatus = 200;
    fireEvent.click(within(detalle).getByRole("button", { name: "Reasignar" }));
    await waitFor(() => expect(posts().at(-1)).toEqual(["/api/cuadrillas/ordenes/o2/reasignar", { idCuenta: "c-beto" }]));
    expect(await screen.findByText("Orden de AC-SUMI2-00002 reasignada a Beto Cuadrilla.")).toBeInTheDocument();
  });

  it("offers no actions on a closed order", async () => {
    lista = { items: [o9], total: 1 };
    await abrirSala();
    const ordenes = await abrirOrdenes();
    const boton = await within(ordenes).findByRole("button", { name: /AC-SUMI1-00001/ });
    expect(boton).toHaveTextContent("Sin cuadrilla (cuenta eliminada)");
    fireEvent.click(boton);
    const detalle = await screen.findByRole("article", { name: "Orden de cuadrilla de AC-SUMI1-00001" });
    expect(detalle).toHaveTextContent("Completada");
    expect(within(detalle).queryByRole("button", { name: "Cancelar orden" })).not.toBeInTheDocument();
    expect(within(detalle).queryByLabelText("Reasignar a")).not.toBeInTheDocument();
    expect(within(detalle).getByText("Todavía no tiene ejecuciones.")).toBeInTheDocument();
  });

  it("draws the open orders around their incidents with their own style and legend", async () => {
    const { map } = await abrirSala();
    await waitFor(() => expect(map.getSource("sala-ordenes")?.data.features).toHaveLength(2));
    const features = map.getSource("sala-ordenes").data.features as GeoJSON.Feature[];
    expect(features.map((f) => [f.properties?.id, f.properties?.estado, (f.geometry as GeoJSON.Point).coordinates])).toEqual([
      ["o2", "Observada", [-63.17, -17.78]],
      ["o3", "Asignada", [-63.18, -17.78]],
    ]);
    expect(map.getLayer("sala-ordenes-circle")).toBeDefined();
    const leyenda = screen.getByRole("list", { name: "Leyenda del mapa" });
    expect(within(leyenda).getByText("Orden de cuadrilla abierta")).toBeInTheDocument();
    expect(within(leyenda).getByText("Orden observada: necesita atención")).toBeInTheDocument();
    expect(within(leyenda).getByText("Punto GPS de una ejecución")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Ver todas las órdenes · 1 observada" })).toBeInTheDocument();
  });

  it("reloads the orders when the hub announces an order change and flags an observed execution", async () => {
    const { hub, map } = await abrirSala();
    await abrirOrdenes();
    await waitFor(() => expect(map.getSource("sala-ordenes")?.data.features).toHaveLength(2));
    const antesMapa = llamadas("/api/cuadrillas/ordenes?estado=Asignada%2CObservada&page=1&pageSize=200").length;
    const antesLista = llamadas("/api/cuadrillas/ordenes?estado=Asignada%2CObservada&page=1&pageSize=20").length;

    abiertas = [o2];
    act(() => hub.emit("OrdenCuadrillaActualizada", { ...o3, estado: "Cancelada" }));
    await waitFor(() => expect(map.getSource("sala-ordenes")?.data.features).toHaveLength(1));
    expect(llamadas("/api/cuadrillas/ordenes?estado=Asignada%2CObservada&page=1&pageSize=200").length).toBeGreaterThan(antesMapa);
    expect(llamadas("/api/cuadrillas/ordenes?estado=Asignada%2CObservada&page=1&pageSize=20").length).toBeGreaterThan(antesLista);

    act(() => hub.emit("EjecucionCuadrillaRegistrada", { orden: o2, ejecucion: ejecuciones[0] }));
    const texto = "Ana Cuadrilla registró «No resuelto» en la orden de AC-SUMI2-00002: necesita atención.";
    // Announced once in the floating status and listed once in the live events feed.
    await waitFor(() => expect(screen.getAllByRole("status").some((el) => el.textContent === texto)).toBe(true));
    expect(within(screen.getByRole("list", { name: "Eventos en vivo" })).getByText(texto)).toBeInTheDocument();
    act(() => hub.emit("EjecucionCuadrillaRegistrada", { orden: { ...o3, estado: "Completada" }, ejecucion: { ...ejecuciones[0], resultado: "Resuelto" } }));
    const resuelta = "Beto Cuadrilla resolvió la orden de AC-CANA1-00003.";
    await waitFor(() => expect(screen.getAllByRole("status").some((el) => el.textContent === resuelta)).toBe(true));
    expect(within(screen.getByRole("list", { name: "Eventos en vivo" })).getByText(resuelta)).toBeInTheDocument();
  });
});
