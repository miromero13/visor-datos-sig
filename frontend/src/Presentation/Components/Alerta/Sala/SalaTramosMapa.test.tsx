import { act, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { MemoryRouter } from "react-router-dom";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { SalaDeSituacion } from "./SalaDeSituacion";
import { engine, resetEngine, type FakeMap } from "@/test/maplibreMock";
import { resetSignalr, signalr } from "@/test/signalrMock";
import { alertaCoreMock, resetCore } from "@/test/alertaCoreMock";
import { cacheEnMemoria } from "@/Infrastructure/Storage/grafoCache";
import { CLAVE_TEMA } from "@/Presentation/Hooks/useTemaAlerta";
import { CAPA_TRAMOS_AREA, FUENTE_TRAMOS_AREA } from "@/Infrastructure/Maps/salaTramosArea";
import type { AlertaCoreModule } from "@/Infrastructure/Engine/motorEscenarios";

vi.mock("maplibre-gl", async () => (await import("@/test/maplibreMock")).maplibreMock);
vi.mock("@microsoft/signalr", async () => (await import("@/test/signalrMock")).signalrMock);
vi.stubGlobal("ResizeObserver", class { observe = vi.fn(); disconnect = vi.fn(); });

/**
 * T65 (S31, plan phases 12–13, D8, D14; user captures incidente.png and tooltip.png): direct click on any street of the
 * area toggles it in the active report, tooltip over any street, «calle · barrio» labels, the queue by priority and the
 * «Restricciones» block in «Validados». Fixtures are test data only.
 */

const json = (status: number, body: unknown) => new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });
const tipo = (idTipo: number, nombre: string, restriccionRuteo: string, vigenciaPorDefectoHoras: number) =>
  ({ idTipo, codigo: nombre.toLowerCase(), nombre, restriccionRuteo, vigenciaPorDefectoHoras, vigenciaHastaResolver: false, muestraAvisoSeguridad: false });
const catalogo = {
  categorias: [{ categoria: "AguaDrenaje", nombre: "Agua y drenaje", tipos: [tipo(3, "Canal desbordado", "Bloqueo", 12)] }],
  avisoSeguridad: { texto: "", numerosEmergencia: [], numerosVerificados: false },
};
const incidente = (id: string, codigo: string, estado: string, extra: Record<string, unknown> = {}) => ({
  id, codigoSeguimiento: codigo, idTipo: 3, tipo: "Canal desbordado", categoria: "AguaDrenaje", restriccionRuteo: "Bloqueo", estado, lat: -17.78, lon: -63.18,
  descripcion: null, origen: "Ciudadano", tieneFoto: false, fotoUrl: null, fechaReporte: "2026-12-09T14:05:00Z", fechaValidacion: null,
  vigenteHasta: null, derivadoA: null, fechaDerivacion: null, ultimaEvidenciaEn: null, idIncidenteFusion: null, fechaCierre: null, ...extra,
});
const p1 = incidente("p1", "AC-G4YD", "Pendiente", { calle: "Quinto Anillo", barrio: "Malvinas" });
const p2 = incidente("p2", "AC-9PCK", "Pendiente", { calle: "Avenida", barrio: "ENDE", fechaReporte: "2026-12-09T14:20:00Z" });
const p3 = incidente("p3", "AC-4FQH", "Pendiente", { calle: null, barrio: null });
const v1 = incidente("v1", "AC-VALI", "Validado", { calle: "Sexto Anillo", barrio: "Valle Sánchez", vigenteHasta: "2026-12-10T02:00:00Z", fechaValidacion: "2026-12-09T14:10:00Z" });

const sugerido = (idTramo: number, extra: Record<string, unknown>, coords = [[-63.18, -17.78], [-63.178, -17.78]]) =>
  ({ type: "Feature", id: idTramo, geometry: { type: "LineString", coordinates: coords }, properties: { idTramo, ...extra } });
