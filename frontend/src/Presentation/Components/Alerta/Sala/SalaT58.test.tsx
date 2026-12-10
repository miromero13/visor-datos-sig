import { act, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { MemoryRouter } from "react-router-dom";
import { afterEach, beforeAll, beforeEach, describe, expect, it, vi } from "vitest";
import { SalaDeSituacion } from "./SalaDeSituacion";
import { engine, liveMarkers, resetEngine } from "@/test/maplibreMock";
import { resetSignalr, signalr } from "@/test/signalrMock";
import { alertaCoreMock, resetCore } from "@/test/alertaCoreMock";
import { cacheEnMemoria } from "@/Infrastructure/Storage/grafoCache";
import { SANTA_CRUZ_CENTER } from "@/Infrastructure/Maps/photon";
import { CLAVE_TEMA } from "@/Presentation/Hooks/useTemaAlerta";
import type { AlertaCoreModule } from "@/Infrastructure/Engine/motorEscenarios";

vi.mock("maplibre-gl", async () => (await import("@/test/maplibreMock")).maplibreMock);
vi.mock("@microsoft/signalr", async () => (await import("@/test/signalrMock")).signalrMock);
vi.stubGlobal("ResizeObserver", class { observe = vi.fn(); disconnect = vi.fn(); });

/**
 * Sala phases 3–5 wired per design 01 (T58, S29, S30 C5–C7, D2, D3): delayed send with «Deshacer», hub state, events
 * seeded from the last 6 h, crews on shift on the list and the map, the 6 h timeline with every action paused while
 * replaying, the palette groups with real data, the map keyboard and the accessibility recompute. Fixtures are test data only.
 */

const json = (status: number, body: unknown) => new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });
const tipo = (idTipo: number, nombre: string, restriccionRuteo: string, vigenciaPorDefectoHoras: number) =>
  ({ idTipo, codigo: nombre.toLowerCase(), nombre, restriccionRuteo, vigenciaPorDefectoHoras, vigenciaHastaResolver: false, muestraAvisoSeguridad: false });
const catalogo = {
  categorias: [{ categoria: "AguaDrenaje", nombre: "Agua y drenaje", tipos: [tipo(3, "Calle anegada", "Bloqueo", 12), tipo(2, "Sumidero tapado", "Penalizacion", 12)] }],
  avisoSeguridad: { texto: "", numerosEmergencia: [], numerosVerificados: false },
};
const incidente = (id: string, codigo: string, estado: string, extra: Record<string, unknown> = {}) => ({
  id, codigoSeguimiento: codigo, idTipo: 3, tipo: "Calle anegada", categoria: "AguaDrenaje", restriccionRuteo: "Bloqueo", estado, lat: -17.78, lon: -63.18,
  descripcion: null, origen: "Ciudadano", tieneFoto: false, fotoUrl: null, fechaReporte: "2026-12-09T14:05:00Z", fechaValidacion: null,
  vigenteHasta: null, derivadoA: null, fechaDerivacion: null, ultimaEvidenciaEn: null, idIncidenteFusion: null, fechaCierre: null, ...extra,
});
const p1 = incidente("p1", "AC-PEND1-00001", "Pendiente");
const p2 = incidente("p2", "AC-PEND2-00002", "Pendiente", { fechaReporte: "2026-12-09T14:20:00Z", lat: -17.81, lon: -63.12 });
const p3 = incidente("p3", "AC-PEND3-00003", "Pendiente", { lat: -17.84, lon: -63.15 });
const r1 = incidente("r1", "AC-RECH1-00001", "Rechazado", { fechaCierre: "2026-12-09T13:00:00Z" });
const linea = (_id: number): GeoJSON.LineString => ({ type: "LineString", coordinates: [[-63.18, -17.78], [-63.17, -17.79]] as GeoJSON.Position[] });
const detalle = (i: ReturnType<typeof incidente>) => ({
  incidente: i, tramosSugeridos: [11], tramosSugeridosGeometria: { type: "FeatureCollection", features: [{ type: "Feature", id: 11, geometry: linea(11), properties: { idTramo: 11 } }] },
  sugerenciaFusion: null, restricciones: [], tipoRestriccionSugerido: "Bloqueo", factorPenalizacion: 3000,
});
const crew = (extra: Record<string, unknown> = {}) => ({
  idCuenta: "c-norte", nombre: "Cuadrilla Norte", lat: -17.77, lon: -63.17, ultimaPosicionEn: "2026-12-09T14:34:30Z", ejecucionesEnCola: 0,
  estado: "EnTurno", ordenesAbiertas: 0, idOrdenEnCurso: null, ...extra,
});
const DESDE = "2026-12-09T08:30:00Z";
const lineaTiempo = {
  desde: DESDE, hasta: "2026-12-09T14:30:00Z",
  cubetas: Array.from({ length: 36 }, (_, i) => ({ inicio: new Date(Date.parse(DESDE) + i * 600_000).toISOString(), reportes: i === 2 ? 1 : 0 })),
  incidentes: [{ id: "h1", codigo: "AC-HIST1-00001", idTipo: 2, categoria: "AguaDrenaje", lat: -17.76, lon: -63.16, reportadoEn: "2026-12-09T08:50:00Z", validadoEn: null, cerradoEn: "2026-12-09T10:00:00Z", estado: "Resuelto" }],
  restricciones: [{ id: 5, idIncidente: "h1", tipo: "Bloqueo", desde: "2026-12-09T08:55:00Z", hasta: "2026-12-09T10:00:00Z", geometria: linea(99) }],
  lluviaObservada: [{ hora: "2026-12-09T09:00:00Z", mm: 4.2 }],
};

