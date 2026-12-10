import { act, renderHook, waitFor } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { eventoDeOperacion, useSala } from "./useSala";
import { resetSignalr, signalr } from "@/test/signalrMock";

vi.mock("@microsoft/signalr", async () => (await import("@/test/signalrMock")).signalrMock);

/**
 * T65 (S31, plan phases 9 and 13, D8): the pending inbox ordered by type priority (`orden=prioridad`, falling back to the
 * old order when the API refuses it with 400) and readable feed texts with «calle · barrio». Fixtures are test data only.
 */

const json = (status: number, body: unknown) => new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });
const incidente = (id: string, codigo: string, extra: Record<string, unknown> = {}) => ({
  id, codigoSeguimiento: codigo, idTipo: 2, tipo: "Sumidero tapado", categoria: "AguaDrenaje", restriccionRuteo: "Penalizacion", estado: "Pendiente",
  lat: -17.78, lon: -63.18, descripcion: null, origen: "Ciudadano", tieneFoto: false, fotoUrl: null, fechaReporte: "2026-12-09T14:05:00Z",
  fechaValidacion: null, vigenteHasta: null, derivadoA: null, fechaDerivacion: null, ultimaEvidenciaEn: null, idIncidenteFusion: null, fechaCierre: null, ...extra,
});
const p1 = incidente("p1", "AC-PEND1-00001");
const p2 = incidente("p2", "AC-PEND2-00002", { calle: "Quinto Anillo", barrio: "Malvinas" });
let rechazaOrden = false;

const fetchMock = vi.fn(async (input: string) => {
  const url = String(input);
  if (url.startsWith("/api/incidentes?") && url.includes("orden=prioridad")) {
    if (rechazaOrden) return json(400, { detail: "Orden no admitido." });
    return json(200, { data: { items: [p2, p1], total: 2, page: 1, pageSize: 50, restriccionesSinRemapear: 0 } });
  }
  if (url.startsWith("/api/incidentes?") && url.includes("pageSize=200")) return json(200, { data: { items: [p1, p2], total: 2, page: 1, pageSize: 200, restriccionesSinRemapear: 0 } });
  if (url.startsWith("/api/incidentes?")) return json(200, { data: { items: [p1, p2], total: 2, page: 1, pageSize: 50, restriccionesSinRemapear: 0 } });
  if (url.startsWith("/api/restricciones/vigentes")) return json(200, { data: { restricciones: [] } });
  if (url === "/api/restricciones/sin-remapear") return json(200, { data: { restricciones: [] } });
  return json(404, {});
});
const bandejaUrls = () => fetchMock.mock.calls.map(([u]) => String(u)).filter((u) => u.startsWith("/api/incidentes?") && !u.includes("pageSize=200"));

beforeEach(() => {
  resetSignalr();
  fetchMock.mockClear();
  rechazaOrden = false;
  vi.stubGlobal("fetch", fetchMock);
  vi.useFakeTimers({ toFake: ["Date"] });
  vi.setSystemTime(new Date("2026-12-09T18:30:00Z"));
});
afterEach(() => { vi.useRealTimers(); });

describe("useSala · cola por prioridad (D8)", () => {
  it("requests the pending inbox with orden=prioridad and keeps the API order", async () => {
    const { result } = renderHook(() => useSala());
    await waitFor(() => expect(result.current.bandeja?.items.map((i) => i.id)).toEqual(["p2", "p1"]));
    expect(bandejaUrls()).toEqual(["/api/incidentes?estado=Pendiente&orden=prioridad&page=1&pageSize=50"]);
    expect(result.current.error).toBe("");
  });

  it("falls back to the previous order when the API answers 400, without showing an error, and does not ask again", async () => {
    rechazaOrden = true;
    const { result } = renderHook(() => useSala());
    await waitFor(() => expect(result.current.bandeja?.items.map((i) => i.id)).toEqual(["p1", "p2"]));
    expect(result.current.error).toBe("");
    act(() => result.current.recargar());
    await waitFor(() => expect(bandejaUrls()).toHaveLength(3));
    expect(bandejaUrls()).toEqual([
      "/api/incidentes?estado=Pendiente&orden=prioridad&page=1&pageSize=50",
      "/api/incidentes?estado=Pendiente&page=1&pageSize=50",
      "/api/incidentes?estado=Pendiente&page=1&pageSize=50",
    ]);
  });

  it("does not ask for the priority order when the filter includes other states", async () => {
    const { result } = renderHook(() => useSala());
    await waitFor(() => expect(result.current.bandeja).not.toBeNull());
    act(() => result.current.setFiltro({ estados: ["Pendiente", "Validado"] }));
    await waitFor(() => expect(bandejaUrls().at(-1)).toBe("/api/incidentes?estado=Pendiente%2CValidado&page=1&pageSize=50"));
  });

  it("places a live report at the end while ordered by priority and reloads so the API decides its place", async () => {
    const { result } = renderHook(() => useSala());
    await waitFor(() => expect(result.current.bandeja?.items).toHaveLength(2));
    act(() => signalr.connections[0].emit("IncidenteReportado", { incidente: incidente("p3", "AC-PEND3-00003") }));
    expect(result.current.bandeja?.items.map((i) => i.id)).toEqual(["p2", "p1", "p3"]);
    await waitFor(() => expect(bandejaUrls()).toHaveLength(2));
  });
});