const detalleDe = (inc: ReturnType<typeof incidente>, features: unknown[] = []) => ({
  incidente: inc, tramosSugeridos: features.map((f) => (f as { id: number }).id), tramosSugeridosGeometria: { type: "FeatureCollection", features },
  sugerenciaFusion: null, restricciones: [], tipoRestriccionSugerido: "Bloqueo", factorPenalizacion: null,
});
const detallesBase: Record<string, unknown> = {
  p1: detalleDe(p1, [sugerido(120001, { nombre: "Quinto Anillo", barrio: "Malvinas", clase: "primary", longitudM: 243.2, indiceSusceptibilidad: 0.21, nivelSusceptibilidad: "baja" })]),
  p2: detalleDe(p2),
  p3: detalleDe(p3, [sugerido(120009, { nombre: null, clase: null, longitudM: null, indiceSusceptibilidad: null, nivelSusceptibilidad: null })]),
  v1: { ...detalleDe(v1), restricciones: [{ idRestriccion: 4, idTramo: 1, idInstantanea: 2, tipo: "Bloqueo", factor: null, desde: "", hasta: "2026-12-10T02:00:00Z", activa: true }] },
};

/** A street of the area (`GET /api/tramos/area`) in screen space x 50–150, y 100 with the projection below. */
const calle = (id: number, props: Record<string, unknown>, y = -17.79) => ({
  type: "Feature", id, geometry: { type: "LineString", coordinates: [[-63.185, y], [-63.175, y]] },
  properties: { idTramo: id, nombre: null, clase: null, longitudM: null, nivelSusceptibilidad: null, indiceSusceptibilidad: null, ...props },
});
const doble = calle(31, { nombre: "Doble Vía Santa Cruz de la Sierra-Cotoca", barrio: "San José Obrero", clase: "trunk", longitudM: 439.4, nivelSusceptibilidad: "baja", indiceSusceptibilidad: 0.35 });
const sinNombre = calle(32, {}, -17.792);
let detalles: Record<string, unknown> = {};
let area = { idInstantanea: 2, idArchivoGrafo: 5, features: [doble, sinNombre] };
let bandeja: unknown[] = [];
let bandejaPrioridad: unknown[] | null = null;
let vigentes: unknown[] = [];
let sinRemapear: unknown[] = [];

const fetchMock = vi.fn(async (input: string, init?: RequestInit) => {
  const url = String(input);
  const method = init?.method ?? "GET";
  if (url.startsWith("/api/sala/eventos")) return json(200, { data: { items: [] }, meta: {} });
  if (url === "/api/cuadrillas/en-turno") return json(200, { data: { items: [] }, meta: {} });
  if (url.startsWith("/api/sala/linea-tiempo")) return json(200, { data: { desde: "2026-12-09T08:00:00Z", hasta: "2026-12-09T14:00:00Z", cubetas: [], incidentes: [], restricciones: [], lluviaObservada: [] } });
  if (url === "/api/public/tipos-incidente") return json(200, { data: catalogo });
  if (url.startsWith("/api/tramos/area?")) return json(200, { data: { type: "FeatureCollection", ...area }, meta: { completo: true } });
  if (url.startsWith("/api/incidentes?") && url.includes("pageSize=200")) return json(200, { data: { items: [...bandeja, v1], total: bandeja.length + 1, page: 1, pageSize: 200, restriccionesSinRemapear: 0 } });
  if (url.startsWith("/api/incidentes?") && url.includes("orden=prioridad")) {
    if (!bandejaPrioridad) return json(400, { detail: "orden no admitido" });
    return json(200, { data: { items: bandejaPrioridad, total: bandejaPrioridad.length, page: 1, pageSize: 50, restriccionesSinRemapear: 0 } });
  }
  if (url.startsWith("/api/incidentes?")) return json(200, { data: { items: bandeja, total: bandeja.length, page: 1, pageSize: 50, restriccionesSinRemapear: 0 } });
  if (url === "/api/incidentes/duplicados") return json(200, { data: { items: [] }, meta: {} });
  if (url.startsWith("/api/restricciones/vigentes")) return json(200, { data: { restricciones: vigentes } });
  if (url === "/api/restricciones/sin-remapear") return json(200, { data: { restricciones: sinRemapear } });
  if (method === "GET" && url.startsWith("/api/incidentes/") && detalles[url.slice("/api/incidentes/".length)]) return json(200, { data: detalles[url.slice("/api/incidentes/".length)] });
  if (method === "POST" && url.startsWith("/api/incidentes/")) return json(200, { data: { incidente: p1, restricciones: [] } });
  return json(404, {});
});
const posts = () => fetchMock.mock.calls.filter(([, init]) => init?.method === "POST").map(([url, init]) => [String(url), JSON.parse(String(init!.body))]);
const llamadas = (prefijo: string) => fetchMock.mock.calls.map(([url]) => String(url)).filter((url) => url.startsWith(prefijo));
const cuenta = { id: "c1", email: "luis@example.com", nombre: "Luis", roles: ["Validador"], estado: "Activa", vinculadaLocal: true };