const grafoBytes = new TextEncoder().encode("grafo vigente");
let grafoSha = "";
let bandeja: unknown[] = [];
let accionStatus = 200;
let respuestaAccion: Promise<void> | null = null;
let cuadrillas: unknown[] = [];
let historial: unknown[] = [];
let hospitales: unknown[] = [];
let duplicados: unknown[] = [];
const fetchMock = vi.fn(async (input: string, init?: RequestInit) => {
  const url = String(input);
  const method = init?.method ?? "GET";
  if (url === "/api/public/tipos-incidente") return json(200, { data: catalogo });
  if (url.startsWith("/api/sala/eventos")) return json(200, { data: { items: historial }, meta: {} });
  if (url.startsWith("/api/sala/linea-tiempo")) return json(200, { data: lineaTiempo, meta: {} });
  if (url === "/api/cuadrillas/en-turno") return json(200, { data: { items: cuadrillas }, meta: {} });
  if (url.startsWith("/api/incidentes?") && url.includes("estado=Resuelto")) return json(200, { data: { items: [r1], total: 1, page: 1, pageSize: 200, restriccionesSinRemapear: 0 } });
  if (url.startsWith("/api/incidentes?") && url.includes("pageSize=200")) return json(200, { data: { items: bandeja, total: bandeja.length, page: 1, pageSize: 200, restriccionesSinRemapear: 0 } });
  if (url.startsWith("/api/incidentes?")) return json(200, { data: { items: bandeja, total: bandeja.length, page: 1, pageSize: 50, restriccionesSinRemapear: 0 } });
  if (url === "/api/incidentes/duplicados") return json(200, { data: { items: duplicados } });
  if (url.startsWith("/api/restricciones/vigentes"))
    return json(200, { data: { restricciones: [{ idTramo: 11, tipo: "Bloqueo", factor: null, desde: "2026-12-09T14:00:00Z", hasta: null, geometria: linea(11) }] } });
  if (url === "/api/restricciones/sin-remapear") return json(200, { data: { restricciones: [] } });
  if (url.startsWith("/api/tramos/buscar?")) return json(200, { data: { items: [{ idTramo: 501, nombre: "Avenida Cristo Redentor", clase: "primary", longitudM: 180, distanciaM: 90, geometria: linea(501) }] } });
  if (url.startsWith("/api/public/servicios?tipos=Hospital")) return json(200, { data: { items: hospitales, fuente: null, fecha: null, nota: null } });
  if (url === "/api/grafo/vigente") return json(200, { data: { idArchivoGrafo: 7, idInstantanea: 2, versionFormato: 1, versionMotor: "0.1.0", sha256: grafoSha, tamanoBytes: grafoBytes.length, fechaInstantaneaOsm: null, fechaGeneracion: "2026-12-08T10:00:00Z" } });
  if (url === "/api/grafo/vigente/archivo") return new Response(grafoBytes.slice(), { status: 200 });
  if (method === "GET" && url === "/api/incidentes/p1") return json(200, { data: { ...detalle(p1), sugerenciaFusion: { id: p2.id, codigoSeguimiento: p2.codigoSeguimiento, distanciaM: 80, fechaReporte: p2.fechaReporte } } });
  if (method === "GET" && url === "/api/incidentes/p2") return json(200, { data: detalle(p2) });
  if (method === "GET" && url === "/api/incidentes/p3") return json(200, { data: detalle(p3) });
  if (method === "POST" && url.startsWith("/api/incidentes/")) {
    if (respuestaAccion) await respuestaAccion;
    if (accionStatus !== 200) return json(accionStatus, { detail: "El incidente cambió mientras lo revisabas. Actualizá la bandeja y volvé a intentar." });
    bandeja = bandeja.filter((i) => (i as typeof p1).id !== url.split("/")[3]);
    return json(200, { data: { incidente: { ...p1, estado: "Validado" }, restricciones: [] } });
  }
  return json(404, {});
});
const posts = () => fetchMock.mock.calls.filter(([, init]) => init?.method === "POST").map(([url, init]) => [String(url), JSON.parse(String(init!.body)), init!.keepalive ?? false]);
const cuenta = (roles: string[]) => ({ id: "c1", email: "luis@example.com", nombre: "Luis", roles, estado: "Activa", vinculadaLocal: true });
const dependenciasMotor = () => ({ cargarMotor: async () => alertaCoreMock as unknown as AlertaCoreModule, cache: cacheEnMemoria() });

