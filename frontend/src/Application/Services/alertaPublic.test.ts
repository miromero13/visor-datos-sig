import { afterEach, describe, expect, it, vi } from "vitest";
import { enlaceOficial, getCatalogo, getIncidentesPublicos } from "./alertaPublic";

const json = (status: number, body: unknown) => new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });

afterEach(() => vi.unstubAllGlobals());

const derivado = {
  type: "Feature",
  id: "7f1c",
  geometry: { type: "Point", coordinates: [-63.18, -17.78] },
  properties: {
    idTipo: 3, tipo: "Calle anegada", categoria: "AguaDrenaje", estado: "Derivado", fechaValidacion: "2026-12-09T10:00:00Z", vigenteHasta: "2026-12-09T22:00:00Z",
    derivadoA: { nombre: "Entidad de prueba", etiqueta: "Derivado a Entidad de prueba", canalOficialUrl: "https://example.org/reclamos", canalOficialTexto: "Reclamos", verificado: false },
  },
};

describe("alertaPublic", () => {
  it("asks the public incidents of the visible area by bbox and category, without cookies", async () => {
    const fetchMock = vi.fn().mockResolvedValue(json(200, { data: { type: "FeatureCollection", features: [derivado] }, meta: {} }));
    vi.stubGlobal("fetch", fetchMock);
    const items = await getIncidentesPublicos([-63.2512345678, -17.8, -63.1, -17.7], "AguaDrenaje");
    expect(fetchMock.mock.calls[0][0]).toBe("/api/public/incidentes?bbox=-63.251235%2C-17.8%2C-63.1%2C-17.7&categoria=AguaDrenaje");
    expect(fetchMock.mock.calls[0][1]?.credentials).toBeUndefined();
    expect(items).toEqual([{
      id: "7f1c", lon: -63.18, lat: -17.78, idTipo: 3, tipo: "Calle anegada", categoria: "AguaDrenaje", estado: "Derivado",
      fechaValidacion: "2026-12-09T10:00:00Z", vigenteHasta: "2026-12-09T22:00:00Z", derivadoA: derivado.properties.derivadoA,
    }]);
  });

  it("omits the category when every category is shown and reports a failure honestly", async () => {
    const fetchMock = vi.fn().mockResolvedValueOnce(json(200, { data: { type: "FeatureCollection", features: [] } })).mockResolvedValueOnce(json(500, {}));
    vi.stubGlobal("fetch", fetchMock);
    await expect(getIncidentesPublicos([-63.3, -17.9, -63, -17.6], null)).resolves.toEqual([]);
    expect(fetchMock.mock.calls[0][0]).toBe("/api/public/incidentes?bbox=-63.3%2C-17.9%2C-63%2C-17.6");
    await expect(getIncidentesPublicos([-63.3, -17.9, -63, -17.6], null)).rejects.toThrow("No pudimos cargar los incidentes. Volvé a intentar en unos segundos.");
  });

  it("reads the public catalog of categories and types", async () => {
    const catalogo = { categorias: [{ categoria: "AguaDrenaje", nombre: "Agua y drenaje", tipos: [] }], avisoSeguridad: { texto: "Si hay peligro…", numerosEmergencia: [], numerosVerificados: false } };
    const fetchMock = vi.fn().mockResolvedValue(json(200, { data: catalogo, meta: {} }));
    vi.stubGlobal("fetch", fetchMock);
    await expect(getCatalogo()).resolves.toEqual(catalogo);
    expect(fetchMock.mock.calls[0][0]).toBe("/api/public/tipos-incidente");
  });

  it("only links to http(s) official channels", () => {
    expect(enlaceOficial("https://example.org/a")).toBe("https://example.org/a");
    expect(enlaceOficial("javascript:alert(1)")).toBeNull();
    expect(enlaceOficial(null)).toBeNull();
  });
});
