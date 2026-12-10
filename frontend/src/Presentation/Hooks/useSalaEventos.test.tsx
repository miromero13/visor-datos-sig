import { act, renderHook, waitFor } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { SALA_EVENTOS_MAX, useSala } from "./useSala";
import { resetSignalr, signalr } from "@/test/signalrMock";

vi.mock("@microsoft/signalr", async () => (await import("@/test/signalrMock")).signalrMock);

/** Live events feed of the Sala (T41b): one entry per `/hubs/operacion` event. Fixtures are test data only. */

const json = (status: number, body: unknown) => new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });
const incidente = (id: string, codigo: string, extra: Record<string, unknown> = {}) => ({
  id, codigoSeguimiento: codigo, idTipo: 2, tipo: "Sumidero tapado", categoria: "AguaDrenaje", restriccionRuteo: "Penalizacion", estado: "Pendiente",
  lat: -17.78, lon: -63.18, descripcion: null, origen: "Ciudadano", tieneFoto: false, fotoUrl: null, fechaReporte: "2026-12-09T14:05:00Z",
  fechaValidacion: null, vigenteHasta: null, derivadoA: null, fechaDerivacion: null, ultimaEvidenciaEn: null, idIncidenteFusion: null, fechaCierre: null, ...extra,
});
const orden = (extra: Record<string, unknown> = {}) => ({
  id: "o2", tipo: "Correctiva", estado: "Observada", prioridad: "Alta", indicaciones: null, fechaAsignacion: "2026-12-09T15:00:00Z", fechaCierre: null,
  ultimoResultado: null, incidente: { id: "s2", codigoSeguimiento: "AC-SUMI2-00002" }, cuadrilla: { id: "c-ana", nombre: "Ana Cuadrilla" }, ...extra,
});

const fetchMock = vi.fn(async (input: string) => {
  const url = String(input);
  if (url.startsWith("/api/incidentes?")) return json(200, { data: { items: [], total: 0, page: 1, pageSize: 50, restriccionesSinRemapear: 0 } });
  if (url.startsWith("/api/restricciones/vigentes")) return json(200, { data: { restricciones: [] } });
  if (url === "/api/restricciones/sin-remapear") return json(200, { data: { restricciones: [] } });
  if (url.startsWith("/api/cuadrillas/ordenes?")) return json(200, { data: { items: [], total: 0, page: 1, pageSize: 200 } });
  return json(404, {});
});

const AHORA = new Date("2026-12-09T18:30:00Z");

beforeEach(() => {
  resetSignalr();
  fetchMock.mockClear();
  vi.stubGlobal("fetch", fetchMock);
  vi.useFakeTimers({ toFake: ["Date"] });
  vi.setSystemTime(AHORA);
});
afterEach(() => { vi.useRealTimers(); });

async function montar() {
  const hook = renderHook(() => useSala({ ordenes: true }));
  await waitFor(() => expect(hook.result.current.cargando).toBe(false));
  const hub = signalr.connections[0];
  const emitir = (nombre: string, payload: unknown) => act(() => hub.emit(nombre, payload));
  return { ...hook, emitir };
}

const sinId = ({ id: _id, ...resto }: { id: string }) => resto;

