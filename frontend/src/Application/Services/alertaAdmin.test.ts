import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import {
  actualizarEntidad, actualizarTipo, asignarRoles, crearCuentaLocal, crearEntidad, crearIntegrante, historialRoles, listarCuentas, listarEntidades, listarTipos, obtenerMetricas,
  vincularUsuarioLocal,
} from "./alertaAdmin";

/** Alerta administration client (T34; backend `docs/incidentes.md`, `docs/cuentas.md`). Fixtures are test data only. */

const json = (status: number, body: unknown) => new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });
let fetchMock: ReturnType<typeof vi.fn>;
const llamada = (i: number) => { const [url, init] = fetchMock.mock.calls[i]; return { url: String(url), method: init?.method ?? "GET", body: init?.body ? JSON.parse(String(init.body)) : undefined }; };
const cuenta = { id: "c1", email: null, nombre: "Ana", roles: ["Validador"], estado: "Activa", vinculadaLocal: false, fechaAlta: "2026-12-01T10:00:00Z", ultimoAcceso: null };
const entidad = { nombre: "Entidad A", canalOficialUrl: null, canalOficialTexto: null, verificado: false, fuenteVerificacion: null, activa: true };

beforeEach(() => { fetchMock = vi.fn(); vi.stubGlobal("fetch", fetchMock); });
afterEach(() => vi.unstubAllGlobals());