/** WebGL-free map at street zoom over a small area, with a projection and rendered-feature query filtered by layer. */
function aNivelDeCalle(map: FakeMap) {
  const m = map as FakeMap & Record<string, unknown>;
  m.getZoom = () => 15;
  m.bounds = [-63.19, -17.8, -63.17, -17.78];
  m.getStyle = () => ({ version: 8 });
  m.project = ([lon, lat]: [number, number]) => ({ x: (lon + 63.19) * 10_000, y: (-17.78 - lat) * 10_000 });
  m.removeLayer = (id: string) => { map.layers.delete(id); };
  m.removeSource = (id: string) => { map.sources.delete(id); };
  m.queryRenderedFeatures = (_geometria: unknown, opciones?: { layers?: string[] }) => {
    const datos = map.getSource(FUENTE_TRAMOS_AREA)?.data as GeoJSON.FeatureCollection | undefined;
    const enArea = map.getLayer(CAPA_TRAMOS_AREA) ? (datos?.features ?? []).map((f) => ({ ...f, layer: { id: CAPA_TRAMOS_AREA } })) : [];
    return [...map.hits, ...enArea].filter((h) => !opciones?.layers || opciones.layers.includes(h.layer?.id));
  };
}

async function abrirSala() {
  render(<MemoryRouter><SalaDeSituacion cuenta={cuenta} dependenciasMotor={{ cargarMotor: async () => alertaCoreMock as unknown as AlertaCoreModule, cache: cacheEnMemoria() }} /></MemoryRouter>);
  await waitFor(() => expect(engine.maps).toHaveLength(1));
  const map = engine.maps[0];
  aNivelDeCalle(map);
  await act(async () => { map.emit("style.load"); map.emit("load"); });
  await waitFor(() => expect(signalr.connections).toHaveLength(1));
  return { map, hub: signalr.connections[0] };
}
async function acercar(map: FakeMap) {
  await act(async () => { map.emit("moveend"); });
  await waitFor(() => expect(map.getLayer(CAPA_TRAMOS_AREA)).toBeDefined());
}
const tarjeta = (codigo = "AC-G4YD") => screen.findByRole("article", { name: `Incidente ${codigo}` });
const clic = (map: FakeMap, x = 100, y = 100) => act(() => { map.emit("click", { lngLat: { lat: -17.79, lng: -63.18 }, point: { x, y }, originalEvent: { clientX: x + 10, clientY: y + 10 } }); });
const mover = (map: FakeMap, x = 100, y = 100) => act(() => { map.emit("mousemove", { point: { x, y }, originalEvent: { clientX: x + 10, clientY: y + 10 } }); });
const ids = (map: FakeMap, fuente: string) => ((map.getSource(fuente)?.data as GeoJSON.FeatureCollection | undefined)?.features ?? []).map((f) => f.id);

