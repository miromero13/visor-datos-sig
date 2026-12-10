import { act, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { MemoryRouter } from "react-router-dom";
import { afterEach, beforeAll, beforeEach, describe, expect, it, vi } from "vitest";
import { SalaDeSituacion } from "./SalaDeSituacion";
import { engine, resetEngine } from "@/test/maplibreMock";
import { resetSignalr, signalr } from "@/test/signalrMock";
import { alertaCoreMock, resetCore } from "@/test/alertaCoreMock";
import { cacheEnMemoria } from "@/Infrastructure/Storage/grafoCache";
import { SANTA_CRUZ_CENTER } from "@/Infrastructure/Maps/photon";
import { LIMITES_BOLIVIA, ZOOM_MINIMO_BOLIVIA } from "@/Infrastructure/Maps/mapServer";
import { CLAVE_TEMA } from "@/Presentation/Hooks/useTemaAlerta";
import type { AlertaCoreModule } from "@/Infrastructure/Engine/motorEscenarios";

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

const linea = (id: number, lon = -63.18): GeoJSON.Feature => ({ type: "Feature", id, geometry: { type: "LineString", coordinates: [[lon, -17.78], [lon + 0.01, -17.79]] }, properties: { idTramo: id } });
const TRAMOS_GRAFO = new Set([1, 2, 11, 12, 13, 120001]);
const grafoBytes = new TextEncoder().encode("grafo vigente");
let grafoSha = "";

const lluviaPublica = {
  nivel: "Naranja", alertaActiva: true, aplicaA: "AguaDrenaje", mensaje: "Alerta Naranja por lluvia.", lluviaObservadaMm: 8, precipitacionMm: 52, precipitacionMaxHorariaMm: 14,
  umbralMm: 45, fuenteUmbral: "Fuente de prueba", fuente: "Open-Meteo", fechaPronostico: null, vigenteDesde: null, vigenteHasta: null, desactualizado: false, atribucion: "Open-Meteo (CC BY 4.0)",
};
let bandeja: unknown[] = [];
let restriccionesStatus = 200;
let entidades: { status: number; items: unknown[] } = { status: 200, items: [] };
let accionStatus = 200;
let sinRemapear: unknown[] = [];
let revalidarStatus = 200;
const fetchMock = vi.fn(async (input: string, init?: RequestInit) => {
  const url = String(input);
  const method = init?.method ?? "GET";
  // S30 C5, C6, C7 (T58): history, timeline and crews on shift; empty unless a test sets them.
  if (url.startsWith("/api/sala/eventos")) return json(200, { data: { items: [] }, meta: {} });
  if (url === "/api/cuadrillas/en-turno") return json(200, { data: { items: [] }, meta: {} });
  if (url.startsWith("/api/sala/linea-tiempo")) return json(200, { data: { desde: "2026-12-09T08:00:00Z", hasta: "2026-12-09T14:00:00Z", cubetas: [], incidentes: [], restricciones: [], lluviaObservada: [] } });
  if (url === "/api/public/tipos-incidente") return json(200, { data: catalogo });
  if (url === "/api/public/clima/alerta") return json(200, { data: lluviaPublica });
  if (url.startsWith("/api/incidentes?") && url.includes("pageSize=200")) return json(200, { data: { items: [p1, v1], total: 2, page: 1, pageSize: 200, restriccionesSinRemapear: 1 } });
  if (url.startsWith("/api/incidentes?")) return json(200, { data: { items: bandeja, total: bandeja.length, page: 1, pageSize: 50, restriccionesSinRemapear: 1 } });
  if (url.startsWith("/api/restricciones/vigentes"))
    return restriccionesStatus === 200
      ? json(200, { data: { restricciones: [
        { idTramo: 1, tipo: "Bloqueo", factor: null, desde: "", hasta: null, geometria: linea(1).geometry },
        { idTramo: 2, tipo: "Penalizacion", factor: 1500, desde: "", hasta: null, geometria: linea(2, -63.17).geometry },
        { idTramo: 3, tipo: "Bloqueo", factor: null, desde: "", hasta: null, geometria: null },
      ] } })
      : json(restriccionesStatus, { detail: "sin grafo" });
  if (url === "/api/restricciones/sin-remapear") return restriccionesStatus === 200 ? json(200, { data: { idInstantanea: 2, restricciones: sinRemapear } }) : json(restriccionesStatus, {});
  if (url.startsWith("/api/tramos?ids=")) {
    const ids = new URL(url, "http://x").searchParams.get("ids")!.split(",").map(Number);
    return json(200, { data: { type: "FeatureCollection", idInstantanea: 2, features: ids.filter((id) => TRAMOS_GRAFO.has(id)).map((id) => linea(id)), desconocidos: ids.filter((id) => !TRAMOS_GRAFO.has(id)) } });
  }
  if (method === "POST" && url === "/api/restricciones/9/revalidar") {
    if (revalidarStatus !== 200) return json(revalidarStatus, { detail: "La restricción no existe o ya no está pendiente de re-validar." });
    sinRemapear = [];
    return json(200, { data: { restriccion: { idRestriccion: 9, activa: false }, nuevas: [] } });
  }
  if (url === "/api/grafo/vigente") return json(200, { data: { idArchivoGrafo: 7, idInstantanea: 2, versionFormato: 1, versionMotor: "0.1.0", sha256: grafoSha, tamanoBytes: grafoBytes.length, fechaInstantaneaOsm: null, fechaGeneracion: "2026-12-08T10:00:00Z" } });
  if (url === "/api/grafo/vigente/archivo") return new Response(grafoBytes.slice(), { status: 200 });
  if (url === "/api/incidentes/p1") return json(200, { data: { incidente: p1, tramosSugeridos: [120001], tramosSugeridosGeometria: { type: "FeatureCollection", features: [linea(120001)] }, sugerenciaFusion: sugerencia, restricciones: [] } });
  if (url === "/api/incidentes/v1") return json(200, { data: { incidente: v1, tramosSugeridos: [], tramosSugeridosGeometria: { type: "FeatureCollection", features: [] }, sugerenciaFusion: null, restricciones: [{ idRestriccion: 4, idTramo: 1, idInstantanea: 2, tipo: "Bloqueo", factor: null, desde: "", hasta: "2026-12-10T02:00:00Z", activa: true }] } });
  if (url === "/api/incidentes/p1/foto") return new Response(new Blob(["jpeg"], { type: "image/jpeg" }), { status: 200 });
  if (url === "/api/entidades/activas") return entidades.status === 200 ? json(200, { data: { items: entidades.items } }) : json(entidades.status, {});
  if (method === "POST" && url.startsWith("/api/incidentes/")) {
    return accionStatus === 200 ? json(200, { data: { incidente: p1, restricciones: [] } }) : json(accionStatus, { detail: "El incidente cambió mientras lo revisabas. Actualizá la bandeja y volvé a intentar." });
  }
  return json(404, {});
});
const posts = () => fetchMock.mock.calls.filter(([, init]) => init?.method === "POST").map(([url, init]) => [String(url), JSON.parse(String(init!.body))]);
const bandejaCalls = () => fetchMock.mock.calls.filter(([url]) => String(url).startsWith("/api/incidentes?") && !String(url).includes("pageSize=200")).length;

const cuenta = (roles: string[]) => ({ id: "c1", email: "luis@example.com", nombre: "Luis", roles, estado: "Activa", vinculadaLocal: true });

const dependenciasMotor = () => ({ cargarMotor: async () => alertaCoreMock as unknown as AlertaCoreModule, cache: cacheEnMemoria() });

async function abrirSala(roles = ["Ciudadano", "Validador"]) {
  render(<MemoryRouter><SalaDeSituacion cuenta={cuenta(roles)} dependenciasMotor={dependenciasMotor()}><p>Caja de la cuenta</p></SalaDeSituacion></MemoryRouter>);
  await waitFor(() => expect(engine.maps).toHaveLength(1));
  const map = engine.maps[0];
  await act(async () => { map.emit("style.load"); map.emit("load"); });
  await waitFor(() => expect(signalr.connections).toHaveLength(1));
  return { map, hub: signalr.connections[0] };
}

/** Waits until the inbox queue lists the report (its code is also on the active card, T53). */
async function enCola(codigo: string) {
  return within(await screen.findByRole("list", { name: "Bandeja de incidentes" })).findByText(codigo);
}

async function abrirIncidente(codigo: string) {
  const lista = await screen.findByRole("list", { name: "Bandeja de incidentes" });
  fireEvent.click(await within(lista).findByRole("button", { name: new RegExp(codigo) }));
  return screen.findByRole("article", { name: `Incidente ${codigo}` });
}

const restriccion9 = { idRestriccion: 9, idTramo: 550001, idInstantanea: 1, tipo: "Bloqueo", factor: null, desde: "", hasta: null, incidente: { id: "v1", codigoSeguimiento: "AC-VALI1-00001", estado: "Validado", tipo: "Calle anegada", lat: -17.78, lon: -63.18 } };

beforeEach(async () => {
  resetEngine();
  resetSignalr();
  resetCore();
  fetchMock.mockClear();
  grafoSha ||= Array.from(new Uint8Array(await crypto.subtle.digest("SHA-256", grafoBytes)), (b) => b.toString(16).padStart(2, "0")).join("");
  sinRemapear = [restriccion9];
  revalidarStatus = 200;
  bandeja = [p1];
  restriccionesStatus = 200;
  entidades = { status: 200, items: [] };
  accionStatus = 200;
  vi.stubGlobal("fetch", fetchMock);
  vi.stubGlobal("URL", Object.assign(URL, { createObjectURL: vi.fn(() => "blob:foto-p1"), revokeObjectURL: vi.fn() }));
  window.localStorage.setItem(CLAVE_TEMA, "dark");
});
afterEach(() => {
  vi.unstubAllEnvs();
  window.localStorage.clear();
});

describe("Sala de situación (PT-21)", () => {
  it("shows the live inbox, the map of pending and active incidents, and the restrictions to review", async () => {
    const { map } = await abrirSala();
    expect(screen.getByRole("heading", { level: 1, name: "Sala de situación" })).toBeInTheDocument();
    const lista = await screen.findByRole("list", { name: "Bandeja de incidentes" });
    await waitFor(() => expect(within(lista).getAllByRole("listitem")).toHaveLength(1));
    expect(within(lista).getByText("AC-PEND1-00001")).toBeInTheDocument();
    expect(fetchMock.mock.calls.map(([url]) => String(url))).toContain("/api/incidentes?estado=Pendiente&orden=prioridad&page=1&pageSize=50");
    expect(signalr.urls[0]).toEqual({ url: "/hubs/operacion", options: { withCredentials: true } });
    // T58: the hub indicator of design 01 («En vivo · HH:MM:SS»).
    await waitFor(() => expect(screen.getAllByRole("status").find((el) => el.hasAttribute("data-estado"))).toHaveTextContent(/^En vivo · \d\d:\d\d:\d\d$/));
    await waitFor(() => expect(map.getSource("sala-incidentes-simbolos")?.data.features).toHaveLength(2));
    // D14: «Restricciones» lives on the «Validados» tab.
    fireEvent.click(screen.getByRole("tab", { name: /Validados/ }));
    expect(await screen.findByText(/Tramos con restricción vigente: 3 \(Bloqueo 2 · Penalización 1\)/)).toBeInTheDocument();
    const alerta = screen.getByRole("alert");
    expect(alerta).toHaveTextContent("1 restricción no se pudo re-mapear a la red vial nueva. El ruteo no las aplica.");
    expect(within(alerta).getByText("550001")).toBeInTheDocument();
    fireEvent.click(within(alerta).getByRole("button", { name: "Abrir AC-VALI1-00001" }));
    expect(await screen.findByRole("article", { name: "Incidente AC-VALI1-00001" })).toBeInTheDocument();
    expect(screen.getByText("Caja de la cuenta")).toBeInTheDocument();
  });

  it("adds a report pushed by the hub at once and announces it", async () => {
    const { map, hub } = await abrirSala();
    await enCola("AC-PEND1-00001");
    const nuevo = incidente("n1", "AC-NUEVO-00001", "Pendiente");
    act(() => hub.emit("IncidenteReportado", { incidente: nuevo, sugerenciaFusion: null }));
    const lista = screen.getByRole("list", { name: "Bandeja de incidentes" });
    // D8: with priority order active, live arrivals wait at the end until the priority reload.
    expect(within(lista).getAllByRole("listitem")[1]).toHaveTextContent("AC-NUEVO-00001");
    expect(within(lista).getAllByRole("listitem")[1]).toHaveTextContent("Nuevo");
    expect(screen.getByText("Nuevo reporte: Calle anegada (AC-NUEVO-00001).")).toBeInTheDocument();
    await waitFor(() => expect(map.getSource("sala-incidentes-simbolos").data.features.map((f: { id: string }) => f.id)).toContain("n1"));
  });

  it("reloads the lists after a state change pushed by the hub", async () => {
    const { hub } = await abrirSala();
    await enCola("AC-PEND1-00001");
    const antes = bandejaCalls();
    act(() => hub.emit("IncidenteEstadoCambiado", { id: "p1", estadoAnterior: "Pendiente", estado: "Rechazado" }));
    await waitFor(() => expect(bandejaCalls()).toBe(antes + 1));
  });

  // T53: the validation form became the active report card of design 01 (duration chips instead of free hours).
  it("validates with the photo, the suggested segment and an adjusted duration", async () => {
    await abrirSala();
    const detalle = await abrirIncidente("AC-PEND1-00001");
    expect(await within(detalle).findByRole("img", { name: "Foto del reporte AC-PEND1-00001" })).toHaveAttribute("src", "blob:foto-p1");
    expect(within(detalle).getByText("“Agua hasta la rodilla”")).toBeInTheDocument();
    expect(await within(detalle).findByRole("checkbox", { name: "Tramo 120001" })).toBeChecked();
    expect(within(detalle).getByRole("button", { name: "12 h 3" })).toHaveAttribute("aria-pressed", "true");
    expect(within(detalle).getByRole("button", { name: "Al resolver 4" })).toBeDisabled();
    fireEvent.click(within(detalle).getByRole("button", { name: "6 h 2" }));
    const antes = bandejaCalls();
    fireEvent.click(within(detalle).getByRole("button", { name: /^Validar/ }));
    // D2 (T58): nothing leaves during the 8 s of «Deshacer»; closing the notice sends it at once.
    expect(screen.getByText("AC-PEND1-00001 validado con Bloqueo en 1 tramo. Se envía en 8 s; podés deshacerlo.")).toBeInTheDocument();
    expect(posts()).toEqual([]);
    fireEvent.click(screen.getByRole("button", { name: "Cerrar aviso" }));
    expect(await screen.findByText("Incidente AC-PEND1-00001 validado y publicado.")).toBeInTheDocument();
    expect(posts()).toEqual([["/api/incidentes/p1/validar", { vigenciaHoras: 6, tramos: [120001] }]]);
    await waitFor(() => expect(bandejaCalls()).toBeGreaterThan(antes));
  });

  it("sends the corrected type without segments and offers 'hasta resolver' only where the type allows it", async () => {
    await abrirSala();
    const detalle = await abrirIncidente("AC-PEND1-00001");
    await within(detalle).findByRole("checkbox", { name: "Tramo 120001" });
    fireEvent.click(within(detalle).getByRole("button", { name: "Corregir tipo" }));
    fireEvent.change(within(detalle).getByRole("combobox", { name: "Tipo de incidente" }), { target: { value: "4" } });
    fireEvent.click(within(detalle).getByRole("button", { name: "Al resolver 4" }));
    expect(within(detalle).queryByRole("checkbox", { name: "Tramo 120001" })).not.toBeInTheDocument();
    fireEvent.click(within(detalle).getByRole("button", { name: /^Validar/ }));
    fireEvent.click(screen.getByRole("button", { name: "Cerrar aviso" }));
    await waitFor(() => expect(posts()).toEqual([["/api/incidentes/p1/validar", { idTipo: 4, hastaResolver: true }]]));
  });

  it("validates with the type default and shows the API message on 409", async () => {
    accionStatus = 409;
    await abrirSala();
    const detalle = await abrirIncidente("AC-PEND1-00001");
    await within(detalle).findByRole("checkbox", { name: "Tramo 120001" });
    fireEvent.click(within(detalle).getByRole("button", { name: "Corregir tipo" }));
    fireEvent.change(within(detalle).getByRole("combobox", { name: "Tipo de incidente" }), { target: { value: "7" } });
    expect(within(detalle).getByText("Este tipo no crea restricciones de ruteo.")).toBeInTheDocument();
    fireEvent.click(within(detalle).getByRole("button", { name: /^Validar/ }));
    fireEvent.click(screen.getByRole("button", { name: "Cerrar aviso" }));
    // D2 (T58): the failure arrives after the delay; the report comes back on its card with the inline error.
    const deNuevo = await screen.findByRole("article", { name: "Incidente AC-PEND1-00001" });
    expect(await within(deNuevo).findByRole("alert")).toHaveTextContent("El incidente cambió mientras lo revisabas. Actualizá la bandeja y volvé a intentar.");
    expect(posts()).toEqual([["/api/incidentes/p1/validar", { idTipo: 7 }]]);
  });

  // T53: the free-text reason became the three reasons of design 01.
  it("merges with the suggested report and rejects with a reason", async () => {
    await abrirSala();
    const detalle = await abrirIncidente("AC-PEND1-00001");
    expect(await within(detalle).findByText(/a 35 m/)).toBeInTheDocument();
    fireEvent.click(within(detalle).getByRole("button", { name: "Fusionar F" }));
    fireEvent.click(screen.getByRole("button", { name: "Cerrar aviso" }));
    await screen.findByText("Incidente AC-PEND1-00001 fusionado con AC-PREV0-00001.");
    // The test inbox still lists the report after the reload: it comes back on a new card.
    const otra = await screen.findByRole("article", { name: "Incidente AC-PEND1-00001" });
    fireEvent.click(within(otra).getByRole("button", { name: "Rechazar R" }));
    fireEvent.click(within(otra).getByRole("button", { name: "Fuera de zona" }));
    fireEvent.click(screen.getByRole("button", { name: "Cerrar aviso" }));
    await screen.findByText("Incidente AC-PEND1-00001 rechazado.");
    expect(posts()).toEqual([["/api/incidentes/p1/fusionar", { idIncidenteDestino: "p0" }], ["/api/incidentes/p1/rechazar", { motivo: "Fuera de zona" }]]);
  });

  const entidadesDePrueba = [
    { idEntidad: 2, nombre: "Entidad de prueba", canalOficialUrl: null, canalOficialTexto: null, verificado: false },
    { idEntidad: 5, nombre: "Otra entidad", canalOficialUrl: "https://example.org", canalOficialTexto: "Web", verificado: true },
  ];

  it.each([["Validador"], ["Administrador"]])("lets a %s derive to an active entity from /api/entidades/activas", async (rol) => {
    entidades = { status: 200, items: entidadesDePrueba };
    bandeja = [v1];
    await abrirSala([rol]);
    const detalle = await abrirIncidente("AC-VALI1-00001");
    const form = await within(detalle).findByRole("form", { name: "Derivar" });
    const select = within(form).getByRole("combobox", { name: "Entidad responsable" });
    expect(within(select).getAllByRole("option").map((o) => o.textContent)).toEqual(["Elegí una entidad", "Entidad de prueba (sin verificar)", "Otra entidad"]);
    expect(within(detalle).queryByText(/Solo una persona administradora/)).not.toBeInTheDocument();
    expect(fetchMock.mock.calls.map(([url]) => String(url))).not.toContain("/api/admin/entidades");
    fireEvent.change(select, { target: { value: "2" } });
    fireEvent.click(within(form).getByRole("button", { name: "Derivar" }));
    await waitFor(() => expect(posts()).toEqual([["/api/incidentes/v1/derivar", { idEntidad: 2 }]]));
  });

  it("says an administrator must load the entities when there is none active", async () => {
    entidades = { status: 200, items: [] };
    bandeja = [v1];
    await abrirSala();
    const detalle = await abrirIncidente("AC-VALI1-00001");
    expect(await within(detalle).findByText("Todavía no hay entidades responsables cargadas. Una persona administradora tiene que cargarlas con su canal oficial.")).toBeInTheDocument();
    expect(within(detalle).queryByRole("form", { name: "Derivar" })).not.toBeInTheDocument();
    expect(within(detalle).getByText(/Bloqueo · tramo/)).toHaveTextContent("Bloqueo · tramo 1 · hasta 09/12/2026 22:00");
  });

  it("tells the person when their role cannot list the entities (403)", async () => {
    entidades = { status: 403, items: [] };
    bandeja = [v1];
    await abrirSala();
    const detalle = await abrirIncidente("AC-VALI1-00001");
    expect(await within(detalle).findByText("Tu rol no tiene permiso para ver las entidades responsables. Pedile a una persona administradora que revise tus roles.")).toBeInTheDocument();
    expect(within(detalle).queryByRole("form", { name: "Derivar" })).not.toBeInTheDocument();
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
    await waitFor(() => expect(map.getSource("sala-incidentes-simbolos")?.data.features).toHaveLength(2));
    map.hits = [{ properties: { id: "v1" } }];
    act(() => map.emit("click", { lngLat: { lat: -17.78, lng: -63.18 }, point: { x: 10, y: 10 } }));
    expect(await screen.findByRole("article", { name: "Incidente AC-VALI1-00001" })).toBeInTheDocument();
  });

  it("says honestly when there is nothing pending and no road graph loaded", async () => {
    bandeja = [];
    restriccionesStatus = 503;
    await abrirSala();
    expect(await screen.findByRole("heading", { name: "Bandeja al día" })).toBeInTheDocument();
    expect(screen.getByText("No hay reportes pendientes. Los nuevos reportes llegan acá en tiempo real.")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("tab", { name: /Validados/ }));
    expect(await screen.findByText("El ruteo todavía no tiene un grafo vial cargado: no hay restricciones que revisar.")).toBeInTheDocument();
  });

  it("draws active restrictions as lines, blocked and penalized apart, instead of marking the incident point", async () => {
    const { map } = await abrirSala();
    await waitFor(() => expect(map.getSource("sala-restricciones")?.data.features).toHaveLength(2));
    expect(fetchMock.mock.calls.map(([url]) => String(url))).toContain("/api/restricciones/vigentes?geometria=1");
    const fuente = map.getSource("sala-restricciones").data;
    expect(fuente.features.map((f: GeoJSON.Feature) => [f.geometry.type, f.properties!.idTramo, f.properties!.tipo])).toEqual([["LineString", 1, "Bloqueo"], ["LineString", 2, "Penalizacion"]]);
    const capa = map.getLayer("sala-restricciones-line");
    expect(capa.type).toBe("line");
    expect(JSON.stringify(capa.paint["line-color"])).toContain("#ff6b6b");
    expect(JSON.stringify(capa.paint["line-color"])).toContain("#f59e0b");
    expect(map.getLayer("sala-restricciones-penalizadas-line").paint["line-dasharray"]).toBeDefined();
    expect(map.getLayer("sala-restricciones-penalizadas-line").filter).toEqual(["==", ["get", "tipo"], "Penalizacion"]);
    expect(map.getLayer("sala-restricciones-line").filter).toEqual(["==", ["get", "tipo"], "Bloqueo"]);
    await waitFor(() => expect(map.getSource("sala-incidentes-simbolos")?.data.features).toHaveLength(2));
    for (const f of map.getSource("sala-incidentes-simbolos").data.features) expect(f.properties).not.toHaveProperty("restringe");
    // T58: the symbol of design 01 depends on the type (shape) and the state (fill) only, never on the restriction.
    expect(map.getSource("sala-incidentes-simbolos").data.features.map((f: GeoJSON.Feature) => [f.id, f.properties!.forma, f.properties!.variante])).toEqual([["p1", "circulo", "pendiente"], ["v1", "circulo", "validado"]]);
    const leyenda = screen.getByRole("list", { name: "Leyenda del mapa" });
    expect(within(leyenda).getByText("Tramo bloqueado")).toBeInTheDocument();
    expect(within(leyenda).getByText("Tramo penalizado")).toBeInTheDocument();
    expect(within(leyenda).queryByText("Con restricción de ruteo")).not.toBeInTheDocument();
    fireEvent.click(screen.getByRole("tab", { name: /Validados/ }));
    expect(screen.getByText(/1 tramo sin geometría en la red vial vigente/)).toBeInTheDocument();
  });

  it("draws the suggested segments of the open incident and clears them for another one", async () => {
    bandeja = [p1, v1];
    const { map } = await abrirSala();
    await abrirIncidente("AC-PEND1-00001");
    await waitFor(() => expect(map.getSource("sala-tramos-elegidos")?.data.features.map((f: GeoJSON.Feature) => f.id)).toEqual([120001]));
    expect(map.getLayer("sala-tramos-elegidos-line").type).toBe("line");
    await abrirIncidente("AC-VALI1-00001");
    await waitFor(() => expect(map.getSource("sala-tramos-elegidos").data.features).toEqual([]));
  });

  it("lets a validator give an un-remapped restriction up as expired", async () => {
    await abrirSala();
    fireEvent.click(screen.getByRole("tab", { name: /Validados/ }));
    const lista = await screen.findByRole("list", { name: "Restricciones sin re-mapear" });
    fireEvent.click(within(lista).getByRole("button", { name: "Dar por vencida la restricción del tramo 550001" }));
    expect(posts()).toEqual([]);
    fireEvent.click(within(lista).getByRole("button", { name: "Sí, dar por vencida" }));
    expect(await screen.findByText("La restricción del tramo 550001 quedó dada de baja.")).toBeInTheDocument();
    expect(posts()).toEqual([["/api/restricciones/9/revalidar", { accion: "expirar" }]]);
    await waitFor(() => expect(screen.queryByRole("list", { name: "Restricciones sin re-mapear" })).not.toBeInTheDocument());
  });

  it("shows the API message when the restriction was already re-validated", async () => {
    revalidarStatus = 404;
    await abrirSala();
    fireEvent.click(screen.getByRole("tab", { name: /Validados/ }));
    const lista = await screen.findByRole("list", { name: "Restricciones sin re-mapear" });
    fireEvent.click(within(lista).getByRole("button", { name: "Dar por vencida la restricción del tramo 550001" }));
    fireEvent.click(within(lista).getByRole("button", { name: "Sí, dar por vencida" }));
    expect(await within(lista).findByRole("alert")).toHaveTextContent("La restricción no existe o ya no está pendiente de re-validar.");
  });

  it("re-maps a restriction to segments typed by id, telling which ones the current network does not have", async () => {
    const { map } = await abrirSala();
    fireEvent.click(screen.getByRole("tab", { name: /Validados/ }));
    const lista = await screen.findByRole("list", { name: "Restricciones sin re-mapear" });
    fireEvent.click(within(lista).getByRole("button", { name: "Re-mapear la restricción del tramo 550001" }));
    const form = await screen.findByRole("form", { name: "Re-mapear la restricción del tramo 550001" });
    expect(await within(form).findByText("El tramo 550001 ya no está en la red vial vigente.")).toBeInTheDocument();
    expect(within(form).getByRole("button", { name: "Re-mapear" })).toBeDisabled();
    fireEvent.change(within(form).getByLabelText("ID de tramo"), { target: { value: "999, 120001" } });
    fireEvent.click(within(form).getByRole("button", { name: "Agregar" }));
    expect(await within(form).findByText("Estos tramos no están en la red vial vigente: 999.")).toBeInTheDocument();
    expect(await within(form).findByRole("checkbox", { name: "Tramo 120001" })).toBeChecked();
    expect(within(form).queryByRole("checkbox", { name: "Tramo 999" })).not.toBeInTheDocument();
    await waitFor(() => expect(map.getSource("sala-remapeo")?.data.features.map((f: GeoJSON.Feature) => f.id)).toEqual([120001]));
    fireEvent.click(within(form).getByRole("button", { name: "Re-mapear" }));
    expect(await screen.findByText("La restricción pasó a 1 tramo de la red vial vigente.")).toBeInTheDocument();
    expect(posts()).toEqual([["/api/restricciones/9/revalidar", { accion: "remapear", tramos: [120001] }]]);
    await waitFor(() => expect(screen.queryByRole("form", { name: /Re-mapear la restricción/ })).not.toBeInTheDocument());
    expect(map.getSource("sala-remapeo").data.features).toEqual([]);
  });

  it("re-maps by accepting the segment nearest to the incident and picking another one on the map", async () => {
    const { map } = await abrirSala();
    fireEvent.click(screen.getByRole("tab", { name: /Validados/ }));
    const lista = await screen.findByRole("list", { name: "Restricciones sin re-mapear" });
    fireEvent.click(within(lista).getByRole("button", { name: "Re-mapear la restricción del tramo 550001" }));
    const form = await screen.findByRole("form", { name: "Re-mapear la restricción del tramo 550001" });
    fireEvent.click(within(form).getByRole("button", { name: "Elegir en el mapa" }));
    expect(await within(form).findByText("Sugerido: tramo 11, a 12 m del incidente.")).toBeInTheDocument();
    fireEvent.click(within(form).getByRole("button", { name: "Aceptar sugerencia" }));
    expect(await within(form).findByRole("checkbox", { name: "Tramo 11" })).toBeChecked();
    expect(screen.getByText("Tocá el mapa para marcar o desmarcar tramos.")).toBeInTheDocument();
    act(() => map.emit("click", { lngLat: { lat: -17.77, lng: -63.16 }, point: { x: 5, y: 5 } }));
    expect(await within(form).findByRole("checkbox", { name: "Tramo 13" })).toBeChecked();
    // The tap picked a segment; it did not open an incident (the pending report stays on its card, T53).
    expect(screen.queryByRole("region", { name: "Detalle del incidente" })).not.toBeInTheDocument();
    fireEvent.click(within(form).getByRole("button", { name: "Re-mapear" }));
    await screen.findByText("La restricción pasó a 2 tramos de la red vial vigente.");
    expect(posts()).toEqual([["/api/restricciones/9/revalidar", { accion: "remapear", tramos: [11, 13] }]]);
  });

  it("closes the re-mapping when someone else re-validates the restriction (hub)", async () => {
    const { hub } = await abrirSala();
    fireEvent.click(screen.getByRole("tab", { name: /Validados/ }));
    const lista = await screen.findByRole("list", { name: "Restricciones sin re-mapear" });
    fireEvent.click(within(lista).getByRole("button", { name: "Re-mapear la restricción del tramo 550001" }));
    await screen.findByRole("form", { name: "Re-mapear la restricción del tramo 550001" });
    sinRemapear = [];
    act(() => hub.emit("RestriccionLevantada", { idIncidente: "v1", idsRestriccion: [9] }));
    expect(await screen.findByText("Otra persona ya re-validó la restricción del tramo 550001.")).toBeInTheDocument();
    expect(screen.queryByRole("form", { name: /Re-mapear la restricción/ })).not.toBeInTheDocument();
  });

  it("does not offer re-validation to a crew member", async () => {
    await abrirSala(["Cuadrilla"]);
    fireEvent.click(screen.getByRole("tab", { name: /Validados/ }));
    const lista = await screen.findByRole("list", { name: "Restricciones sin re-mapear" });
    expect(within(lista).queryByRole("button", { name: /Re-mapear/ })).not.toBeInTheDocument();
    expect(within(lista).queryByRole("button", { name: /Dar por vencida/ })).not.toBeInTheDocument();
    expect(screen.getByText("Re-mapearlas o darlas por vencidas es tarea de las personas validadoras.")).toBeInTheDocument();
  });
});

describe("Sala de situación: mapa a pantalla completa y paneles flotantes (T41a, S15, S17)", () => {
  it("draws the map with the map server's dark style", async () => {
    const { map } = await abrirSala();
    expect(map.options.style).toBe("https://maps.devhooh.com/styles/dark.json");
    expect(screen.getByRole("region", { name: "Mapa de incidentes pendientes y activos" })).toBeInTheDocument();
  });

  it("centres the camera in the visible area between the floating panels", async () => {
    render(<MemoryRouter><SalaDeSituacion cuenta={cuenta(["Validador"])} dependenciasMotor={dependenciasMotor()} /></MemoryRouter>);
    await waitFor(() => expect(engine.maps).toHaveLength(1));
    const map = engine.maps[0] as typeof engine.maps[0] & { setPadding: ReturnType<typeof vi.fn> };
    map.setPadding = vi.fn();
    await act(async () => { map.emit("style.load"); map.emit("load"); });
    await waitFor(() => expect(map.setPadding).toHaveBeenCalledWith({ left: 392, right: 352, top: 84, bottom: 76 }));
  });

  // T53: a pending report opens on the active card of «Bandeja de reportes»; other incidents open the detail on top.
  it("shows the selected incident on top of the left panel and closes it with «Cerrar detalle»", async () => {
    bandeja = [p1, v1];
    await abrirSala();
    const panel = screen.getByRole("region", { name: "Bandeja de reportes" });
    expect(within(panel).getByRole("article", { name: "Incidente AC-PEND1-00001" })).toBeInTheDocument();
    expect(within(panel).queryByRole("region", { name: "Detalle del incidente" })).not.toBeInTheDocument();
    await abrirIncidente("AC-VALI1-00001");
    const detalle = within(panel).getByRole("region", { name: "Detalle del incidente" });
    expect(within(detalle).getByRole("article", { name: "Incidente AC-VALI1-00001" })).toBeInTheDocument();
    expect(within(panel).queryByRole("article", { name: "Incidente AC-PEND1-00001" })).not.toBeInTheDocument();
    expect(within(panel).getByRole("heading", { name: "En cola · 2 pendientes" })).toBeInTheDocument();
    expect(within(panel).getByRole("list", { name: "Bandeja de incidentes" })).toBeInTheDocument();
    fireEvent.click(within(detalle).getByRole("button", { name: "Cerrar detalle" }));
    expect(screen.queryByRole("region", { name: "Detalle del incidente" })).not.toBeInTheDocument();
    expect(screen.queryByRole("article", { name: "Incidente AC-VALI1-00001" })).not.toBeInTheDocument();
    expect(within(panel).getByRole("article", { name: "Incidente AC-PEND1-00001" })).toBeInTheDocument();
  });

  // D3 (T58): «Lluvia» moved to the forecast popover of the island («Revisar órdenes preventivas», prioritized list).
  it("shows the public rain state in the top island and opens the forecast with the rain actions for a reviewer", async () => {
    await abrirSala();
    expect(await screen.findByText("Alerta naranja")).toBeInTheDocument();
    const pronostico = screen.getByRole("button", { name: "Ver pronóstico" });
    fireEvent.click(pronostico);
    expect(pronostico).toHaveAttribute("aria-expanded", "true");
    const popover = await screen.findByRole("region", { name: "Pronóstico horario de lluvia" });
    expect(within(popover).getByRole("button", { name: "Revisar órdenes preventivas" })).toBeInTheDocument();
    fireEvent.click(within(popover).getByRole("button", { name: "Ver la lista priorizada" }));
    expect(screen.getByRole("heading", { name: "Lluvia: elementos priorizados" })).toBeInTheDocument();
    expect(screen.queryByRole("tablist", { name: "Vistas de la Sala" })).not.toBeInTheDocument();
  });

  it("does not offer the rain actions to a crew member", async () => {
    await abrirSala(["Cuadrilla"]);
    expect(await screen.findByText("Alerta naranja")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Ver lluvia" })).not.toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Ver pronóstico" }));
    const popover = await screen.findByRole("region", { name: "Pronóstico horario de lluvia" });
    expect(within(popover).queryByRole("button", { name: "Revisar órdenes preventivas" })).not.toBeInTheDocument();
    expect(within(popover).queryByRole("button", { name: "Ver la lista priorizada" })).not.toBeInTheDocument();
  });

  it("zooms in, out and back to Santa Cruz with the floating map controls", async () => {
    const { map } = await abrirSala();
    fireEvent.click(screen.getByRole("button", { name: "Acercar" }));
    expect(map.zoomIn).toHaveBeenCalledTimes(1);
    fireEvent.click(screen.getByRole("button", { name: "Alejar" }));
    expect(map.zoomOut).toHaveBeenCalledTimes(1);
    fireEvent.click(screen.getByRole("button", { name: "Volver a Santa Cruz" }));
    expect(map.easeTo).toHaveBeenCalledWith({ center: [SANTA_CRUZ_CENTER.lon, SANTA_CRUZ_CENTER.lat], zoom: 12 });
  });

  it("announces the location problems of the map controls in the Sala live status", async () => {
    await abrirSala();
    Object.defineProperty(navigator, "geolocation", {
      configurable: true,
      value: { getCurrentPosition: (_ok: unknown, error: (e: { code: number }) => void) => error({ code: 1 }) },
    });
    try {
      fireEvent.click(within(screen.getByRole("group", { name: "Controles del mapa" })).getByRole("button", { name: "Mi ubicación" }));
    } finally {
      Reflect.deleteProperty(navigator, "geolocation");
    }
    expect(await screen.findByText("Permití la ubicación en tu navegador para usar este botón.")).toHaveAttribute("role", "status");
  });

  it("keeps the map controls disabled until the map exists", async () => {
    render(<MemoryRouter><SalaDeSituacion cuenta={cuenta(["Validador"])} dependenciasMotor={dependenciasMotor()} /></MemoryRouter>);
    await waitFor(() => expect(engine.maps).toHaveLength(1));
    expect(screen.getByRole("button", { name: "Acercar" })).toBeDisabled();
    expect(screen.getByRole("button", { name: "Alejar" })).toBeDisabled();
    expect(screen.getByRole("button", { name: "Volver a Santa Cruz" })).toBeDisabled();
  });

  it("announces in a floating live status and keeps the legend and the events slot", async () => {
    const { hub } = await abrirSala();
    await enCola("AC-PEND1-00001");
    act(() => hub.emit("IncidenteReportado", { incidente: incidente("n1", "AC-NUEVO-00001", "Pendiente"), sugerenciaFusion: null }));
    const anuncio = screen.getAllByRole("status").find((el) => el.textContent === "Nuevo reporte: Calle anegada (AC-NUEVO-00001).");
    expect(anuncio).toHaveAttribute("aria-live", "polite");
    const leyenda = screen.getByRole("list", { name: "Leyenda del mapa" });
    // T58 symbols; T66: one line with one pill per active layer (reports, restrictions, crews).
    expect(within(leyenda).getAllByRole("listitem").map((li) => [...li.querySelectorAll("[data-entrada]")].map((e) => e.textContent))).toEqual([
      ["Pendiente", "Validado", "Derivado", "○ anegada □ sumidero ◇ canal △ bloqueada"],
      ["Tramo bloqueado", "Tramo penalizado", "Tramo sugerido o elegido"],
      ["Cuadrilla en turno", "Cuadrilla sin conexión", "Orden de cuadrilla abierta", "Orden observada: necesita atención", "Punto GPS de una ejecución"],
    ]);
    expect(leyenda.className).toContain("flex-nowrap");
    expect(screen.getByRole("complementary", { name: "Panel de eventos" })).toBeInTheDocument();
  });

  it("switches the mobile sheet between the inbox and the events", async () => {
    await abrirSala();
    const bandeja = screen.getByRole("button", { name: "Bandeja" });
    const eventos = screen.getByRole("button", { name: "Eventos" });
    expect(bandeja).toHaveAttribute("aria-pressed", "true");
    fireEvent.click(eventos);
    expect(eventos).toHaveAttribute("aria-pressed", "true");
    expect(bandeja).toHaveAttribute("aria-pressed", "false");
  });
});


