import { act, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { MemoryRouter } from "react-router-dom";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { SalaDeSituacion } from "../SalaDeSituacion";
import { engine, resetEngine } from "@/test/maplibreMock";
import { resetSignalr, signalr } from "@/test/signalrMock";
import { alertaCoreMock, resetCore } from "@/test/alertaCoreMock";
import { cacheEnMemoria } from "@/Infrastructure/Storage/grafoCache";
import { CLAVE_TEMA } from "@/Presentation/Hooks/useTemaAlerta";
import type { AlertaCoreModule } from "@/Infrastructure/Engine/motorEscenarios";

vi.mock("maplibre-gl", async () => (await import("@/test/maplibreMock")).maplibreMock);
vi.mock("@microsoft/signalr", async () => (await import("@/test/signalrMock")).signalrMock);
vi.stubGlobal("ResizeObserver", class { observe = vi.fn(); disconnect = vi.fn(); });

/** «Bandeja de reportes» of the Sala per design 01 (T53, S29, S30 C1–C3). Fixtures are test data only. */

const json = (status: number, body: unknown) => new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });
const tipo = (idTipo: number, nombre: string, restriccionRuteo: string, vigenciaPorDefectoHoras: number, vigenciaHastaResolver = false) =>
  ({ idTipo, codigo: nombre.toLowerCase(), nombre, restriccionRuteo, vigenciaPorDefectoHoras, vigenciaHastaResolver, muestraAvisoSeguridad: false });
const catalogo = {
  categorias: [
    { categoria: "AguaDrenaje", nombre: "Agua y drenaje", tipos: [tipo(3, "Calle anegada", "Bloqueo", 12)] },
    { categoria: "TransitoVias", nombre: "Tránsito y vías", tipos: [tipo(4, "Calle bloqueada", "Bloqueo", 24, true)] },
  ],
  avisoSeguridad: { texto: "", numerosEmergencia: [], numerosVerificados: false },
};
const incidente = (id: string, codigo: string, estado: string, extra: Record<string, unknown> = {}) => ({
  id, codigoSeguimiento: codigo, idTipo: 3, tipo: "Calle anegada", categoria: "AguaDrenaje", restriccionRuteo: "Bloqueo", estado, lat: -17.78, lon: -63.18,
  descripcion: null, origen: "Ciudadano", tieneFoto: false, fotoUrl: null, fechaReporte: "2026-12-09T14:05:00Z", fechaValidacion: null,
  vigenteHasta: null, derivadoA: null, fechaDerivacion: null, ultimaEvidenciaEn: null, idIncidenteFusion: null, fechaCierre: null, ...extra,
});
const p1 = incidente("p1", "AC-PEND1-00001", "Pendiente", { tieneFoto: true, fotoUrl: "/api/incidentes/p1/foto", descripcion: "Agua hasta la rodilla" });
const p2 = incidente("p2", "AC-PEND2-00002", "Pendiente", { idTipo: 4, tipo: "Calle bloqueada", categoria: "TransitoVias", fechaReporte: "2026-12-09T14:20:00Z", origen: "Cuadrilla" });
const v1 = incidente("v1", "AC-VALI1-00001", "Validado", { vigenteHasta: "2026-12-10T02:00:00Z", fechaValidacion: "2026-12-09T14:10:00Z" });

