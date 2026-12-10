import { act, renderHook, waitFor } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { useSala } from "./useSala";
import { resetSignalr, signalr } from "@/test/signalrMock";

vi.mock("@microsoft/signalr", async () => (await import("@/test/signalrMock")).signalrMock);

/**
 * «Eventos en vivo» seeded from the persisted hub events of the last 6 h (S30 C5, T58), then live; the same publication is
 * never listed twice. Also the hooks the Sala needs for crews (C7) and the delayed send (D2). Fixtures are test data only.
 */

const json = (status: number, body: unknown) => new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });
const incidente = (id: string, codigo: string) => ({
  id, codigoSeguimiento: codigo, idTipo: 2, tipo: "Sumidero tapado", categoria: "AguaDrenaje", restriccionRuteo: "Penalizacion", estado: "Pendiente",
  lat: -17.78, lon: -63.18, descripcion: null, origen: "Ciudadano", tieneFoto: false, fotoUrl: null, fechaReporte: "2026-12-09T14:05:00Z",
  fechaValidacion: null, vigenteHasta: null, derivadoA: null, fechaDerivacion: null, ultimaEvidenciaEn: null, idIncidenteFusion: null, fechaCierre: null,
});
const activada = { idIncidente: "v1", idTramo: 44, tipo: "Bloqueo", codigo: "AC-VALI1-00001" };
let historial: { status: number; items: unknown[] } = { status: 200, items: [] };
let bandeja: unknown[] = [];
let esperaHistorial: Promise<void> | null = null;

const fetchMock = vi.fn(async (input: string) => {
  const url = String(input);
  if (url.startsWith("/api/sala/eventos")) {
    if (esperaHistorial) await esperaHistorial;
    return historial.status === 200 ? json(200, { data: { items: historial.items }, meta: {} }) : json(historial.status, {});
  }
  if (url.startsWith("/api/incidentes?")) return json(200, { data: { items: bandeja, total: bandeja.length, page: 1, pageSize: 50, restriccionesSinRemapear: 0 } });
  if (url.startsWith("/api/restricciones/vigentes")) return json(200, { data: { restricciones: [] } });
  if (url === "/api/restricciones/sin-remapear") return json(200, { data: { restricciones: [] } });
  if (url === "/api/incidentes/duplicados") return json(200, { data: { items: [] } });
  return json(404, {});
});
const llamadas = (prefijo: string) => fetchMock.mock.calls.map(([u]) => String(u)).filter((u) => u.startsWith(prefijo));

beforeEach(() => {
  resetSignalr();
  fetchMock.mockClear();
  historial = { status: 200, items: [] };
  bandeja = [];
  esperaHistorial = null;
  vi.stubGlobal("fetch", fetchMock);
  vi.useFakeTimers({ toFake: ["Date"] });
  vi.setSystemTime(new Date("2026-12-10T20:00:00Z"));
});
afterEach(() => { vi.useRealTimers(); });