describe("Sala de situación: integración de eventos, paleta y capas (T41e, S15)", () => {
  beforeAll(() => {
    const proto = HTMLDialogElement.prototype as unknown as Record<string, unknown>;
    proto.showModal = function (this: HTMLDialogElement) { this.setAttribute("open", ""); };
    proto.close = function (this: HTMLDialogElement) { if (!this.hasAttribute("open")) return; this.removeAttribute("open"); this.dispatchEvent(new Event("close")); };
  });

  it("lists hub events in the right panel, opens the palette with Ctrl+K and hides a layer group from «Capas»", async () => {
    const { map } = await abrirSala();
    const panel = screen.getByRole("complementary", { name: "Panel de eventos" });
    expect(within(panel).getByRole("heading", { name: "Eventos en vivo" })).toBeInTheDocument();
    // T58: reviewers' feed starts from the last 6 h (C5); this test history is empty.
    expect(await within(panel).findByText("Sin eventos en las últimas 6 horas. Los nuevos aparecen acá en el momento.")).toBeInTheDocument();

    fireEvent.keyDown(window, { key: "k", ctrlKey: true });
    expect(await screen.findByRole("combobox", { name: "Buscar o ejecutar" })).toBeInTheDocument();
    fireEvent.keyDown(screen.getByRole("combobox", { name: "Buscar o ejecutar" }), { key: "Escape" });
    await waitFor(() => expect(screen.queryByRole("combobox", { name: "Buscar o ejecutar" })).not.toBeInTheDocument());

    (map as unknown as { getStyle: () => unknown }).getStyle = () => ({ layers: [...map.layers.values()].map((l: { id: string }) => ({ id: l.id })) });
    fireEvent.click(screen.getByRole("button", { name: /^Capas/ }));
    const capas = await screen.findByRole("dialog", { name: "Capas del mapa" });
    fireEvent.click(within(capas).getByRole("checkbox", { name: /Restricciones vigentes/ }));
    await waitFor(() => expect(map.setLayoutProperty).toHaveBeenCalledWith("sala-restricciones-line", "visibility", "none"));
    expect(map.setLayoutProperty).not.toHaveBeenCalledWith("sala-incidentes-simbolos-icono", "visibility", "none");
  });
});