describe("alertaAdmin", () => {
  it("lists, creates and updates responsible entities", async () => {
    fetchMock
      .mockResolvedValueOnce(json(200, { data: { items: [] } }))
      .mockResolvedValueOnce(json(201, { data: { idEntidad: 4, ...entidad } }))
      .mockResolvedValueOnce(json(200, { data: { idEntidad: 4, ...entidad, activa: false } }));
    expect(await listarEntidades()).toEqual([]);
    expect((await crearEntidad(entidad)).idEntidad).toBe(4);
    expect((await actualizarEntidad(4, { ...entidad, activa: false })).activa).toBe(false);
    expect([llamada(0), llamada(1), llamada(2)]).toEqual([
      { url: "/api/admin/entidades", method: "GET", body: undefined },
      { url: "/api/admin/entidades", method: "POST", body: entidad },
      { url: "/api/admin/entidades/4", method: "PUT", body: { ...entidad, activa: false } },
    ]);
  });

  it("updates an incident type and passes the API validation message", async () => {
    fetchMock.mockResolvedValueOnce(json(200, { data: { idTipo: 2, factorPenalizacion: 3000 } }));
    await actualizarTipo(2, { factorPenalizacion: 3000, radioPenalizacionM: 150 });
    expect(llamada(0)).toEqual({ url: "/api/admin/tipos-incidente/2", method: "PUT", body: { factorPenalizacion: 3000, radioPenalizacionM: 150 } });
    fetchMock.mockResolvedValueOnce(json(400, { detail: "El factor de penalización va en milésimas y debe ser 1000 o más." }));
    await expect(actualizarTipo(2, { factorPenalizacion: 999 })).rejects.toThrow("El factor de penalización va en milésimas y debe ser 1000 o más.");
  });

  it("lists every incident type with its saved factor, radius and default duration (T35)", async () => {
    const sumidero = { idTipo: 2, codigo: "SumideroTapado", categoria: "AguaDrenaje", nombre: "Sumidero tapado", restriccionRuteo: "Penalizacion", factorPenalizacion: 3000, radioPenalizacionM: 150, vigenciaPorDefectoHoras: 12, vigenciaHastaResolver: false, muestraAvisoSeguridad: false };
    fetchMock.mockResolvedValueOnce(json(200, { data: { items: [sumidero] } }));
    expect(await listarTipos()).toEqual([sumidero]);
    expect(llamada(0)).toEqual({ url: "/api/admin/tipos-incidente", method: "GET", body: undefined });
    fetchMock.mockResolvedValueOnce(json(503, { detail: "Los incidentes no están disponibles. Volvé a intentar en unos minutos." }));
    await expect(listarTipos()).rejects.toThrow("Los incidentes no están disponibles. Volvé a intentar en unos minutos.");
  });

  it("reads the operational metrics for the default or a given window (T35, D37)", async () => {
    fetchMock.mockImplementation(async () => json(200, { data: { periodo: { desde: "2026-11-01T00:00:00Z", hasta: "2026-12-01T00:00:00Z" } } }));
    expect((await obtenerMetricas()).periodo.hasta).toBe("2026-12-01T00:00:00Z");
    await obtenerMetricas({ desde: "2026-11-01T00:00:00.000Z", hasta: "2026-12-01T00:00:00.000Z" });
    expect([llamada(0).url, llamada(1).url]).toEqual([
      "/api/admin/metricas",
      "/api/admin/metricas?desde=2026-11-01T00%3A00%3A00.000Z&hasta=2026-12-01T00%3A00%3A00.000Z",
    ]);
    fetchMock.mockResolvedValueOnce(json(400, { detail: "Indicá desde y hasta como fechas ISO 8601, con desde anterior a hasta y un período de hasta 366 días." }));
    await expect(obtenerMetricas({ desde: "x" })).rejects.toThrow("Indicá desde y hasta como fechas ISO 8601, con desde anterior a hasta y un período de hasta 366 días.");
  });

  it("lists accounts with search and page, changes roles, reads the history and links or creates local accounts", async () => {
    fetchMock
      .mockResolvedValueOnce(json(200, { data: { items: [cuenta], total: 1, page: 2, pageSize: 20 } }))
      .mockResolvedValueOnce(json(200, { data: { cuenta: { ...cuenta, roles: ["Cuadrilla"] } } }))
      .mockResolvedValueOnce(json(200, { data: { items: [{ rol: "Cuadrilla", accion: "Asignado", asignadoPor: "configuracion", fecha: "2026-12-01T10:00:00Z" }] } }))
      .mockResolvedValueOnce(json(200, { data: { cuenta: { ...cuenta, vinculadaLocal: true } } }))
      .mockResolvedValueOnce(json(201, { data: { cuenta: { ...cuenta, id: "c2" } } }));
    expect((await listarCuentas({ q: " ana ", page: 2 })).total).toBe(1);
    expect((await asignarRoles("c1", ["Cuadrilla"])).roles).toEqual(["Cuadrilla"]);
    expect(await historialRoles("c1")).toHaveLength(1);
    expect((await vincularUsuarioLocal("c1", "ana.local")).vinculadaLocal).toBe(true);
    expect((await crearCuentaLocal("beto.local", ["Cuadrilla"])).id).toBe("c2");
    expect([0, 1, 2, 3, 4].map(llamada)).toEqual([
      { url: "/api/admin/cuentas?q=ana&page=2&pageSize=20", method: "GET", body: undefined },
      { url: "/api/admin/cuentas/c1/roles", method: "PUT", body: { roles: ["Cuadrilla"] } },
      { url: "/api/admin/cuentas/c1/historial-roles", method: "GET", body: undefined },
      { url: "/api/admin/cuentas/c1/usuario-local", method: "PUT", body: { login: "ana.local" } },
      { url: "/api/admin/cuentas/local", method: "POST", body: { login: "beto.local", roles: ["Cuadrilla"] } },
    ]);
  });

  it("filters accounts by role and creates a team member in one step (T51)", async () => {
    fetchMock
      .mockResolvedValueOnce(json(200, { data: { items: [cuenta], total: 1, page: 1, pageSize: 20 } }))
      .mockResolvedValueOnce(json(201, { data: { cuenta: { ...cuenta, id: "c3", email: "marta@example.com", roles: ["Cuadrilla"], vinculadaLocal: true } } }))
      .mockResolvedValueOnce(json(201, { data: { cuenta: { ...cuenta, id: "c4" } } }))
      .mockResolvedValueOnce(json(409, { detail: "Ya existe una cuenta de Alerta Cruceña con ese correo. Buscala en la lista y asignale los roles desde ahí." }));
    expect((await listarCuentas({ rol: "Cuadrilla" })).total).toBe(1);
    expect((await crearIntegrante({ email: " Marta@Example.com ", nombre: " Marta Ríos ", login: "  ", password: " Clave-Segura-2026! ", roles: ["Cuadrilla"] })).id).toBe("c3");
    await crearIntegrante({ email: "beto@example.com", nombre: "Beto", login: " beto.local ", password: "Clave-Segura-2026!", roles: ["Validador", "Cuadrilla"] });
    await expect(crearIntegrante({ email: "ana@example.com", nombre: "Ana", login: "", password: "Clave-Segura-2026!", roles: ["Cuadrilla"] }))
      .rejects.toThrow("Ya existe una cuenta de Alerta Cruceña con ese correo. Buscala en la lista y asignale los roles desde ahí.");
    expect([0, 1, 2].map(llamada)).toEqual([
      { url: "/api/admin/cuentas?rol=Cuadrilla&page=1&pageSize=20", method: "GET", body: undefined },
      // The password goes as typed; a blank local user is left out (the API uses the email).
      { url: "/api/admin/cuentas/equipo", method: "POST", body: { email: "Marta@Example.com", nombre: "Marta Ríos", password: " Clave-Segura-2026! ", roles: ["Cuadrilla"] } },
      { url: "/api/admin/cuentas/equipo", method: "POST", body: { email: "beto@example.com", nombre: "Beto", login: "beto.local", password: "Clave-Segura-2026!", roles: ["Validador", "Cuadrilla"] } },
    ]);
  });
});