async function abrirSala(roles = ["Validador"]) {
  render(<MemoryRouter><SalaDeSituacion cuenta={cuenta(roles)} dependenciasMotor={dependenciasMotor()} /></MemoryRouter>);
  expect(screen.getByText("Cargando capas desde el servidor de mapas propio…")).toBeInTheDocument();
  await waitFor(() => expect(engine.maps).toHaveLength(1));
  const map = engine.maps[0];
  await act(async () => { map.emit("style.load"); map.emit("load"); });
  await waitFor(() => expect(signalr.connections).toHaveLength(1));
  await waitFor(() => expect(screen.queryByText("Cargando capas desde el servidor de mapas propio…")).not.toBeInTheDocument());
  return { map, hub: signalr.connections[0] };
}
const tarjeta = (codigo = "AC-PEND1-00001") => screen.findByRole("article", { name: `Incidente ${codigo}` });
const tecla = (key: string) => fireEvent.keyDown(document.body, { key });
const elegirDeLaCola = (codigo: string) => fireEvent.click(within(screen.getByRole("list", { name: "Bandeja de incidentes" })).getByRole("button", { name: new RegExp(codigo) }));
const aviso = () => screen.getAllByRole("status").find((el) => el.getAttribute("aria-live") === "polite" && el.querySelector("button"))!;

beforeAll(() => {
  const proto = HTMLDialogElement.prototype as unknown as Record<string, unknown>;
  proto.showModal = function (this: HTMLDialogElement) { this.setAttribute("open", ""); };
  proto.close = function (this: HTMLDialogElement) { if (!this.hasAttribute("open")) return; this.removeAttribute("open"); this.dispatchEvent(new Event("close")); };
});
beforeEach(async () => {
  resetEngine();
  resetSignalr();
  resetCore();
  fetchMock.mockClear();
  grafoSha ||= Array.from(new Uint8Array(await crypto.subtle.digest("SHA-256", grafoBytes)), (b) => b.toString(16).padStart(2, "0")).join("");
  bandeja = [p1, p2];
  accionStatus = 200;
  respuestaAccion = null;
  cuadrillas = [];
  historial = [];
  hospitales = [];
  duplicados = [];
  vi.useFakeTimers({ toFake: ["Date"], now: new Date("2026-12-09T14:35:00Z") });
  vi.stubGlobal("fetch", fetchMock);
  window.localStorage.setItem(CLAVE_TEMA, "dark");
});
afterEach(() => {
  vi.useRealTimers();
  window.localStorage.clear();
});