describe("eventoDeOperacion · textos legibles (fase 13)", () => {
  it("shows the category name and «calle · barrio» instead of raw API codes", () => {
    expect(eventoDeOperacion("IncidenteReportado", { incidente: p1 }).detalle).toBe("AC-PEND1-00001 · Agua y drenaje");
    expect(eventoDeOperacion("IncidenteReportado", { incidente: p2 }).detalle).toBe("AC-PEND2-00002 · Quinto Anillo · Malvinas");
    expect(eventoDeOperacion("IncidenteReportado", { incidente: { ...p1, categoria: "Inundacion" } }).detalle).toBe("AC-PEND1-00001 · Inundación");
    expect(eventoDeOperacion("IncidenteValidado", { incidente: p2 }).detalle).toBe("AC-PEND2-00002 · Quinto Anillo · Malvinas");
  });

  it("names restrictions with accents and the street of their incident, never «tramo N»", () => {
    const buscar = (id: string) => (id === "p2" ? p2 : undefined);
    const restriccion = (idTramo: number, tipo: string) => ({ idRestriccion: idTramo, idTramo, idInstantanea: 1, tipo, factor: tipo === "Penalizacion" ? 3000 : null, desde: "", hasta: null, activa: true });
    expect(eventoDeOperacion("RestriccionActivada", { idIncidente: "p2", restricciones: [restriccion(50108, "Penalizacion")] }, buscar).detalle)
      .toBe("Penalización · Quinto Anillo · Malvinas · AC-PEND2-00002");
    expect(eventoDeOperacion("RestriccionActivada", { idIncidente: "x", restricciones: [restriccion(1, "Bloqueo"), restriccion(2, "Bloqueo")] }, buscar).detalle)
      .toBe("Bloqueo · 2 tramos");
    expect(eventoDeOperacion("RestriccionLevantada", { idIncidente: "s1", tipo: "Penalizacion", idTramo: 42, codigo: "AC-SUMI1-00001" }).detalle)
      .toBe("Penalización · 1 tramo · AC-SUMI1-00001");
    expect(eventoDeOperacion("RestriccionLevantada", { idIncidente: "p2", idsRestriccion: [7] }, buscar).detalle).toBe("Quinto Anillo · Malvinas · AC-PEND2-00002");
  });

  it("adds the street of the incident to a state change", () => {
    expect(eventoDeOperacion("IncidenteEstadoCambiado", { id: "p2", codigoSeguimiento: "AC-PEND2-00002", estado: "Resuelto" }, () => p2))
      .toMatchObject({ titulo: "Estado actualizado · Resuelto", detalle: "AC-PEND2-00002 · Quinto Anillo · Malvinas" });
  });

  it("uses the street of the inbox for live restriction events", async () => {
    const { result } = renderHook(() => useSala());
    await waitFor(() => expect(result.current.bandeja?.items).toHaveLength(2));
    act(() => signalr.connections[0].emit("RestriccionActivada", { idIncidente: "p2", restricciones: [{ idRestriccion: 1, idTramo: 9, tipo: "Bloqueo" }] }));
    expect(result.current.eventos[0]).toMatchObject({ titulo: "Restricción activada", detalle: "Bloqueo · Quinto Anillo · Malvinas · AC-PEND2-00002" });
  });
});
