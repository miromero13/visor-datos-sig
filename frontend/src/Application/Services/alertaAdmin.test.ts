import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import {
  actualizarEntidad, actualizarTipo, asignarRoles, crearCuentaLocal, crearEntidad, historialRoles, listarCuentas, listarEntidades, vincularUsuarioLocal,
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
});