describe("Sala de situación: modo claro y oscuro (T43a, S18-S20)", () => {
  beforeAll(() => {
    const proto = HTMLDialogElement.prototype as unknown as Record<string, unknown>;
    proto.showModal = function (this: HTMLDialogElement) { this.setAttribute("open", ""); };
    proto.close = function (this: HTMLDialogElement) { if (!this.hasAttribute("open")) return; this.removeAttribute("open"); this.dispatchEvent(new Event("close")); };
  });
  const raiz = () => screen.getByRole("region", { name: "Mapa de incidentes pendientes y activos" }).parentElement!;

  it("draws the map with the server's bright style and light tokens when light mode was chosen", async () => {
    window.localStorage.setItem(CLAVE_TEMA, "light");
    const { map } = await abrirSala();
    expect(map.options.style).toBe("https://maps.devhooh.com/styles/bright.json");
    expect(raiz().style.getPropertyValue("--a-texto")).toBe("#0f172a");
    expect(screen.getByRole("button", { name: "Cambiar a modo oscuro" })).toBeInTheDocument();
  });

  it("draws the map with the server's dark style and dark tokens in dark mode", async () => {
    window.localStorage.setItem(CLAVE_TEMA, "dark");
    const { map } = await abrirSala();
    expect(map.options.style).toBe("https://maps.devhooh.com/styles/dark.json");
    expect(raiz().style.getPropertyValue("--a-texto")).toBe("#e7edf3");
  });

  it("keeps the map inside Bolivia without zooming out past level 5", async () => {
    const { map } = await abrirSala();
    expect(map.options.maxBounds).toEqual(LIMITES_BOLIVIA);
    expect(map.options.minZoom).toBe(ZOOM_MINIMO_BOLIVIA);
    expect(map.options.minZoom).toBe(5);
  });

  it("swaps to the bright style with «Cambiar a modo claro» and draws the overlays and the layer visibility again", async () => {
    const { map } = await abrirSala();
    await waitFor(() => expect(map.getSource("sala-incidentes-simbolos")?.data.features).toHaveLength(2));
    (map as unknown as { getStyle: () => unknown }).getStyle = () => ({ layers: [...map.layers.values()].map((l: { id: string }) => ({ id: l.id })) });
    fireEvent.click(screen.getByRole("button", { name: /^Capas/ }));
    const capas = await screen.findByRole("dialog", { name: "Capas del mapa" });
    fireEvent.click(within(capas).getByRole("checkbox", { name: /Restricciones vigentes/ }));
    await waitFor(() => expect(map.setLayoutProperty).toHaveBeenCalledWith("sala-restricciones-line", "visibility", "none"));

    fireEvent.click(screen.getByRole("button", { name: "Cambiar a modo claro" }));
    // T68: a full swap, so the Sala's dark adjustment runs again (or passes bright through) before `style.load`.
    await waitFor(() => expect(map.setStyle).toHaveBeenCalledWith("https://maps.devhooh.com/styles/bright.json", { diff: false }));
    expect(raiz().style.getPropertyValue("--a-texto")).toBe("#0f172a");
    expect(screen.getByRole("button", { name: "Cambiar a modo oscuro" })).toBeInTheDocument();

    // The new style arrives without the Sala layers: they must come back, with the hidden group still hidden.
    map.sources.clear();
    map.layers.clear();
    map.setLayoutProperty.mockClear();
    await act(async () => { map.emit("style.load"); });
    await waitFor(() => expect(map.getSource("sala-incidentes-simbolos")?.data.features).toHaveLength(2));
    await waitFor(() => expect(map.getSource("sala-restricciones")?.data.features).toHaveLength(2));
    expect(map.setLayoutProperty).toHaveBeenCalledWith("sala-restricciones-line", "visibility", "none");
    expect(map.setLayoutProperty).toHaveBeenCalledWith("sala-incidentes-simbolos-icono", "visibility", "visible");
  });
});