describe("Sala T58: envío demorado con «Deshacer» (D2)", () => {
  it("«Deshacer» sends nothing and brings the report back to its card", async () => {
    await abrirSala();
    const card = await tarjeta();
    await within(card).findByRole("checkbox", { name: "Tramo 11" });
    fireEvent.click(within(card).getByRole("button", { name: /^Validar/ }));
    expect(screen.queryByRole("article", { name: "Incidente AC-PEND1-00001" })).not.toBeInTheDocument();
    expect(await tarjeta("AC-PEND2-00002")).toBeInTheDocument();
    expect(within(screen.getByRole("list", { name: "Bandeja de incidentes" })).queryByText("AC-PEND1-00001")).not.toBeInTheDocument();
    fireEvent.click(within(aviso()).getByRole("button", { name: "Deshacer" }));
    expect(await tarjeta()).toBeInTheDocument();
    expect(screen.getByText("Validación de AC-PEND1-00001 deshecha.")).toBeInTheDocument();
    expect(posts()).toEqual([]);
  });

  it("keeps pending sends while moving between reports and sends each one when its notice closes", async () => {
    await abrirSala();
    const primera = await tarjeta();
    fireEvent.click(within(primera).getByRole("button", { name: "Rechazar R" }));
    fireEvent.click(within(primera).getByRole("button", { name: "Fuera de zona" }));
    expect(screen.getByText("AC-PEND1-00001 rechazado: fuera de zona. No se publica. Se envía en 8 s.")).toBeInTheDocument();
    const segunda = await tarjeta("AC-PEND2-00002");
    await within(segunda).findByRole("checkbox", { name: "Tramo 11" });
    tecla("v");
    expect(screen.getAllByRole("button", { name: "Deshacer" })).toHaveLength(2);
    expect(posts()).toEqual([]);
    for (const boton of screen.getAllByRole("button", { name: "Cerrar aviso" })) fireEvent.click(boton);
    await waitFor(() => expect(posts()).toEqual([
      ["/api/incidentes/p1/rechazar", { motivo: "Fuera de zona" }, false],
      ["/api/incidentes/p2/validar", { tramos: [11] }, false],
    ]));
  });

  it("sends at once with keepalive when the page is hidden", async () => {
    await abrirSala();
    const card = await tarjeta();
    await within(card).findByRole("checkbox", { name: "Tramo 11" });
    fireEvent.click(within(card).getByRole("button", { name: /^Validar/ }));
    act(() => { window.dispatchEvent(new Event("pagehide")); });
    await waitFor(() => expect(posts()).toEqual([["/api/incidentes/p1/validar", { tramos: [11] }, true]]));
    expect(screen.queryByRole("button", { name: "Deshacer" })).not.toBeInTheDocument();
  });

  it("shows the inline failure, retries with a new delay, then opens and flies to the next card on success", async () => {
    accionStatus = 409;
    bandeja = [p3, p1, p2];
    const { map } = await abrirSala();
    elegirDeLaCola(p1.codigoSeguimiento);
    const card = await tarjeta();
    await within(card).findByRole("checkbox", { name: "Tramo 11" });
    fireEvent.click(within(card).getByRole("button", { name: /^Validar/ }));
    fireEvent.click(screen.getByRole("button", { name: "Cerrar aviso" }));
    const deNuevo = await tarjeta();
    const error = await within(deNuevo).findByRole("alert");
    expect(error).toHaveTextContent("No se pudo validar AC-PEND1-00001. El incidente cambió mientras lo revisabas. Actualizá la bandeja y volvé a intentar.");
    accionStatus = 200;
    map.flyTo.mockClear();
    fireEvent.click(within(error).getByRole("button", { name: "Reintentar" }));
    expect(screen.getByRole("button", { name: "Deshacer" })).toBeInTheDocument();
    expect(posts()).toEqual([["/api/incidentes/p1/validar", { tramos: [11] }, false]]);
    expect(map.flyTo).not.toHaveBeenCalled();
    fireEvent.click(screen.getByRole("button", { name: "Cerrar aviso" }));
    expect(await screen.findByText("Incidente AC-PEND1-00001 validado y publicado.")).toBeInTheDocument();
    expect(await tarjeta(p2.codigoSeguimiento)).toBeInTheDocument();
    expect(screen.queryByRole("region", { name: "Detalle del incidente" })).not.toBeInTheDocument();
    expect(map.flyTo).toHaveBeenCalledExactlyOnceWith({ center: [p2.lon, p2.lat], zoom: 17 });
    expect(posts()).toEqual(Array.from({ length: 2 }, () => ["/api/incidentes/p1/validar", { tramos: [11] }, false]));
  });

  it("merges a duplicate pair behind the same notice, hiding the pair until it is sent", async () => {
    duplicados = [{ a: { id: "p2", codigoSeguimiento: "AC-PEND2-00002", tipo: "Calle anegada" }, b: { id: "p1", codigoSeguimiento: "AC-PEND1-00001", tipo: "Calle anegada" }, distanciaM: 80, minutosDiferencia: 15 }];
    await abrirSala();
    await tarjeta();
    fireEvent.click(screen.getByRole("tab", { name: /^Duplicados/ }));
    const fila = await screen.findByRole("listitem", { name: "AC-PEND2-00002 y AC-PEND1-00001" });
    fireEvent.click(within(fila).getByRole("button", { name: "Fusionar AC-PEND2-00002 en AC-PEND1-00001" }));
    expect(screen.getByText("AC-PEND2-00002 fusionado con AC-PEND1-00001. Se envía en 8 s.")).toBeInTheDocument();
    expect(screen.queryByRole("listitem", { name: "AC-PEND2-00002 y AC-PEND1-00001" })).not.toBeInTheDocument();
    expect(screen.getByRole("tab", { name: /^Duplicados/ })).toHaveTextContent("Duplicados0");
    expect(posts()).toEqual([]);
    fireEvent.click(screen.getByRole("button", { name: "Cerrar aviso" }));
    await waitFor(() => expect(posts()).toEqual([["/api/incidentes/p2/fusionar", { idIncidenteDestino: "p1" }, false]]));
    expect(await screen.findByText("Incidente AC-PEND2-00002 fusionado con AC-PEND1-00001.")).toBeInTheDocument();
  });
});