describe("useSala · eventos en vivo", () => {
  it("starts empty: there is no history API", async () => {
    const { result } = await montar();
    expect(result.current.eventos).toEqual([]);
    expect(SALA_EVENTOS_MAX).toBe(100);
  });

  it("IncidenteReportado adds a reportes entry and keeps the existing announcement, nuevos and map", async () => {
    const { result, emitir } = await montar();
    emitir("IncidenteReportado", { incidente: incidente("p1", "AC-PEND1-00005"), sugerenciaFusion: null });
    expect(result.current.eventos.map(sinId)).toEqual([{
      at: AHORA.toISOString(), grupo: "reportes", titulo: "Nuevo reporte · Sumidero tapado", detalle: "AC-PEND1-00005 · Agua y drenaje",
      idIncidente: "p1", idOrden: null,
    }]);
    expect(result.current.anuncio).toBe("Nuevo reporte: Sumidero tapado (AC-PEND1-00005).");
    expect(result.current.nuevos).toEqual(["p1"]);
    expect(result.current.mapa.map((i) => i.id)).toEqual(["p1"]);
  });

  it("IncidenteReportado without tipo or categoria falls back to «Incidente» and the code alone", async () => {
    const { result, emitir } = await montar();
    emitir("IncidenteReportado", { incidente: incidente("p2", "AC-X-00006", { tipo: null, categoria: null }) });
    expect(result.current.eventos[0]).toMatchObject({ grupo: "reportes", titulo: "Nuevo reporte · Incidente", detalle: "AC-X-00006", idIncidente: "p2" });
  });

  it("IncidenteValidado and IncidenteEstadoCambiado add reportes entries from the fields present", async () => {
    const { result, emitir } = await montar();
    emitir("IncidenteValidado", { incidente: incidente("s1", "AC-SUMI1-00001", { estado: "Validado" }) });
    emitir("IncidenteEstadoCambiado", { id: "s1", codigoSeguimiento: "AC-SUMI1-00001", estadoAnterior: "Validado", estado: "Resuelto" });
    emitir("IncidenteEstadoCambiado", { id: "s3" });
    expect(result.current.eventos.map(sinId)).toEqual([
      { at: AHORA.toISOString(), grupo: "reportes", titulo: "Estado actualizado", detalle: null, idIncidente: "s3", idOrden: null },
      { at: AHORA.toISOString(), grupo: "reportes", titulo: "Estado actualizado · Resuelto", detalle: "AC-SUMI1-00001", idIncidente: "s1", idOrden: null },
      { at: AHORA.toISOString(), grupo: "reportes", titulo: "Incidente validado", detalle: "AC-SUMI1-00001", idIncidente: "s1", idOrden: null },
    ]);
    expect(result.current.cambio).toEqual({ id: "s3", n: 3 });
  });

  it("RestriccionActivada and RestriccionLevantada add restricciones entries", async () => {
    const { result, emitir } = await montar();
    emitir("RestriccionActivada", { idIncidente: "s1", restricciones: [] });
    emitir("RestriccionLevantada", { idIncidente: "s1", idsRestriccion: ["r1"], tipo: "Bloqueo", idTramo: 42, codigo: "AC-SUMI1-00001" });
    emitir("RestriccionLevantada", {});
    expect(result.current.eventos.map(sinId)).toEqual([
      { at: AHORA.toISOString(), grupo: "restricciones", titulo: "Restricción levantada", detalle: null, idIncidente: null, idOrden: null },
      { at: AHORA.toISOString(), grupo: "restricciones", titulo: "Restricción levantada", detalle: "Bloqueo · 1 tramo · AC-SUMI1-00001", idIncidente: "s1", idOrden: null },
      { at: AHORA.toISOString(), grupo: "restricciones", titulo: "Restricción activada", detalle: null, idIncidente: "s1", idOrden: null },
    ]);
  });

  it("OrdenCuadrillaActualizada and EjecucionCuadrillaRegistrada add cuadrillas entries", async () => {
    const { result, emitir } = await montar();
    emitir("OrdenCuadrillaActualizada", orden({ estado: "Asignada" }));
    emitir("OrdenCuadrillaActualizada", orden({ estado: "Cancelada", cuadrilla: null }));
    emitir("EjecucionCuadrillaRegistrada", { orden: orden(), ejecucion: { id: "e1", idOrden: "o2", resultado: "NoResuelto" } });
    expect(result.current.eventos.map(sinId)).toEqual([
      { at: AHORA.toISOString(), grupo: "cuadrillas", titulo: "Ana Cuadrilla registró «No resuelto» en la orden de AC-SUMI2-00002: necesita atención.", detalle: null, idIncidente: "s2", idOrden: "o2" },
      { at: AHORA.toISOString(), grupo: "cuadrillas", titulo: "Orden Cancelada", detalle: "AC-SUMI2-00002", idIncidente: "s2", idOrden: "o2" },
      { at: AHORA.toISOString(), grupo: "cuadrillas", titulo: "Orden Asignada · Ana Cuadrilla", detalle: "AC-SUMI2-00002", idIncidente: "s2", idOrden: "o2" },
    ]);
    expect(result.current.anuncio).toBe("Ana Cuadrilla registró «No resuelto» en la orden de AC-SUMI2-00002: necesita atención.");
    expect(result.current.cambioOrden).toEqual({ id: "o2", n: 3 });
  });

  it("AlertaLluviaActualizada adds a lluvia entry with the message", async () => {
    const { result, emitir } = await montar();
    emitir("AlertaLluviaActualizada", { mensaje: "Lluvia fuerte prevista de 19:00 a 22:00." });
    expect(result.current.eventos.map(sinId)).toEqual([
      { at: AHORA.toISOString(), grupo: "lluvia", titulo: "Alerta de lluvia", detalle: "Lluvia fuerte prevista de 19:00 a 22:00.", idIncidente: null, idOrden: null },
    ]);
    expect(result.current.anuncio).toBe("Alerta de lluvia: Lluvia fuerte prevista de 19:00 a 22:00.");
  });

  it("keeps the newest first with unique ids, capped at SALA_EVENTOS_MAX", async () => {
    const { result, emitir } = await montar();
    for (let i = 0; i < SALA_EVENTOS_MAX + 5; i++) emitir("AlertaLluviaActualizada", { mensaje: `m${i}` });
    const eventos = result.current.eventos;
    expect(eventos).toHaveLength(SALA_EVENTOS_MAX);
    expect(eventos[0].detalle).toBe(`m${SALA_EVENTOS_MAX + 4}`);
    expect(eventos[SALA_EVENTOS_MAX - 1].detalle).toBe("m5");
    expect(new Set(eventos.map((e) => e.id)).size).toBe(SALA_EVENTOS_MAX);
  });

  it("keeps every existing return value", async () => {
    const { result } = await montar();
    for (const clave of ["filtro", "setFiltro", "bandeja", "cargando", "error", "mapa", "vigentes", "sinRemapear", "grafoNoDisponible", "conexion", "anuncio",
      "setAnuncio", "nuevos", "cambio", "ordenesAbiertas", "cambioOrden", "version", "recargar", "cargarMas", "reconectar"])
      expect(result.current).toHaveProperty(clave);
  });
});