beforeEach(() => {
  resetEngine();
  resetSignalr();
  resetCore();
  fetchMock.mockClear();
  area = { idInstantanea: 2, idArchivoGrafo: 5, features: [doble, sinNombre] };
  detalles = { ...detallesBase };
  bandeja = [p1, p2];
  bandejaPrioridad = [p1, p2];
  vigentes = [];
  sinRemapear = [];
  vi.useFakeTimers({ toFake: ["Date"], now: new Date("2026-12-09T14:35:00Z") });
  vi.stubGlobal("fetch", fetchMock);
  window.localStorage.setItem(CLAVE_TEMA, "dark");
});
afterEach(() => {
  vi.useRealTimers();
  window.localStorage.clear();
});

describe("Sala · clic directo en cualquier calle (fase 12)", () => {
  it("loads the streets of the area only at zoom ≥ 14 and installs the invisible hit layer", async () => {
    const { map } = await abrirSala();
    expect(llamadas("/api/tramos/area")).toEqual([]);
    await acercar(map);
    expect(llamadas("/api/tramos/area")).toEqual(["/api/tramos/area?bbox=-63.19%2C-17.8%2C-63.17%2C-17.78"]);
    expect(map.getLayer(CAPA_TRAMOS_AREA).paint["line-opacity"]).toBe(0);
  });

  it("toggles a street in and out of the active report with one click, without «Elegir en el mapa», and validates with it", async () => {
    const { map } = await abrirSala();
    const card = await tarjeta();
    await within(card).findByRole("checkbox", { name: "Quinto Anillo · Malvinas" });
    expect(within(card).queryByRole("button", { name: "Elegir en el mapa" })).not.toBeInTheDocument();
    expect(within(card).getByText("Clic en el mapa para sumar o quitar")).toBeInTheDocument();
    await acercar(map);
    clic(map);
    const nueva = await within(card).findByRole("checkbox", { name: "Doble Vía Santa Cruz de la Sierra-Cotoca · San José Obrero" });
    expect(nueva).toBeChecked();
    expect(nueva).toHaveAccessibleDescription("elegido en el mapa · 439 m · índice 0,35 baja");
    // Picked = solid, suggested and not picked = dashed.
    await waitFor(() => expect(ids(map, "sala-tramos-elegidos")).toEqual([120001, 31]));
    expect(ids(map, "sala-sugeridos")).toEqual([]);
    clic(map);
    await waitFor(() => expect(nueva).not.toBeChecked());
    await waitFor(() => expect(ids(map, "sala-tramos-elegidos")).toEqual([120001]));
    fireEvent.click(within(card).getByRole("checkbox", { name: "Quinto Anillo · Malvinas" }));
    await waitFor(() => expect(ids(map, "sala-sugeridos")).toEqual([120001]));
    clic(map);
    await waitFor(() => expect(nueva).toBeChecked());
    fireEvent.keyDown(document.body, { key: "v" });
    fireEvent.click(screen.getByRole("button", { name: "Cerrar aviso" }));
    await waitFor(() => expect(posts()).toEqual([["/api/incidentes/p1/validar", { tramos: [31] }]]));
  });

  it("an incident symbol still wins over the street below it, and nothing is picked without an active report", async () => {
    const { map } = await abrirSala();
    const card = await tarjeta();
    await within(card).findByRole("checkbox", { name: "Quinto Anillo · Malvinas" });
    await acercar(map);
    map.hits = [{ layer: { id: "sala-incidentes-simbolos-icono" }, properties: { id: "p2" } }];
    clic(map);
    expect(await tarjeta("AC-9PCK")).toBeInTheDocument();
    expect(screen.queryByRole("checkbox", { name: /Doble Vía/ })).not.toBeInTheDocument();
  });

  it("asks to zoom in when a click misses at a city zoom", async () => {
    const { map } = await abrirSala();
    const card = await tarjeta();
    await within(card).findByRole("checkbox", { name: "Quinto Anillo · Malvinas" });
    (map as FakeMap & { getZoom: () => number }).getZoom = () => 12;
    clic(map);
    expect(await within(card).findByText("Acercá el mapa para sumar o quitar calles con un clic.")).toBeInTheDocument();
  });

  it("clears the picks when the graph version of the area changes", async () => {
    const { map } = await abrirSala();
    const card = await tarjeta();
    await within(card).findByRole("checkbox", { name: "Quinto Anillo · Malvinas" });
    await acercar(map);
    clic(map);
    await within(card).findByRole("checkbox", { name: /Doble Vía/ });
    area = { idInstantanea: 3, idArchivoGrafo: 6, features: [doble] };
    map.bounds = [-63.191, -17.8, -63.171, -17.78];
    await act(async () => { map.emit("moveend"); });
    await waitFor(() => expect(within(card).queryByRole("checkbox", { name: /Doble Vía/ })).not.toBeInTheDocument());
    expect(within(card).getByRole("checkbox", { name: "Quinto Anillo · Malvinas" })).toBeChecked();
    await waitFor(() => expect(ids(map, "sala-tramos-elegidos")).toEqual([120001]));
  });

  it("installs the hit layer and the picks again after a style swap (style.load)", async () => {
    const { map } = await abrirSala();
    const card = await tarjeta();
    await within(card).findByRole("checkbox", { name: "Quinto Anillo · Malvinas" });
    await acercar(map);
    clic(map);
    await within(card).findByRole("checkbox", { name: /Doble Vía/ });
    map.layers.clear();
    map.sources.clear();
    await act(async () => { map.emit("style.load"); });
    await waitFor(() => expect(map.getLayer(CAPA_TRAMOS_AREA)).toBeDefined());
    await waitFor(() => expect(ids(map, "sala-tramos-elegidos")).toEqual([120001, 31]));
    clic(map);
    await waitFor(() => expect(within(card).getByRole("checkbox", { name: /Doble Vía/ })).not.toBeChecked());
  });
});