describe("useSala · historial de eventos (C5)", () => {
  it("seeds the feed with the last 6 h, newest first, with the time the event happened", async () => {
    historial = { status: 200, items: [
      { id: 12, ocurridoEn: "2026-12-10T19:40:00Z", tipo: "RestriccionActivada", datos: activada },
      { id: 11, ocurridoEn: "2026-12-10T19:00:00Z", tipo: "IncidenteReportado", datos: { incidente: incidente("p9", "AC-PEND9-00009") } },
      { id: 10, ocurridoEn: "2026-12-10T18:00:00Z", tipo: "EventoQueLaWebNoConoce", datos: {} },
    ] };
    const { result } = renderHook(() => useSala({ historial: true }));
    await waitFor(() => expect(result.current.eventos).toHaveLength(2));
    expect(llamadas("/api/sala/eventos")).toEqual(["/api/sala/eventos"]);
    expect(result.current.eventos.map((e) => [e.at, e.grupo, e.titulo, e.detalle])).toEqual([
      ["2026-12-10T19:40:00Z", "restricciones", "Restricción activada", "Bloqueo · 1 tramo · AC-VALI1-00001"],
      ["2026-12-10T19:00:00Z", "reportes", "Nuevo reporte · Sumidero tapado", "AC-PEND9-00009 · Agua y drenaje"],
    ]);
    expect(result.current.historialCargado).toBe(true);
  });

  it("does not list twice a publication that arrives live and is also in the history", async () => {
    let soltar: () => void = () => {};
    esperaHistorial = new Promise<void>((r) => { soltar = r; });
    historial = { status: 200, items: [{ id: 12, ocurridoEn: "2026-12-10T19:59:58Z", tipo: "RestriccionActivada", datos: activada }] };
    const { result } = renderHook(() => useSala({ historial: true }));
    await waitFor(() => expect(signalr.connections).toHaveLength(1));
    act(() => signalr.connections[0].emit("RestriccionActivada", activada));
    expect(result.current.eventos).toHaveLength(1);
    await act(async () => { soltar(); });
    await waitFor(() => expect(result.current.historialCargado).toBe(true));
    expect(result.current.eventos.map((e) => e.titulo)).toEqual(["Restricción activada"]);
    // A later live delivery of the same publication is not listed again either.
    act(() => signalr.connections[0].emit("RestriccionActivada", activada));
    expect(result.current.eventos).toHaveLength(1);
  });

  it("does not ask for the history without the option (crew accounts), and keeps the feed live when it fails", async () => {
    const sin = renderHook(() => useSala());
    await waitFor(() => expect(sin.result.current.cargando).toBe(false));
    expect(llamadas("/api/sala/eventos")).toEqual([]);
    sin.unmount();
    historial = { status: 503, items: [] };
    const { result } = renderHook(() => useSala({ historial: true }));
    await waitFor(() => expect(result.current.historialCargado).toBe(true));
    expect(result.current.errorHistorial).toBe("No pudimos cargar los eventos de las últimas 6 horas.");
    act(() => signalr.connections.at(-1)!.emit("RestriccionActivada", activada));
    expect(result.current.eventos).toHaveLength(1);
  });

  it("reads the history again after a reconnection without repeating entries", async () => {
    historial = { status: 200, items: [{ id: 12, ocurridoEn: "2026-12-10T19:40:00Z", tipo: "RestriccionActivada", datos: activada }] };
    const { result } = renderHook(() => useSala({ historial: true }));
    await waitFor(() => expect(result.current.eventos).toHaveLength(1));
    historial = { status: 200, items: [
      { id: 13, ocurridoEn: "2026-12-10T19:50:00Z", tipo: "RestriccionLevantada", datos: { idIncidente: "v1", idTramo: 44 } },
      { id: 12, ocurridoEn: "2026-12-10T19:40:00Z", tipo: "RestriccionActivada", datos: activada },
    ] };
    act(() => signalr.connections[0].reconnected?.());
    await waitFor(() => expect(result.current.eventos.map((e) => e.titulo)).toEqual(["Restricción levantada", "Restricción activada"]));
  });
});

describe("useSala · ganchos de la Sala (T58)", () => {
  it("hands every hub event to alEvento, crew positions included, without listing positions", async () => {
    const alEvento = vi.fn();
    const { result } = renderHook(() => useSala({ alEvento }));
    await waitFor(() => expect(signalr.connections).toHaveLength(1));
    const posicion = { idCuenta: "c1", nombre: "Cuadrilla de prueba", lat: -17.7, lon: -63.1 };
    act(() => signalr.connections[0].emit("PosicionCuadrillaActualizada", posicion));
    act(() => signalr.connections[0].emit("TurnoCuadrillaTerminado", { idCuenta: "c1" }));
    expect(alEvento.mock.calls).toEqual([["PosicionCuadrillaActualizada", posicion], ["TurnoCuadrillaTerminado", { idCuenta: "c1" }]]);
    expect(result.current.eventos.map((e) => e.titulo)).toEqual(["Turno de cuadrilla terminado"]);
  });

  it("asks for the duplicate pairs again when a new report arrives; the inbox reloads once only to place it by priority (T53 gap, D8)", async () => {
    const { result } = renderHook(() => useSala({ duplicados: true }));
    await waitFor(() => expect(result.current.duplicados).toEqual([]));
    const antesDuplicados = llamadas("/api/incidentes/duplicados").length;
    const antesBandeja = llamadas("/api/incidentes?").length;
    act(() => signalr.connections[0].emit("IncidenteReportado", { incidente: incidente("p7", "AC-PEND7-00007"), sugerenciaFusion: null }));
    // One debounced reload of the lists (inbox + map), as any other hub change; the duplicates are asked again with it.
    await waitFor(() => expect(llamadas("/api/incidentes?").length).toBe(antesBandeja + 2));
    await waitFor(() => expect(llamadas("/api/incidentes/duplicados").length).toBeGreaterThan(antesDuplicados));
  });

  it("adds a local entry (accessibility recompute) and takes a report out of the inbox at once", async () => {
    bandeja = [incidente("p1", "AC-PEND1-00001"), incidente("p2", "AC-PEND2-00002")];
    const { result } = renderHook(() => useSala());
    await waitFor(() => expect(result.current.bandeja?.items).toHaveLength(2));
    act(() => result.current.agregarEvento({ grupo: "restricciones", titulo: "Accesibilidad recalculada", detalle: "texto", idIncidente: null, idOrden: null }));
    expect(result.current.eventos[0]).toMatchObject({ titulo: "Accesibilidad recalculada", at: "2026-12-10T20:00:00.000Z" });
    act(() => result.current.quitarDeBandeja("p1"));
    expect(result.current.bandeja?.items.map((i) => i.id)).toEqual(["p2"]);
    expect(result.current.bandeja?.total).toBe(1);
    act(() => result.current.quitarDeBandeja("nada"));
    expect(result.current.bandeja?.total).toBe(1);
  });
});