describe("Sala 9A: avance de triaje", () => {
  it.each([
    ["validar", "v", { tramos: [11] }],
    ["rechazar", "r", { motivo: "Fuera de zona" }],
    ["fusionar", "f", { idIncidenteDestino: "p2" }],
  ])("after staging %s, opens and flies to the successor, not the first item", async (accion, atajo, body) => {
    bandeja = [p3, p1, p2];
    const { map } = await abrirSala();
    await tarjeta(p3.codigoSeguimiento);
    elegirDeLaCola(p1.codigoSeguimiento);
    const card = await tarjeta();
    await within(card).findByRole("checkbox", { name: "Tramo 11" });
    tecla(atajo);
    if (accion === "rechazar") fireEvent.click(within(card).getByRole("button", { name: "Fuera de zona" }));
    expect(await tarjeta(p2.codigoSeguimiento)).toBeInTheDocument();
    expect(map.flyTo).toHaveBeenCalledExactlyOnceWith({ center: [p2.lon, p2.lat], zoom: 17 });
    expect(posts()).toEqual([]);
    expect(screen.getByRole("button", { name: "Deshacer" })).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Cerrar aviso" }));
    await waitFor(() => expect(posts()).toEqual([[`/api/incidentes/p1/${accion}`, body, false]]));
  });

  it("keeps a newer operator selection while a retry is in flight", async () => {
    bandeja = [p1, p2, p3];
    accionStatus = 409;
    const { map } = await abrirSala();
    await within(await tarjeta()).findByRole("checkbox", { name: "Tramo 11" });
    tecla("v");
    fireEvent.click(screen.getByRole("button", { name: "Cerrar aviso" }));
    const retry = await within(await tarjeta()).findByRole("button", { name: "Reintentar" });
    accionStatus = 200;
    let resolver!: () => void;
    respuestaAccion = new Promise((resolve) => { resolver = resolve; });
    fireEvent.click(retry);
    fireEvent.click(screen.getByRole("button", { name: "Cerrar aviso" }));
    expect(posts()).toHaveLength(2);
    elegirDeLaCola(p3.codigoSeguimiento);
    expect(await tarjeta(p3.codigoSeguimiento)).toBeInTheDocument();
    map.flyTo.mockClear();
    await act(async () => { resolver(); });
    expect(await screen.findByText("Incidente AC-PEND1-00001 validado y publicado.")).toBeInTheDocument();
    expect(await tarjeta(p3.codigoSeguimiento)).toBeInTheDocument();
    expect(map.flyTo).not.toHaveBeenCalled();
    expect(posts()).toHaveLength(2);
  });

  it("does not stage a failed validation's retry while disconnected", async () => {
    accionStatus = 409;
    const { hub } = await abrirSala();
    await within(await tarjeta()).findByRole("checkbox", { name: "Tramo 11" });
    tecla("v");
    fireEvent.click(screen.getByRole("button", { name: "Cerrar aviso" }));
    const retry = await within(await tarjeta()).findByRole("button", { name: "Reintentar" });
    act(() => hub.reconnecting?.());
    expect(retry).toBeDisabled();
    fireEvent.click(retry);
    expect(posts()).toEqual([["/api/incidentes/p1/validar", { tramos: [11] }, false]]);
    expect(screen.queryByRole("button", { name: "Deshacer" })).not.toBeInTheDocument();
  });

  it("wraps to the first ordered report with an instant camera move under reduced motion", async () => {
    const matchMedia = vi.spyOn(window, "matchMedia").mockImplementation((media) => ({ matches: media.includes("prefers-reduced-motion") }) as MediaQueryList);
    try {
      const { map } = await abrirSala();
      await tarjeta();
      elegirDeLaCola(p2.codigoSeguimiento);
      await within(await tarjeta(p2.codigoSeguimiento)).findByRole("checkbox", { name: "Tramo 11" });
      tecla("v");
      expect(await tarjeta()).toBeInTheDocument();
      expect(map.jumpTo).toHaveBeenCalledExactlyOnceWith({ center: [p1.lon, p1.lat], zoom: 17 });
      expect(map.flyTo).not.toHaveBeenCalled();
      expect(posts()).toEqual([]);
    } finally { matchMedia.mockRestore(); }
  });

  it("leaves the camera alone on the empty queue and sends once at 8 s, even after pagehide", async () => {
    bandeja = [p1];
    const { map } = await abrirSala();
    await within(await tarjeta()).findByRole("checkbox", { name: "Tramo 11" });
    vi.useRealTimers();
    vi.useFakeTimers({ toFake: ["Date", "setTimeout", "clearTimeout"], now: new Date("2026-12-09T14:35:00Z") });
    tecla("v");
    expect(screen.getByRole("heading", { name: "Bandeja al día" })).toBeInTheDocument();
    expect(map.flyTo).not.toHaveBeenCalled();
    expect(map.jumpTo).not.toHaveBeenCalled();
    await act(async () => { await vi.advanceTimersByTimeAsync(7999); });
    expect(posts()).toEqual([]);
    expect(screen.getByRole("button", { name: "Deshacer" })).toBeInTheDocument();
    await act(async () => { await vi.advanceTimersByTimeAsync(1); });
    act(() => { window.dispatchEvent(new Event("pagehide")); });
    expect(posts()).toEqual([["/api/incidentes/p1/validar", { tramos: [11] }, false]]);
    expect(screen.queryByRole("button", { name: "Deshacer" })).not.toBeInTheDocument();
  });
});