describe("Sala · tooltip en cualquier calle (fase 12)", () => {
  it("shows «nombre · barrio», index, length and the hint while a report is active", async () => {
    const { map } = await abrirSala();
    await tarjeta();
    await acercar(map);
    mover(map);
    const tip = await screen.findByRole("tooltip");
    expect(tip).toHaveTextContent(
      "Doble Vía Santa Cruz de la Sierra-Cotoca · San José ObreroÍndice de susceptibilidad 0,35 (baja) · 439 mClic para asociar o quitar del reporte actual",
    );
    mover(map, 100, 120);
    await waitFor(() => expect(screen.getByRole("tooltip")).toHaveTextContent("Calle sin nombreClic para asociar o quitar del reporte actual"));
  });

  it("shows the current restriction and no hint without a pending report", async () => {
    bandeja = [];
    bandejaPrioridad = [];
    vigentes = [{ idTramo: 31, tipo: "Penalizacion", factor: 3000, desde: "2026-12-09T14:00:00Z", hasta: null, geometria: null }];
    const { map } = await abrirSala();
    await screen.findByText("Bandeja al día");
    await acercar(map);
    mover(map);
    const tip = await screen.findByRole("tooltip");
    expect(tip).toHaveTextContent("Doble Vía Santa Cruz de la Sierra-Cotoca · San José ObreroÍndice de susceptibilidad 0,35 (baja) · 439 mPenalización ×3 vigente");
    expect(tip).not.toHaveTextContent("Clic para asociar");
  });
});

