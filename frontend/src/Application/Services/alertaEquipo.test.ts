import { afterEach, describe, expect, it, vi } from "vitest";
import { derivar, fusionar, listarBandeja, listarEntidades, obtenerDetalle, rechazar, resolver, restriccionesSinRemapear, restriccionesVigentes, validar } from "./alertaEquipo";

const json = (status: number, body: unknown) => new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });
afterEach(() => vi.unstubAllGlobals());

describe("alertaEquipo", () => {
  it("lists the inbox with states, category, type and page, with cookies", async () => {
    const fetchMock = vi.fn().mockResolvedValue(json(200, { data: { items: [], total: 0, page: 1, pageSize: 50, restriccionesSinRemapear: 2 } }));
    vi.stubGlobal("fetch", fetchMock);
    await expect(listarBandeja({ estados: ["Pendiente", "Validado"], categoria: "AguaDrenaje", idTipo: 3 })).resolves.toEqual({ items: [], total: 0, page: 1, pageSize: 50, restriccionesSinRemapear: 2 });
    const [url, init] = fetchMock.mock.calls[0];
    expect(url).toBe("/api/incidentes?estado=Pendiente%2CValidado&categoria=AguaDrenaje&idTipo=3&page=1&pageSize=50");
    expect(init.credentials).toBe("include");
  });

  it("reads an incident detail", async () => {
    const detalle = { incidente: { id: "a" }, tramosSugeridos: [1], sugerenciaFusion: null, restricciones: [] };
    const fetchMock = vi.fn().mockResolvedValue(json(200, { data: detalle }));
    vi.stubGlobal("fetch", fetchMock);
    await expect(obtenerDetalle("a")).resolves.toEqual(detalle);
    expect(fetchMock.mock.calls[0][0]).toBe("/api/incidentes/a");
  });

  it("posts each action to its endpoint and returns the API detail on 409", async () => {
    const fetchMock = vi.fn().mockImplementation(() => Promise.resolve(json(200, { data: { incidente: { id: "a" }, restricciones: [] } })));
    vi.stubGlobal("fetch", fetchMock);
    await validar("a", { vigenciaHoras: 6, tramos: [10001] });
    await derivar("a", 4);
    await rechazar("a", "Duplicado");
    await fusionar("a", "b");
    await resolver("a");
    expect(fetchMock.mock.calls.map(([url, init]) => [url, init.method, JSON.parse(init.body)])).toEqual([
      ["/api/incidentes/a/validar", "POST", { vigenciaHoras: 6, tramos: [10001] }],
      ["/api/incidentes/a/derivar", "POST", { idEntidad: 4 }],
      ["/api/incidentes/a/rechazar", "POST", { motivo: "Duplicado" }],
      ["/api/incidentes/a/fusionar", "POST", { idIncidenteDestino: "b" }],
      ["/api/incidentes/a/resolver", "POST", {}],
    ]);
    fetchMock.mockImplementationOnce(() => Promise.resolve(json(409, { detail: "El incidente cambió mientras lo revisabas. Actualizá la bandeja y volvé a intentar." })));
    await expect(resolver("a")).rejects.toThrow("El incidente cambió mientras lo revisabas. Actualizá la bandeja y volvé a intentar.");
  });

  it("lists entities, keeping the status of a refusal", async () => {
    const fetchMock = vi.fn()
      .mockResolvedValueOnce(json(200, { data: { items: [{ idEntidad: 1, nombre: "E", activa: true }] } }))
      .mockResolvedValueOnce(json(403, {}));
    vi.stubGlobal("fetch", fetchMock);
    await expect(listarEntidades()).resolves.toEqual([{ idEntidad: 1, nombre: "E", activa: true }]);
    expect(fetchMock.mock.calls[0][0]).toBe("/api/admin/entidades");
    await expect(listarEntidades()).rejects.toMatchObject({ status: 403 });
  });

  it("reads restrictions that were not re-mapped and the active ones", async () => {
    const fetchMock = vi.fn()
      .mockResolvedValueOnce(json(200, { data: { idInstantanea: 2, restricciones: [{ idRestriccion: 9 }] } }))
      .mockResolvedValueOnce(json(200, { data: { idInstantanea: 2, restricciones: [{ idTramo: 1, tipo: "Bloqueo" }] } }));
    vi.stubGlobal("fetch", fetchMock);
    await expect(restriccionesSinRemapear()).resolves.toEqual([{ idRestriccion: 9 }]);
    await expect(restriccionesVigentes()).resolves.toEqual([{ idTramo: 1, tipo: "Bloqueo" }]);
    expect(fetchMock.mock.calls.map(([url]) => url)).toEqual(["/api/restricciones/sin-remapear", "/api/restricciones/vigentes"]);
  });
});
