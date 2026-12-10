import { afterEach, describe, expect, it, vi } from "vitest";
import { cargarTramosArea, type BboxTramosArea, type TramoArea } from "./alertaTramosArea";

const bbox: BboxTramosArea = [-63.19, -17.8, -63.17, -17.78];
const vista = { zoom: 14, bbox };
const tramo = (id: number, nombre: string | null = null): TramoArea => ({
  type: "Feature", id,
  geometry: { type: "LineString", coordinates: [[-63.19, -17.8], [-63.17, -17.78]] },
  properties: { idTramo: id, nombre, clase: null, longitudM: null, nivelSusceptibilidad: null, indiceSusceptibilidad: null },
});
function respuesta(features: unknown[] = [], idInstantanea: unknown = 2, idArchivoGrafo: unknown = 3, completo: unknown = true) {
  return Response.json({ data: { type: "FeatureCollection", idInstantanea, idArchivoGrafo, features }, meta: { completo } });
}
const limite = () => Response.json({ detail: "El área supera el límite de consulta. Reducí el bbox y volvé a intentar." }, { status: 422 });
function red() {
  const fetch = vi.fn<typeof globalThis.fetch>();
  vi.stubGlobal("fetch", fetch);
  return fetch;
}
function consulta(input: RequestInfo | URL) {
  const url = new URL(String(input), "https://test.invalid");
  expect(url.pathname).toBe("/api/tramos/area");
  const valores = url.searchParams.getAll("bbox");
  expect(valores).toHaveLength(1);
  expect(valores[0].length).toBeLessThanOrEqual(128);
  const [o, s, e, n] = valores[0].split(",").map(Number);
  expect(o).toBeLessThan(e);
  expect(s).toBeLessThan(n);
  expect(e).toBeLessThanOrEqual(o + 0.05);
  expect(n).toBeLessThanOrEqual(s + 0.05);
  return [o, s, e, n];
}

afterEach(() => vi.unstubAllGlobals());