describe("Sala T58: conexión del hub", () => {
  it("shows «En vivo», then the banner and a disabled Validar while reconnecting", async () => {
    const { hub } = await abrirSala();
    const card = await tarjeta();
    await within(card).findByRole("checkbox", { name: "Tramo 11" });
    const validar = within(card).getByRole("button", { name: /^Validar/ });
    expect(validar).not.toHaveAttribute("aria-disabled");
    act(() => hub.reconnecting?.());
    expect(screen.getAllByRole("status").find((el) => el.hasAttribute("data-estado"))).toHaveTextContent(/^Desconectado · datos de \d\d:\d\d$/);
    expect(screen.getByText(/Sin conexión en tiempo real desde las \d\d:\d\d\./)).toBeInTheDocument();
    expect(validar).toHaveAttribute("aria-disabled", "true");
    tecla("v");
    expect(screen.queryByRole("button", { name: "Deshacer" })).not.toBeInTheDocument();
    act(() => hub.reconnected?.());
    await waitFor(() => expect(validar).not.toHaveAttribute("aria-disabled"));
  });
});

describe("Sala T58: eventos de las últimas 6 h (C5)", () => {
  it("seeds the feed with the persisted events and shows them with the time they happened", async () => {
    historial = [{ id: 3, ocurridoEn: "2026-12-09T14:10:00Z", tipo: "RestriccionActivada", datos: { idIncidente: "v1", idTramo: 44, tipo: "Bloqueo", codigo: "AC-VALI1-00001" } }];
    await abrirSala();
    const feed = await screen.findByRole("list", { name: "Eventos en vivo" });
    expect(await within(feed).findByText("Restricción activada")).toBeInTheDocument();
    expect(within(feed).getByText("10:10")).toBeInTheDocument();
  });
});

