import { afterEach, describe, expect, it, vi } from "vitest";
import {
  TRAMOS_MAX_POR_CONSULTA, derivar, fusionar, listarBandeja, listarEntidadesActivas, obtenerDetalle, obtenerTramos, rechazar, resolver, restriccionesSinRemapear,
  restriccionesVigentes, revalidarRestriccion, validar,
} from "./alertaEquipo";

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

  it("reads an incident detail with the geometry of its suggested segments", async () => {
    const geometria = { type: "FeatureCollection", features: [{ type: "Feature", id: 1, geometry: { type: "LineString", coordinates: [[-63.18, -17.78], [-63.17, -17.79]] }, properties: { idTramo: 1 } }] };
    const detalle = { incidente: { id: "a" }, tramosSugeridos: [1], tramosSugeridosGeometria: geometria, sugerenciaFusion: null, restricciones: [] };
    const fetchMock = vi.fn().mockResolvedValue(json(200, { data: detalle }));
    vi.stubGlobal("fetch", fetchMock);
    await expect(obtenerDetalle("a")).resolves.toEqual(detalle);
    expect(fetchMock.mock.calls[0][0]).toBe("/api/incidentes/a");
  });

  it("treats a detail without suggested geometry as an empty collection", async () => {
    vi.stubGlobal("fetch", vi.fn().mockResolvedValue(json(200, { data: { incidente: { id: "a" }, tramosSugeridos: [], sugerenciaFusion: null, restricciones: [] } })));
    expect((await obtenerDetalle("a")).tramosSugeridosGeometria).toEqual({ type: "FeatureCollection", features: [] });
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

  it("lists the active entities for deriving, keeping the status of a refusal and an empty list", async () => {
    const entidad = { idEntidad: 1, nombre: "E", canalOficialUrl: null, canalOficialTexto: null, verificado: false };
    const fetchMock = vi.fn()
      .mockResolvedValueOnce(json(200, { data: { items: [entidad] } }))
      .mockResolvedValueOnce(json(200, { data: { items: [] } }))
      .mockResolvedValueOnce(json(403, {}));
    vi.stubGlobal("fetch", fetchMock);
    await expect(listarEntidadesActivas()).resolves.toEqual([entidad]);
    await expect(listarEntidadesActivas()).resolves.toEqual([]);
    await expect(listarEntidadesActivas()).rejects.toMatchObject({ status: 403 });
    expect(fetchMock.mock.calls.map(([url]) => url)).toEqual(["/api/entidades/activas", "/api/entidades/activas", "/api/entidades/activas"]);
  });

  it("reads restrictions that were not re-mapped and the active ones with the geometry of their segments", async () => {
    const linea = { type: "LineString", coordinates: [[-63.18, -17.78], [-63.17, -17.79]] };
    const fetchMock = vi.fn()
      .mockResolvedValueOnce(json(200, { data: { idInstantanea: 2, restricciones: [{ idRestriccion: 9 }] } }))
      .mockResolvedValueOnce(json(200, { data: { idInstantanea: 2, restricciones: [{ idTramo: 1, tipo: "Bloqueo", geometria: linea }] } }));
    vi.stubGlobal("fetch", fetchMock);
    await expect(restriccionesSinRemapear()).resolves.toEqual([{ idRestriccion: 9 }]);
    await expect(restriccionesVigentes()).resolves.toEqual([{ idTramo: 1, tipo: "Bloqueo", geometria: linea }]);
    expect(fetchMock.mock.calls.map(([url]) => url)).toEqual(["/api/restricciones/sin-remapear", "/api/restricciones/vigentes?geometria=1"]);
  });

  it("reads segments by id in batches of the API maximum and merges the unknown ones", async () => {
    const feature = (id: number) => ({ type: "Feature", id, geometry: { type: "LineString", coordinates: [[-63.18, -17.78], [-63.17, -17.79]] }, properties: { idTramo: id } });
    const fetchMock = vi.fn((url: string) => {
      const ids = new URL(url, "http://x").searchParams.get("ids")!.split(",").map(Number);
      return Promise.resolve(json(200, { data: { type: "FeatureCollection", idInstantanea: 3, features: ids.filter((id) => id % 100 !== 0).map(feature), desconocidos: ids.filter((id) => id % 100 === 0) } }));
    });
    vi.stubGlobal("fetch", fetchMock);
    expect(TRAMOS_MAX_POR_CONSULTA).toBe(200);
    await expect(obtenerTramos([])).resolves.toEqual({ type: "FeatureCollection", features: [], desconocidos: [] });
    expect(fetchMock).not.toHaveBeenCalled();
    const ids = Array.from({ length: 250 }, (_, i) => i + 1);
    const tramos = await obtenerTramos([...ids, 5]);
    expect(fetchMock.mock.calls.map(([url]) => new URL(url, "http://x").searchParams.get("ids")!.split(",").length)).toEqual([200, 50]);
    expect(fetchMock.mock.calls[0][0]).toMatch(/^\/api\/tramos\?ids=1%2C2%2C3/);
    expect(tramos.features.map((f) => f.id)).toEqual(ids.filter((id) => id % 100 !== 0));
    expect(tramos.desconocidos).toEqual([100, 200]);
  });

  it("keeps the API message when segments are refused", async () => {
    vi.stubGlobal("fetch", vi.fn().mockResolvedValue(json(503, { detail: "El ruteo no está disponible: todavía no hay un grafo vial cargado. Volvé a intentar en unos minutos." })));
    await expect(obtenerTramos([1])).rejects.toMatchObject({ status: 503, message: "El ruteo no está disponible: todavía no hay un grafo vial cargado. Volvé a intentar en unos minutos." });
  });

  it("re-validates a restriction by re-mapping it or expiring it", async () => {
    const fetchMock = vi.fn().mockImplementation(() => Promise.resolve(json(200, { data: { restriccion: { idRestriccion: 9, activa: false }, nuevas: [] } })));
    vi.stubGlobal("fetch", fetchMock);
    await expect(revalidarRestriccion(9, { accion: "remapear", tramos: [11, 13] })).resolves.toEqual({ restriccion: { idRestriccion: 9, activa: false }, nuevas: [] });
    await revalidarRestriccion(9, { accion: "expirar" });
    expect(fetchMock.mock.calls.map(([url, init]) => [url, init.method, JSON.parse(init.body)])).toEqual([
      ["/api/restricciones/9/revalidar", "POST", { accion: "remapear", tramos: [11, 13] }],
      ["/api/restricciones/9/revalidar", "POST", { accion: "expirar" }],
    ]);
    fetchMock.mockImplementationOnce(() => Promise.resolve(json(404, { detail: "La restricción no existe o ya no está pendiente de re-validar." })));
    await expect(revalidarRestriccion(9, { accion: "expirar" })).rejects.toMatchObject({ status: 404, message: "La restricción no existe o ya no está pendiente de re-validar." });
  });
});