const linea = (id: number): GeoJSON.Feature => ({ type: "Feature", id, geometry: { type: "LineString", coordinates: [[-63.18, -17.78], [-63.17, -17.79]] }, properties: { idTramo: id } });
const sinTramos = { type: "FeatureCollection", features: [] };
const detallesBase = {
  p1: { incidente: p1, tramosSugeridos: [120001], tramosSugeridosGeometria: { type: "FeatureCollection", features: [linea(120001)] }, sugerenciaFusion: { id: "p0", codigoSeguimiento: "AC-PREV0-00001", distanciaM: 35.2, fechaReporte: "2026-12-09T13:50:00Z" }, restricciones: [], tipoRestriccionSugerido: "Bloqueo", factorPenalizacion: 3000 },
  p2: { incidente: p2, tramosSugeridos: [], tramosSugeridosGeometria: sinTramos, sugerenciaFusion: null, restricciones: [], tipoRestriccionSugerido: "Bloqueo", factorPenalizacion: null },
  v1: { incidente: v1, tramosSugeridos: [], tramosSugeridosGeometria: sinTramos, sugerenciaFusion: null, restricciones: [{ idRestriccion: 4, idTramo: 1, idInstantanea: 2, tipo: "Bloqueo", factor: null, desde: "", hasta: "2026-12-10T02:00:00Z", activa: true }] },
};
let detalles: Record<string, unknown>;
let respuestaFoto: () => Response;
const imagen = (tipo: string) => new Response("imagen de prueba", { status: 200, headers: { "Content-Type": tipo } });
const cristo = { idTramo: 501, nombre: "Avenida Cristo Redentor", clase: "primary", longitudM: 180.4, distanciaM: 90, geometria: linea(501).geometry, nivelSusceptibilidad: "alta", indiceSusceptibilidad: 0.81 };
const cristoRey = { idTramo: 502, nombre: "Calle Cristo Rey", clase: "residential", longitudM: 75, distanciaM: 300, geometria: linea(502).geometry, nivelSusceptibilidad: "media", indiceSusceptibilidad: 0.5 };

let bandeja: unknown[] = [];
let bandejaStatus = 200;
let bandejaEspera: Promise<void> | null = null;
let mapa: unknown[] = [];
let duplicados: unknown[] = [];
const fetchMock = vi.fn(async (input: string, init?: RequestInit) => {
  const url = String(input);
  const method = init?.method ?? "GET";
  // S30 C5, C6, C7 (T58): history, timeline and crews on shift; empty unless a test sets them.
  if (url.startsWith("/api/sala/eventos")) return json(200, { data: { items: [] }, meta: {} });
  if (url === "/api/cuadrillas/en-turno") return json(200, { data: { items: [] }, meta: {} });
  if (url.startsWith("/api/sala/linea-tiempo")) return json(200, { data: { desde: "2026-12-09T08:00:00Z", hasta: "2026-12-09T14:00:00Z", cubetas: [], incidentes: [], restricciones: [], lluviaObservada: [] } });
  if (url === "/api/public/tipos-incidente") return json(200, { data: catalogo });
  if (url.startsWith("/api/incidentes?") && url.includes("pageSize=200")) return json(200, { data: { items: mapa, total: mapa.length, page: 1, pageSize: 200, restriccionesSinRemapear: 0 } });
  if (url.startsWith("/api/incidentes?")) {
    if (bandejaEspera) await bandejaEspera;
    if (bandejaStatus !== 200) return json(bandejaStatus, { detail: "No pudimos leer la bandeja ahora." });
    return json(200, { data: { items: bandeja, total: bandeja.length, page: 1, pageSize: 50, restriccionesSinRemapear: 0 } });
  }
  if (url === "/api/incidentes/duplicados") return json(200, { data: { items: duplicados }, meta: {} });
  if (url.startsWith("/api/tramos/buscar?")) {
    const q = new URL(url, "http://x").searchParams.get("q")!;
    return json(200, { data: { items: [cristo, cristoRey].filter((t) => t.nombre.toLowerCase().includes(q)) }, meta: {} });
  }
  if (url.startsWith("/api/restricciones/vigentes")) return json(200, { data: { restricciones: [] } });
  if (url === "/api/restricciones/sin-remapear") return json(200, { data: { restricciones: [] } });
  if (url === "/api/incidentes/p1/foto" || url === "/otro-archivo") return respuestaFoto();
  if (method === "GET" && url.startsWith("/api/incidentes/") && detalles[url.slice("/api/incidentes/".length)]) return json(200, { data: detalles[url.slice("/api/incidentes/".length)] });
  if (method === "POST" && url.startsWith("/api/incidentes/")) return json(200, { data: { incidente: p1, restricciones: [] } });
  return json(404, {});
});
const posts = () => fetchMock.mock.calls.filter(([, init]) => init?.method === "POST").map(([url, init]) => [String(url), JSON.parse(String(init!.body))]);
const llamadas = (prefijo: string) => fetchMock.mock.calls.map(([url]) => String(url)).filter((url) => url.startsWith(prefijo));
const cuenta = (roles: string[]) => ({ id: "c1", email: "luis@example.com", nombre: "Luis", roles, estado: "Activa", vinculadaLocal: true });
const dependenciasMotor = () => ({ cargarMotor: async () => alertaCoreMock as unknown as AlertaCoreModule, cache: cacheEnMemoria() });