describe("Sala T58: cuadrillas en turno (C7)", () => {
  it("lists the crew, draws it on the map, moves it with the hub, flies to it and removes it when the shift ends", async () => {
    cuadrillas = [crew()];
    const { map, hub } = await abrirSala();
    const seccion = await screen.findByRole("region", { name: "Cuadrillas en turno" });
    const fila = await within(seccion).findByRole("button", { name: /Cuadrilla Norte/ });
    expect(fila).toHaveTextContent("En turno");
    await waitFor(() => expect(liveMarkers()).toHaveLength(1));
    const marcador = liveMarkers()[0];
    expect(marcador.lngLat).toEqual([-63.17, -17.77]);
    expect(marcador.options?.element?.textContent).toBe("CN");
    act(() => hub.emit("PosicionCuadrillaActualizada", crew({ lat: -17.7, lon: -63.1, estado: "EnRuta", ordenesAbiertas: 1, ultimaPosicionEn: "2026-12-09T14:34:55Z" })));
    expect(liveMarkers()[0].lngLat).toEqual([-63.1, -17.7]);
    expect(within(seccion).getByRole("button", { name: /Cuadrilla Norte/ })).toHaveTextContent("En ruta");
    fireEvent.click(within(seccion).getByRole("button", { name: /Cuadrilla Norte/ }));
    expect(map.easeTo).toHaveBeenLastCalledWith({ center: [-63.1, -17.7], zoom: 16 });
    // The layer «Cuadrillas» hides the markers.
    fireEvent.click(screen.getByRole("button", { name: /^Capas/ }));
    fireEvent.click(within(await screen.findByRole("dialog", { name: "Capas del mapa" })).getByRole("checkbox", { name: /^Cuadrillas/ }));
    await waitFor(() => expect(liveMarkers()).toHaveLength(0));
    fireEvent.click(within(screen.getByRole("dialog", { name: "Capas del mapa" })).getByRole("checkbox", { name: /^Cuadrillas/ }));
    await waitFor(() => expect(liveMarkers()).toHaveLength(1));
    act(() => hub.emit("TurnoCuadrillaTerminado", { idCuenta: "c-norte" }));
    await waitFor(() => expect(liveMarkers()).toHaveLength(0));
    expect(within(seccion).getByText("Ninguna cuadrilla está compartiendo su ubicación ahora.")).toBeInTheDocument();
  });

  it("shows an offline crew with its last position and queue, dashed on the map", async () => {
    cuadrillas = [crew({ estado: "SinConexion", ultimaPosicionEn: "2026-12-09T14:31:00Z", ejecucionesEnCola: 2 })];
    await abrirSala();
    const fila = await within(await screen.findByRole("region", { name: "Cuadrillas en turno" })).findByRole("button", { name: /Cuadrilla Norte/ });
    expect(fila).toHaveTextContent("Sin conexión");
    expect(fila).toHaveTextContent("última posición 10:31 · 2 ejecuciones en cola");
    await waitFor(() => expect(liveMarkers()).toHaveLength(1));
    const el = liveMarkers()[0].options!.element!;
    expect(el.dataset.estado).toBe("SinConexion");
    expect((el.firstElementChild as HTMLElement).style.border).toContain("dashed");
  });
});

describe("Sala T58: línea de tiempo y «Repetir 6 h» (C6)", () => {
  it("replays the past with grey reports and restrictions of that moment, and pauses every action until «En vivo»", async () => {
    const { map } = await abrirSala();
    const card = await tarjeta();
    await within(card).findByRole("checkbox", { name: "Tramo 11" });
    const tiempo = screen.getByRole("region", { name: "Línea de tiempo de las últimas 6 horas" });
    expect(tiempo.querySelectorAll("[data-barra]")).toHaveLength(36);
    expect(within(tiempo).getByText("1 reportes · punteada: lluvia observada (Open-Meteo)")).toBeInTheDocument();
    fireEvent.change(within(tiempo).getByRole("slider"), { target: { value: "30" } });
    expect(within(tiempo).getByText("Reproduciendo 05:00")).toBeInTheDocument();
    await waitFor(() => expect(map.getSource("sala-incidentes-simbolos").data.features.map((f: GeoJSON.Feature) => [f.id, f.properties!.variante, f.properties!.forma]))
      .toEqual([["h1", "cerrado", "cuadrado"]]));
    expect(map.getSource("sala-restricciones").data.features.map((f: GeoJSON.Feature) => f.properties!.tipo)).toEqual(["Bloqueo"]);
    // Buttons, shortcuts and map picks pause.
    const validar = within(await tarjeta()).getByRole("button", { name: /^Validar/ });
    expect(validar).toBeDisabled();
    expect(validar).toHaveAttribute("disabled");
    expect(validar).toHaveClass("disabled:opacity-50");
    expect(screen.getByText("Acciones en pausa mientras se repiten las últimas 6 horas. Volvé a en vivo con G.")).toBeInTheDocument();
    tecla("v");
    tecla("j");
    expect(screen.queryByRole("button", { name: "Deshacer" })).not.toBeInTheDocument();
    map.hits = [{ properties: { id: "p2" } }];
    act(() => map.emit("click", { lngLat: { lat: -17.78, lng: -63.18 }, point: { x: 1, y: 1 } }));
    expect(screen.queryByRole("article", { name: "Incidente AC-PEND2-00002" })).not.toBeInTheDocument();
    tecla("g");
    expect(within(tiempo).getByText("En vivo", { selector: "b" })).toBeInTheDocument();
    await waitFor(() => expect(map.getSource("sala-incidentes-simbolos").data.features.map((f: GeoJSON.Feature) => f.id)).toEqual(["p1", "p2"]));
    expect(within(await tarjeta()).getByRole("button", { name: /^Validar/ })).not.toBeDisabled();
  });

  it("is not offered to a crew member, who never asks for the history, the timeline or the crews", async () => {
    await abrirSala(["Cuadrilla"]);
    expect(screen.queryByRole("region", { name: "Línea de tiempo de las últimas 6 horas" })).not.toBeInTheDocument();
    expect(screen.queryByRole("region", { name: "Cuadrillas en turno" })).not.toBeInTheDocument();
    const llamadas = fetchMock.mock.calls.map(([u]) => String(u));
    expect(llamadas.some((u) => u.startsWith("/api/sala/") || u === "/api/cuadrillas/en-turno")).toBe(false);
  });
});