describe("cargarTramosArea", () => {
  it.each([13.99, NaN, Infinity])("no consulta a zoom %s", async (zoom) => {
    const fetch = red();
    await expect(cargarTramosArea({ zoom, bbox })).resolves.toBeNull();
    expect(fetch).not.toHaveBeenCalled();
  });

  const invalidos: BboxTramosArea[] = [
    [-63, NaN, -62, -17], [-181, -18, -62, -17], [-63, -91, -62, -17],
    [-63, -18, 181, -17], [-63, -18, -62, 91], [179, -18, -179, -17],
    [-63, -18, -63, -17], [-63, -17, -62, -18],
  ];
  it.each(invalidos.map((bbox) => ({ bbox })))("rechaza bbox inválido $bbox antes de la red", async ({ bbox }) => {
    const fetch = red();
    await expect(cargarTramosArea({ zoom: 14, bbox })).rejects.toBeInstanceOf(RangeError);
    expect(fetch).not.toHaveBeenCalled();
  });

  it("consulta en el umbral con sesión, señal y el ancho máximo exacto; un vacío es completo", async () => {
    const fetch = red().mockImplementation(async () => respuesta());
    const signal = new AbortController().signal;
    // The backend compares max > min + 0.05, not the difference in decimal arithmetic.
    const exacto: BboxTramosArea = [-63.20, -17.80, -63.20 + 0.05, -17.80 + 0.05];
    await expect(cargarTramosArea({ zoom: 14, bbox: exacto }, signal)).resolves.toEqual({
      type: "FeatureCollection", idInstantanea: 2, idArchivoGrafo: 3, features: [],
    });
    expect(fetch).toHaveBeenCalledTimes(1);
    expect(consulta(fetch.mock.calls[0][0])).toEqual(exacto);
    expect(fetch.mock.calls[0][1]).toMatchObject({ signal, credentials: "include", cache: "no-store" });
  });

  it("divide ancho y alto antes de la red y cubre las cuatro partes sin huecos", async () => {
    const fetch = red().mockImplementation(async () => respuesta());
    await cargarTramosArea({ zoom: 14, bbox: [0, 0, 0.08, 0.08] });
    expect(fetch.mock.calls.map(([url]) => consulta(url))).toEqual([
      [0, 0, 0.04, 0.04], [0, 0.04, 0.04, 0.08], [0.04, 0, 0.08, 0.04], [0.04, 0.04, 0.08, 0.08],
    ]);
  });

  it("con 422 divide sin inferir el límite, y deduplica por IdTramo en orden estable conservando datos reales", async () => {
    const fetch = red().mockResolvedValueOnce(limite()).mockResolvedValueOnce(limite())
      .mockResolvedValueOnce(respuesta([tramo(9)])).mockResolvedValueOnce(respuesta([tramo(9), tramo(20)]))
      .mockResolvedValueOnce(respuesta([tramo(4, "Doble Vía"), tramo(9, "duplicado")]));
    const resultado = await cargarTramosArea({ zoom: 14, bbox: [0, 0, 0.04, 0.04] });
    expect(fetch.mock.calls.map(([url]) => consulta(url))).toEqual([
      [0, 0, 0.04, 0.04], [0, 0, 0.02, 0.04], [0, 0, 0.02, 0.02], [0, 0.02, 0.02, 0.04], [0.02, 0, 0.04, 0.04],
    ]);
    expect(resultado?.features).toEqual([tramo(4, "Doble Vía"), tramo(9), tramo(20)]);
  });

  it("mantiene acotado un 422 persistente y no intenta un viewport mundial", async () => {
    const fetch = red().mockImplementation(async () => limite());
    await expect(cargarTramosArea(vista)).rejects.toMatchObject({ status: 422 });
    expect(fetch).toHaveBeenCalledTimes(6);
    fetch.mockClear();
    await expect(cargarTramosArea({ zoom: 14, bbox: [-180, -90, 180, 90] })).rejects.toMatchObject({ status: 422 });
    expect(fetch).not.toHaveBeenCalled();
  });

  it("limita el número total de consultas y no devuelve los lotes ya completos", async () => {
    const fetch = red().mockImplementation(async (url) => {
      const [o, s, e, n] = consulta(url);
      return (e - o) * (n - s) > 0.000052 ? limite() : respuesta([tramo(1)]);
    });
    await expect(cargarTramosArea({ zoom: 14, bbox: [0, 0, 0.04, 0.04] })).rejects.toMatchObject({ status: 422 });
    expect(fetch).toHaveBeenCalledTimes(32);
  });

  it.each([[4, 3], [2, 4]])("rechaza el conjunto si el segundo lote cambia a versión %s/%s, aun vacío", async (idInstantanea, idArchivoGrafo) => {
    const fetch = red().mockResolvedValueOnce(limite()).mockResolvedValueOnce(respuesta([tramo(4)]))
      .mockResolvedValueOnce(respuesta([], idInstantanea, idArchivoGrafo));
    await expect(cargarTramosArea(vista)).rejects.toMatchObject({ codigo: "version-mixta" });
    expect(fetch).toHaveBeenCalledTimes(3);
  });

  const invalida = [
    ["JSON inválido", () => new Response("not json")],
    ["no marcado completo", () => respuesta([], 2, 3, false)],
    ["sin instantánea", () => Response.json({ data: { type: "FeatureCollection", idArchivoGrafo: 3, features: [] }, meta: { completo: true } })],
    ["archivo inseguro", () => respuesta([], 2, Number.MAX_SAFE_INTEGER + 1)],
    ["IDs en desacuerdo", () => respuesta([{ ...tramo(4), id: 3 }])],
    ["IdTramo inseguro", () => respuesta([tramo(Number.MAX_SAFE_INTEGER + 1)])],
    ["coordenada inválida", () => respuesta([{ ...tramo(4), geometry: { type: "LineString", coordinates: [[181, 0], [0, 0]] } }])],
    ["metadato inválido", () => respuesta([{ ...tramo(4), properties: { ...tramo(4).properties, nivelSusceptibilidad: "muy alta" } }])],
  ] as const;
  it.each(invalida)("rechaza toda la respuesta tras un lote válido: %s", async (_caso, fabrica) => {
    const fetch = red().mockResolvedValueOnce(limite()).mockResolvedValueOnce(respuesta([tramo(4)])).mockResolvedValueOnce(fabrica());
    await expect(cargarTramosArea(vista)).rejects.toMatchObject({ codigo: "respuesta-invalida" });
    expect(fetch).toHaveBeenCalledTimes(3);
  });

  it.each([400, 403, 503])("conserva el estado y detail HTTP %s, sin subdividir", async (status) => {
    const fetch = red().mockResolvedValue(Response.json({ detail: "Detalle de la API" }, { status }));
    await expect(cargarTramosArea(vista)).rejects.toMatchObject({ status, message: "Detalle de la API" });
    expect(fetch).toHaveBeenCalledTimes(1);
  });

  it("cancela el resto del árbol aunque transporte devuelva 422 tras abortar", async () => {
    const abort = new AbortController();
    const fetch = red().mockImplementation(async () => {
      abort.abort();
      return limite();
    });
    await expect(cargarTramosArea(vista, abort.signal)).rejects.toMatchObject({ name: "AbortError" });
    expect(fetch).toHaveBeenCalledTimes(1);
  });

  it("una señal ya cancelada no toca la red", async () => {
    const fetch = red();
    const abort = new AbortController();
    abort.abort();
    await expect(cargarTramosArea(vista, abort.signal)).rejects.toMatchObject({ name: "AbortError" });
    expect(fetch).not.toHaveBeenCalled();
  });
});