async function abrirSala({ roles = ["Validador"], conectado }: { roles?: string[]; conectado?: boolean } = {}) {
  render(<MemoryRouter><SalaDeSituacion cuenta={cuenta(roles)} dependenciasMotor={dependenciasMotor()} conectado={conectado} /></MemoryRouter>);
  await waitFor(() => expect(engine.maps).toHaveLength(1));
  const map = engine.maps[0];
  await act(async () => { map.emit("style.load"); map.emit("load"); });
  await waitFor(() => expect(signalr.connections).toHaveLength(1));
  return { map, hub: signalr.connections[0] };
}
const tarjeta = (codigo = "AC-PEND1-00001") => screen.findByRole("article", { name: `Incidente ${codigo}` });
const tecla = (key: string) => fireEvent.keyDown(document.body, { key });
const pestanas = () => screen.getByRole("tablist", { name: "Estado de los reportes" });

beforeEach(() => {
  resetEngine();
  resetSignalr();
  resetCore();
  fetchMock.mockClear();
  bandeja = [p1, p2];
  detalles = { ...detallesBase };
  respuestaFoto = () => imagen("image/jpeg");
  bandejaStatus = 200;
  bandejaEspera = null;
  mapa = [p1, p2, v1];
  // As the API orders them (C3): `a` is the newer report, `b` the earlier one.
  duplicados = [{ a: { id: "p2", codigoSeguimiento: "AC-PEND2-00002", tipo: "Calle anegada" }, b: { id: "p1", codigoSeguimiento: "AC-PEND1-00001", tipo: "Calle anegada" }, distanciaM: 120.4, minutosDiferencia: 15 }];
  vi.useFakeTimers({ toFake: ["Date"], now: new Date("2026-12-09T14:35:00Z") });
  vi.stubGlobal("fetch", fetchMock);
  vi.stubGlobal("URL", Object.assign(URL, { createObjectURL: vi.fn(() => "blob:foto-p1"), revokeObjectURL: vi.fn() }));
  window.localStorage.setItem(CLAVE_TEMA, "dark");
});
afterEach(() => {
  vi.useRealTimers();
  window.localStorage.clear();
});