describe("Sala T58: paleta, teclado del mapa y capas", () => {
  it("opens the palette with / and browses other reports, streets and crews with real data", async () => {
    cuadrillas = [crew()];
    const { map } = await abrirSala();
    await tarjeta();
    tecla("/");
    const q = await screen.findByRole("combobox", { name: "Buscar o ejecutar" });
    fireEvent.change(q, { target: { value: "rechazado" } });
    const otros = await screen.findByRole("group", { name: "Otros reportes" });
    fireEvent.click(within(otros).getByRole("option", { name: /AC-RECH1-00001/ }));
    expect(await screen.findByRole("region", { name: "Detalle del incidente" })).toBeInTheDocument();
    tecla("/");
    fireEvent.change(await screen.findByRole("combobox", { name: "Buscar o ejecutar" }), { target: { value: "cristo" } });
    const calles = await screen.findByRole("group", { name: "Calles" }, { timeout: 2000 });
    fireEvent.click(within(calles).getByRole("option", { name: /Avenida Cristo Redentor/ }));
    expect(map.fitBounds).toHaveBeenCalledWith([[-63.18, -17.79], [-63.17, -17.78]], { padding: 80, maxZoom: 17 });
    expect(fetchMock.mock.calls.map(([u]) => String(u)).some((u) => u.startsWith("/api/tramos/buscar?q=cristo"))).toBe(true);
  });

  it("moves, zooms and centres the focused map with the keyboard", async () => {
    const { map } = await abrirSala();
    const panBy = vi.fn();
    (map as unknown as { panBy: typeof panBy }).panBy = panBy;
    const region = screen.getByRole("region", { name: "Mapa de incidentes pendientes y activos" });
    expect(region).toHaveAttribute("tabindex", "0");
    fireEvent.keyDown(region, { key: "ArrowLeft" });
    fireEvent.keyDown(region, { key: "ArrowDown" });
    expect(panBy.mock.calls).toEqual([[[-window.innerWidth * 0.08, 0]], [[0, window.innerHeight * 0.08]]]);
    fireEvent.keyDown(region, { key: "+" });
    fireEvent.keyDown(region, { key: "-" });
    expect(map.zoomIn).toHaveBeenCalledTimes(1);
    expect(map.zoomOut).toHaveBeenCalledTimes(1);
    fireEvent.keyDown(region, { key: "0" });
    expect(map.easeTo).toHaveBeenLastCalledWith({ center: [SANTA_CRUZ_CENTER.lon, SANTA_CRUZ_CENTER.lat], zoom: 12 });
  });

  it("recomputes the accessibility to hospitals after a validation and says it in the feed", async () => {
    hospitales = [{ id: "h", tipo: "Hospital", nombre: "Hospital de prueba", lat: -17.785, lon: -63.175 }];
    await abrirSala();
    const card = await tarjeta();
    await within(card).findByRole("checkbox", { name: "Tramo 11" });
    fireEvent.click(within(card).getByRole("button", { name: /^Validar/ }));
    fireEvent.click(screen.getByRole("button", { name: "Cerrar aviso" }));
    const feed = await screen.findByRole("list", { name: "Eventos en vivo" });
    expect(await within(feed).findByText("Accesibilidad recalculada", {}, { timeout: 3000 })).toBeInTheDocument();
    expect(within(feed).getByText(/hexágono.*restricciones vigentes/)).toBeInTheDocument();
  });
});