describe("Sala · «calle · barrio» y cola por prioridad (fase 13, D8)", () => {
  it("labels the card, its suggestion and the queue with street and neighbourhood from the API", async () => {
    bandeja = bandejaPrioridad = [p1, p2, p3];
    await abrirSala();
    const card = await tarjeta();
    expect(within(card).getByText("Quinto Anillo · Malvinas", { selector: "p" })).toBeInTheDocument();
    const opcion = await within(card).findByRole("checkbox", { name: "Quinto Anillo · Malvinas" });
    expect(opcion).toHaveAccessibleDescription("sugerido · a 0 m del punto · 243 m · índice 0,21 baja");
    const cola = screen.getByRole("list", { name: "Bandeja de incidentes" });
    expect(within(cola).getAllByRole("button").map((b) => b.textContent)).toEqual([
      "AC-G4YDCanal desbordado · Quinto Anillo · Malvinas30 min",
      "AC-9PCKCanal desbordado · Avenida · ENDE15 min",
      "AC-4FQHCanal desbordado30 min",
    ]);
  });

  it("falls back to «Tramo N» when neither the report nor its segment has a name, never inventing a neighbourhood", async () => {
    bandeja = bandejaPrioridad = [p3];
    await abrirSala();
    const card = await tarjeta("AC-4FQH");
    expect(await within(card).findByRole("checkbox", { name: "Tramo 120009" })).toBeInTheDocument();
    expect(within(card).getByText("Tramo 120009 · barrio a verificar")).toBeInTheDocument();
  });

  it("falls back to the street name of the nearest suggested segment when the report has none", async () => {
    bandeja = bandejaPrioridad = [p3];
    detalles.p3 = detalleDe(p3, [sugerido(120009, { nombre: "Calle colectora", longitudM: 80 })]);
    await abrirSala();
    const card = await tarjeta("AC-4FQH");
    expect(await within(card).findByRole("checkbox", { name: "Calle colectora" })).toHaveAccessibleDescription("sugerido · a 0 m del punto · 80 m");
    expect(within(card).getByText("Calle colectora", { selector: "p" })).toBeInTheDocument();
  });

  it("follows the API priority order and advances to the next of that order after validating", async () => {
    bandeja = [p1, p2];
    bandejaPrioridad = [p2, p1];
    await abrirSala();
    expect(llamadas("/api/incidentes?estado=Pendiente&")).toContain("/api/incidentes?estado=Pendiente&orden=prioridad&page=1&pageSize=50");
    const card = await tarjeta("AC-9PCK");
    expect(card).toBeInTheDocument();
    fireEvent.click(await screen.findByRole("button", { name: "Siguiente reporte" }));
    expect(await tarjeta("AC-G4YD")).toBeInTheDocument();
    fireEvent.click(await screen.findByRole("button", { name: "Reporte anterior" }));
    expect(await tarjeta("AC-9PCK")).toBeInTheDocument();
  });

  it("uses the previous order when the API refuses orden=prioridad", async () => {
    bandejaPrioridad = null;
    bandeja = [p2, p1];
    await abrirSala();
    expect(await tarjeta("AC-9PCK")).toBeInTheDocument();
    expect(llamadas("/api/incidentes?estado=Pendiente&page=1&pageSize=50")).toHaveLength(1);
    expect(screen.queryByRole("alert")).not.toBeInTheDocument();
  });
});

describe("Sala · «Restricciones» en Validados (D14)", () => {
  it("shows the summary and re-mapping only on the «Validados» tab, with the street of each validated report", async () => {
    sinRemapear = [{ idRestriccion: 9, idTramo: 550001, idInstantanea: 1, tipo: "Bloqueo", factor: null, desde: "", hasta: null, incidente: { id: "v1", codigoSeguimiento: "AC-VALI", estado: "Validado", tipo: "Canal desbordado", lat: -17.78, lon: -63.18 } }];
    await abrirSala();
    await tarjeta();
    const panel = screen.getByRole("region", { name: "Bandeja de reportes" });
    expect(within(panel).queryByRole("heading", { name: "Restricciones" })).not.toBeInTheDocument();
    expect(within(panel).queryByRole("list", { name: "Restricciones sin re-mapear" })).not.toBeInTheDocument();
    fireEvent.click(within(panel).getByRole("tab", { name: /Validados/ }));
    expect(await within(panel).findByRole("heading", { name: "Restricciones" })).toBeInTheDocument();
    expect(within(panel).getByRole("list", { name: "Restricciones sin re-mapear" })).toBeInTheDocument();
    const fila = within(panel).getByRole("listitem", { name: "AC-VALI" });
    await waitFor(() => expect(within(fila).getByText(/^Sexto Anillo · Valle Sánchez · vigente hasta/)).toBeInTheDocument());
  });
});