describe("Sala: bandeja de reportes con pestañas (T53)", () => {
  it("shows Pendientes, Validados and Duplicados with their counters and moves between them with ← →", async () => {
    await abrirSala();
    const panel = screen.getByRole("region", { name: "Bandeja de reportes" });
    expect(within(panel).getByRole("heading", { name: "Bandeja de reportes" })).toBeInTheDocument();
    expect(within(panel).getByText("Atajos activos")).toBeInTheDocument();
    await waitFor(() => expect(within(pestanas()).getAllByRole("tab").map((t) => t.textContent)).toEqual(["Pendientes2", "Validados1", "Duplicados1"]));
    const [pend, val, dup] = within(pestanas()).getAllByRole("tab");
    expect(pend).toHaveAttribute("aria-selected", "true");
    fireEvent.keyDown(pend, { key: "ArrowRight" });
    expect(val).toHaveAttribute("aria-selected", "true");
    expect(val).toHaveFocus();
    fireEvent.keyDown(val, { key: "ArrowRight" });
    expect(dup).toHaveAttribute("aria-selected", "true");
    fireEvent.keyDown(dup, { key: "ArrowRight" });
    expect(pend).toHaveAttribute("aria-selected", "true");
    fireEvent.keyDown(pend, { key: "ArrowLeft" });
    expect(dup).toHaveAttribute("aria-selected", "true");
    expect(llamadas("/api/incidentes/duplicados")).not.toHaveLength(0);
  });

  it("does not offer duplicates to a crew member nor ask the API for them", async () => {
    await abrirSala({ roles: ["Cuadrilla"] });
    await waitFor(() => expect(within(pestanas()).getAllByRole("tab").map((t) => t.textContent)).toEqual(["Pendientes2", "Validados1"]));
    expect(llamadas("/api/incidentes/duplicados")).toEqual([]);
    expect(screen.queryByRole("article", { name: /Incidente AC-PEND1/ })).not.toBeInTheDocument();
  });

  it("puts the oldest pending report on an active card with its real fields, and the queue below", async () => {
    await abrirSala();
    const card = await tarjeta();
    expect(within(card).getByText("Calle anegada")).toBeInTheDocument();
    expect(within(card).getByText("hace 30 min")).toBeInTheDocument();
    expect(await within(card).findByText("Tramo 120001 · barrio a verificar")).toBeInTheDocument();
    expect(within(card).getByText("“Agua hasta la rodilla”")).toBeInTheDocument();
    expect(await within(card).findByRole("img", { name: "Foto del reporte AC-PEND1-00001" })).toHaveAttribute("src", "blob:foto-p1");
    expect(within(card).getByText("Reporte ciudadano")).toBeInTheDocument();
    expect(within(card).getByText(/Posible duplicado de/)).toHaveTextContent("Posible duplicado de AC-PREV0-00001: a 35 m, 15 min de diferencia.");
    const tramo = within(card).getByRole("checkbox", { name: "Tramo 120001" });
    expect(tramo).toBeChecked();
    expect(tramo).toHaveAccessibleDescription(/^sugerido · a 0 m del punto · 15\d\d m$/);

    const cola = screen.getByRole("list", { name: "Bandeja de incidentes" });
    expect(screen.getByRole("heading", { name: "En cola · 2 pendientes" })).toBeInTheDocument();
    const filas = within(cola).getAllByRole("button");
    expect(filas[0]).toHaveAttribute("aria-current", "true");
    expect(filas[1]).toHaveTextContent("AC-PEND2-00002Calle bloqueada15 min");
    fireEvent.click(filas[1]);
    const otra = await tarjeta("AC-PEND2-00002");
    expect(within(otra).getByText("Sin foto adjunta")).toBeInTheDocument();
    expect(within(otra).getByText("Reporte de cuadrilla")).toBeInTheDocument();
    expect(await within(otra).findByText("Lugar a verificar")).toBeInTheDocument();
    expect(within(otra).queryByText(/Posible duplicado/)).not.toBeInTheDocument();
    expect(within(cola).getAllByRole("button")[1]).toHaveAttribute("aria-current", "true");
  });

  it("adds a segment found by name with the combobox (↑ ↓ Enter Esc, 2 characters minimum) and validates with it", async () => {
    await abrirSala();
    const card = await tarjeta();
    await within(card).findByRole("checkbox", { name: "Tramo 120001" });
    const buscar = within(card).getByRole("combobox", { name: "Agregar tramo por nombre" });
    fireEvent.change(buscar, { target: { value: "c" } });
    await new Promise((r) => setTimeout(r, 400));
    expect(llamadas("/api/tramos/buscar")).toEqual([]);
    fireEvent.change(buscar, { target: { value: "cristo" } });
    const lista = await within(card).findByRole("listbox", { name: "Tramos encontrados" });
    expect(llamadas("/api/tramos/buscar")).toEqual(["/api/tramos/buscar?q=cristo&lat=-17.78&lon=-63.18&limite=8"]);
    await waitFor(() => expect(within(lista).getAllByRole("option").map((o) => o.textContent)).toEqual(["Avenida Cristo Redentor180 m", "Calle Cristo Rey75 m"]));
    expect(buscar).toHaveAttribute("aria-expanded", "true");
    fireEvent.keyDown(buscar, { key: "ArrowDown" });
    fireEvent.keyDown(buscar, { key: "ArrowDown" });
    fireEvent.keyDown(buscar, { key: "ArrowUp" });
    const primera = within(lista).getAllByRole("option")[0];
    expect(primera).toHaveAttribute("aria-selected", "true");
    expect(buscar).toHaveAttribute("aria-activedescendant", primera.id);
    fireEvent.keyDown(buscar, { key: "Enter" });
    const agregado = await within(card).findByRole("checkbox", { name: "Avenida Cristo Redentor" });
    expect(agregado).toBeChecked();
    expect(agregado).toHaveAccessibleDescription("agregado por búsqueda · 180 m · índice 0,81 alta");
    expect(within(card).queryByRole("listbox")).not.toBeInTheDocument();

    fireEvent.change(buscar, { target: { value: "rey" } });
    await within(card).findByRole("listbox", { name: "Tramos encontrados" });
    fireEvent.keyDown(buscar, { key: "Escape" });
    expect(within(card).queryByRole("listbox")).not.toBeInTheDocument();
    expect(buscar).toHaveAttribute("aria-expanded", "false");

    fireEvent.click(within(card).getByRole("button", { name: /^Validar/ }));
    // D2 (T58): the request leaves when the «Deshacer» notice closes (or after 8 s).
    fireEvent.click(screen.getByRole("button", { name: "Cerrar aviso" }));
    await waitFor(() => expect(posts()).toEqual([["/api/incidentes/p1/validar", { tramos: [120001, 501] }]]));
    expect(await screen.findByText("Incidente AC-PEND1-00001 validado y publicado.")).toBeInTheDocument();
  });

  it("does not validate without a segment and says so", async () => {
    await abrirSala();
    const card = await tarjeta();
    fireEvent.click(await within(card).findByRole("checkbox", { name: "Tramo 120001" }));
    fireEvent.click(within(card).getByRole("button", { name: /^Validar/ }));
    expect(within(card).getByRole("alert")).toHaveTextContent("Asociá al menos un tramo antes de validar.");
    expect(posts()).toEqual([]);
  });

  it("chooses the restriction (B / P) and the vigencia (1–4) with the keyboard and sends them on V", async () => {
    await abrirSala();
    const card = await tarjeta();
    await within(card).findByRole("checkbox", { name: "Tramo 120001" });
    const bloqueo = within(card).getByRole("button", { name: "Bloqueo B" });
    const penal = within(card).getByRole("button", { name: "Penalización ×3 P" });
    expect(bloqueo).toHaveAttribute("aria-pressed", "true");
    expect(within(card).getByRole("button", { name: "12 h 3" })).toHaveAttribute("aria-pressed", "true");
    expect(within(card).getByText("vence a las 22:35")).toBeInTheDocument();
    expect(within(card).getByRole("button", { name: "Al resolver 4" })).toBeDisabled();

    tecla("p");
    expect(penal).toHaveAttribute("aria-pressed", "true");
    expect(bloqueo).toHaveAttribute("aria-pressed", "false");
    tecla("2");
    expect(within(card).getByRole("button", { name: "6 h 2" })).toHaveAttribute("aria-pressed", "true");
    tecla("1");
    expect(within(card).getByRole("button", { name: "2 h 1" })).toHaveAttribute("aria-pressed", "true");
    tecla("4");
    expect(within(card).getByRole("button", { name: "2 h 1" })).toHaveAttribute("aria-pressed", "true");
    expect(within(card).getByText("vence a las 12:35")).toBeInTheDocument();
    tecla("v");
    // D2 (T58): the request leaves when the «Deshacer» notice closes (or after 8 s).
    fireEvent.click(screen.getByRole("button", { name: "Cerrar aviso" }));
    await waitFor(() => expect(posts()).toEqual([["/api/incidentes/p1/validar", { tipoRestriccion: "Penalizacion", vigenciaHoras: 2, tramos: [120001] }]]));
  });

  it("sends no restriction type when the suggested one is kept, and «hasta resolver» where the type allows it", async () => {
    await abrirSala();
    fireEvent.click(within(screen.getByRole("list", { name: "Bandeja de incidentes" })).getAllByRole("button")[1]);
    const card = await tarjeta("AC-PEND2-00002");
    const buscar = await within(card).findByRole("combobox", { name: "Agregar tramo por nombre" });
    fireEvent.change(buscar, { target: { value: "cristo" } });
    await within(card).findByRole("listbox", { name: "Tramos encontrados" });
    fireEvent.click(within(card).getAllByRole("option")[1]);
    await within(card).findByRole("checkbox", { name: "Calle Cristo Rey" });
    tecla("p");
    tecla("b");
    tecla("4");
    expect(within(card).getByText("se levanta al resolver")).toBeInTheDocument();
    fireEvent.click(within(card).getByRole("button", { name: /^Validar/ }));
    // D2 (T58): the request leaves when the «Deshacer» notice closes (or after 8 s).
    fireEvent.click(screen.getByRole("button", { name: "Cerrar aviso" }));
    await waitFor(() => expect(posts()).toEqual([["/api/incidentes/p2/validar", { hastaResolver: true, tramos: [502] }]]));
  });

  it("rejects with one of the three reasons sent as motivo", async () => {
    await abrirSala();
    const card = await tarjeta();
    const rechazar = within(card).getByRole("button", { name: "Rechazar R" });
    expect(rechazar).toHaveAttribute("aria-expanded", "false");
    tecla("r");
    expect(rechazar).toHaveAttribute("aria-expanded", "true");
    const motivos = within(card).getByRole("group", { name: "Motivo del rechazo (no se publica)" });
    expect(within(motivos).getAllByRole("button").map((b) => b.textContent)).toEqual(["Falso o broma", "Fuera de zona", "Sin información"]);
    fireEvent.click(within(motivos).getByRole("button", { name: "Fuera de zona" }));
    // D2 (T58): the request leaves when the «Deshacer» notice closes (or after 8 s).
    fireEvent.click(screen.getByRole("button", { name: "Cerrar aviso" }));
    await waitFor(() => expect(posts()).toEqual([["/api/incidentes/p1/rechazar", { motivo: "Fuera de zona" }]]));
    expect(await screen.findByText("Incidente AC-PEND1-00001 rechazado.")).toBeInTheDocument();
  });

  it("moves with J / K and merges the suggested duplicate with F", async () => {
    await abrirSala();
    await tarjeta();
    tecla("j");
    expect(await tarjeta("AC-PEND2-00002")).toBeInTheDocument();
    tecla("f");
    expect(await screen.findByText("Este reporte no tiene un duplicado sugerido.")).toBeInTheDocument();
    expect(posts()).toEqual([]);
    fireEvent.click(within(await tarjeta("AC-PEND2-00002")).getByRole("button", { name: "Siguiente reporte" }));
    await tarjeta();
    tecla("k");
    await tarjeta("AC-PEND2-00002");
    tecla("j");
    const card = await tarjeta();
    await within(card).findByText(/Posible duplicado de/);
    tecla("f");
    // D2 (T58): the request leaves when the «Deshacer» notice closes (or after 8 s).
    fireEvent.click(screen.getByRole("button", { name: "Cerrar aviso" }));
    await waitFor(() => expect(posts()).toEqual([["/api/incidentes/p1/fusionar", { idIncidenteDestino: "p0" }]]));
    expect(await screen.findByText("Incidente AC-PEND1-00001 fusionado con AC-PREV0-00001.")).toBeInTheDocument();
    expect(await tarjeta("AC-PEND2-00002")).toBeInTheDocument();
  });

  it("lists the validated incidents with their restriction, segment and end, and resolves one", async () => {
    await abrirSala();
    fireEvent.click(within(pestanas()).getByRole("tab", { name: /^Validados/ }));
    const fila = await screen.findByRole("listitem", { name: "AC-VALI1-00001" });
    expect(fila).toHaveTextContent("Calle anegada");
    expect(await within(fila).findByText("Bloqueo")).toBeInTheDocument();
    expect(within(fila).getByText("Tramo 1 · vigente hasta 22:00")).toBeInTheDocument();
    fireEvent.click(within(fila).getByRole("button", { name: "Resolver" }));
    await waitFor(() => expect(posts()).toEqual([["/api/incidentes/v1/resolver", {}]]));
    expect(await screen.findByText("Incidente AC-VALI1-00001 resuelto.")).toBeInTheDocument();
  });

  it("lists the suggested duplicate pairs and merges the newer report into the earlier one", async () => {
    await abrirSala();
    fireEvent.click(within(pestanas()).getByRole("tab", { name: /^Duplicados/ }));
    const fila = await screen.findByRole("listitem", { name: "AC-PEND2-00002 y AC-PEND1-00001" });
    expect(fila).toHaveTextContent("Calle anegada · a 120 m · 15 min de diferencia");
    fireEvent.click(within(fila).getByRole("button", { name: "Fusionar AC-PEND2-00002 en AC-PEND1-00001" }));
    // D2 (T58): the request leaves when the «Deshacer» notice closes (or after 8 s).
    fireEvent.click(screen.getByRole("button", { name: "Cerrar aviso" }));
    await waitFor(() => expect(posts()).toEqual([["/api/incidentes/p2/fusionar", { idIncidenteDestino: "p1" }]]));
    expect(await screen.findByText("Incidente AC-PEND2-00002 fusionado con AC-PEND1-00001.")).toBeInTheDocument();
  });

  it("shows «Bandeja al día» with a link to the restrictions, and the empty duplicates", async () => {
    bandeja = [];
    mapa = [v1];
    duplicados = [];
    await abrirSala();
    expect(await screen.findByRole("heading", { name: "Bandeja al día" })).toBeInTheDocument();
    fireEvent.click(await screen.findByRole("button", { name: "Ver 1 restricción vigente" }));
    expect(within(pestanas()).getByRole("tab", { name: /^Validados/ })).toHaveAttribute("aria-selected", "true");
    expect(await screen.findByRole("listitem", { name: "AC-VALI1-00001" })).toBeInTheDocument();
    fireEvent.click(within(pestanas()).getByRole("tab", { name: /^Duplicados/ }));
    expect(await screen.findByRole("heading", { name: "Sin duplicados sugeridos" })).toBeInTheDocument();
    expect(screen.getByText("La agrupación compara reportes a menos de 400 m y 60 min entre sí.")).toBeInTheDocument();
  });

  it("says when there is no restriction in force", async () => {
    bandeja = [];
    mapa = [];
    await abrirSala();
    fireEvent.click(await screen.findByRole("button", { name: "Ver 0 restricciones vigentes" }));
    expect(await screen.findByRole("heading", { name: "Sin restricciones vigentes" })).toBeInTheDocument();
    expect(screen.getByText("Las restricciones aparecen acá cuando validás un reporte.")).toBeInTheDocument();
  });

  it("shows a skeleton while loading and an inline error with «Reintentar»", async () => {
    let soltar = () => {};
    bandejaEspera = new Promise((resolve) => { soltar = resolve; });
    bandejaStatus = 500;
    await abrirSala();
    expect(screen.getByLabelText("Cargando reportes")).toHaveAttribute("aria-busy", "true");
    soltar();
    const error = await screen.findByRole("alert");
    expect(error).toHaveTextContent("No pudimos leer la bandeja ahora.");
    bandejaEspera = null;
    bandejaStatus = 200;
    fireEvent.click(within(error).getByRole("button", { name: "Reintentar" }));
    expect(await tarjeta()).toBeInTheDocument();
    expect(screen.queryByText("No pudimos leer la bandeja ahora.")).not.toBeInTheDocument();
  });

  it("marks only the nearest measurable suggestion, breaks ties by ID, and preserves the operator's choice on refresh", async () => {
    const cerca = linea(120001);
    const lejos = { ...linea(120002), geometry: { type: "LineString", coordinates: [[-63.13, -17.78], [-63.12, -17.79]] } };
    detalles.p1 = {
      ...detallesBase.p1, tramosSugeridos: [120000, 120002, 120003, 120001],
      tramosSugeridosGeometria: { type: "FeatureCollection", features: [lejos, linea(120003), cerca] },
    };
    const { map, hub } = await abrirSala();
    const card = await tarjeta();
    const tramo = async (id: number) => within(card).findByRole("checkbox", { name: `Tramo ${id}` });
    expect(await tramo(120001)).toBeChecked();
    expect(await tramo(120000)).not.toBeChecked();
    expect(await tramo(120002)).not.toBeChecked();
    expect(await tramo(120003)).not.toBeChecked();
    await waitFor(() => expect(map.getSource("sala-tramos-elegidos").data.features.map((f: GeoJSON.Feature) => f.id)).toEqual([120001]));
    expect(map.getSource("sala-sugeridos").data.features.map((f: GeoJSON.Feature) => f.id)).toEqual([120002, 120003]);
    fireEvent.click(await tramo(120001));
    fireEvent.click(await tramo(120002));
    detalles.p1 = { ...detallesBase.p1, factorPenalizacion: 4000 };
    act(() => hub.emit("IncidenteValidado", { id: p1.id }));
    expect(await within(card).findByRole("button", { name: "Penalización ×4 P" })).toBeInTheDocument();
    expect(await tramo(120001)).not.toBeChecked();
    expect(await tramo(120002)).toBeChecked();
    tecla("v");
    fireEvent.click(screen.getByRole("button", { name: "Cerrar aviso" }));
    await waitFor(() => expect(posts()).toEqual([["/api/incidentes/p1/validar", { tramos: [120002] }]]));
  });

  it("does not silently default to a suggestion with unknown distance", async () => {
    detalles.p1 = { ...detallesBase.p1, tramosSugeridosGeometria: sinTramos };
    await abrirSala();
    const card = await tarjeta();
    expect(await within(card).findByRole("checkbox", { name: "Tramo 120001" })).not.toBeChecked();
    tecla("v");
    expect(within(card).getByRole("alert")).toHaveTextContent("Asociá al menos un tramo antes de validar.");
    expect(screen.queryByRole("button", { name: "Deshacer" })).not.toBeInTheDocument();
    expect(posts()).toEqual([]);
  });

  it.each([
    ["/api/incidentes/p1/foto", "image/png", "Foto adjunta · EXIF eliminado"],
    ["/api/incidentes/p1/foto", "image/webp", "Foto adjunta · EXIF eliminado"],
    ["/api/incidentes/p1/foto", "image/jpeg", "Foto adjunta · EXIF eliminado salvo la orientación"],
    ["/otro-archivo", "image/png", "Foto adjunta"],
    ["/api/incidentes/p1/foto", "image/gif", "Foto adjunta"],
  ])("labels loaded evidence according to the contract: %s %s", async (fotoUrl, tipo, texto) => {
    detalles.p1 = { ...detallesBase.p1, incidente: { ...p1, fotoUrl } };
    respuestaFoto = () => imagen(tipo);
    await abrirSala();
    const card = await tarjeta();
    expect(await within(card).findByText(texto)).toBeInTheDocument();
    expect(within(card).getByRole("img", { name: `Foto del reporte ${p1.codigoSeguimiento}` })).toBeInTheDocument();
    expect(within(card).getByText("Reporte ciudadano")).toBeInTheDocument();
    expect(within(card).queryByText(/Anónimo/i)).not.toBeInTheDocument();
  });

  it("blocks validation while the realtime connection is down", async () => {
    await abrirSala({ conectado: false });
    const card = await tarjeta();
    await within(card).findByRole("checkbox", { name: "Tramo 120001" });
    fireEvent.click(within(card).getByRole("button", { name: /^Validar/ }));
    expect(within(card).getByRole("alert")).toHaveTextContent("Sin conexión en tiempo real: reconectá antes de validar. No se guardó nada.");
    tecla("v");
    expect(posts()).toEqual([]);
  });

  it("also blocks validation while the hub is reconnecting", async () => {
    const { hub } = await abrirSala();
    const card = await tarjeta();
    await within(card).findByRole("checkbox", { name: "Tramo 120001" });
    act(() => hub.reconnecting?.());
    tecla("v");
    expect(await within(card).findByRole("alert")).toHaveTextContent("Sin conexión en tiempo real: reconectá antes de validar. No se guardó nada.");
    expect(posts()).toEqual([]);
  });
});
