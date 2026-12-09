import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import {
  construirHexagonosSimulados,
  evaluarUmbral,
  getAccesibilidadEquipo,
  getAccesibilidadPublica,
  getConcentracion,
  getServiciosPublicos,
  getSusceptibilidad,
  guardarEscenario,
  listarEscenarios,
  type HexagonosAccesibilidad,
} from "./alertaAnalisis";
import { ApiError } from "./alertaEquipo";

const json = (status: number, body: unknown) =>
  new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });

const fetchMock = vi.fn();

beforeEach(() => {
  fetchMock.mockReset();
  vi.stubGlobal("fetch", fetchMock);
});
afterEach(() => vi.unstubAllGlobals());

describe("alertaAnalisis API client", () => {
  it("fetches public services from GET /api/public/servicios without credentials", async () => {
    fetchMock.mockResolvedValueOnce(
      json(200, {
        data: {
          items: [{ id: "1", tipo: "Hospital", nombre: "Hospital Japonés", lat: -17.78, lon: -63.18, fuente: "OSM", fecha: "2026-12-07T00:00:00Z", osm: "way123" }],
          fuente: "OSM",
          fecha: "2026-12-07T00:00:00Z",
          nota: null,
        },
        meta: {},
      }),
    );
    const res = await getServiciosPublicos();
    expect(fetchMock).toHaveBeenCalledWith("/api/public/servicios", { signal: undefined });
    expect(res.items).toHaveLength(1);
    expect(res.fuente).toBe("OSM");
  });

  it("fetches public accessibility with servicio and optional bbox", async () => {
    fetchMock.mockResolvedValueOnce(json(200, { data: { escenario: "Actual", servicio: "Hospital", hexagonos: { type: "FeatureCollection", features: [] } }, meta: {} }));
    const res = await getAccesibilidadPublica("Hospital", [-63.2, -17.8, -63.1, -17.7]);
    expect(fetchMock).toHaveBeenCalledWith("/api/public/accesibilidad?servicio=Hospital&bbox=-63.2%2C-17.8%2C-63.1%2C-17.7", { signal: undefined });
    expect(res.escenario).toBe("Actual");
  });

  it("fetches team accessibility from GET /api/analisis/accesibilidad with credentials and surfaces ApiError on 403", async () => {
    fetchMock.mockResolvedValueOnce(json(403, { detail: "Solo Validador o Administrador." }));
    await expect(getAccesibilidadEquipo("Base", "Bomberos")).rejects.toEqual(expect.objectContaining({ status: 403 }));
    expect(fetchMock).toHaveBeenCalledWith(
      "/api/analisis/accesibilidad?escenario=Base&servicio=Bomberos",
      expect.objectContaining({ credentials: "include" }),
    );
  });

  it("lists and saves scenarios through GET/POST /api/analisis/escenarios", async () => {
    fetchMock.mockResolvedValueOnce(
      json(200, {
        data: { items: [{ id: 12, tipo: "Simulado", nombre: "Corte canal", fecha: "2026-12-09T15:00:00Z", instante: "2026-12-09T15:00:00Z", cantidadTramos: 2, grafo: { idArchivoGrafo: 7, idInstantanea: 3, sha256: "ab" }, calculoMs: 6 }] },
        meta: {},
      }),
    );
    const lista = await listarEscenarios();
    expect(lista).toHaveLength(1);
    expect(lista[0].id).toBe(12);

    fetchMock.mockResolvedValueOnce(
      json(201, {
        data: {
          escenario: { id: 13, tipo: "Simulado", nombre: "Nuevo", fecha: "2026-12-09T15:05:00Z", instante: "2026-12-09T15:00:00Z", grafo: { idArchivoGrafo: 7, idInstantanea: 3, sha256: "ab" }, sumaServicios: "cd", maxAjusteM: 250, tramos: [], calculoMs: 5 },
          resultados: { Hospital: { hexagonos: { type: "FeatureCollection", features: [] }, resumen: { celdas: 0, celdasSinRuta: 0, serviciosEnRed: 0, serviciosFueraDeRed: 0, idsServiciosFueraDeRed: [] } }, Bomberos: { hexagonos: { type: "FeatureCollection", features: [] }, resumen: { celdas: 0, celdasSinRuta: 0, serviciosEnRed: 0, serviciosFueraDeRed: 0, idsServiciosFueraDeRed: [] } } },
          calculo: { ms: 5.2, enCache: false, calculadoEn: "2026-12-09T15:05:00Z" },
        },
        meta: {},
      }),
    );
    const guardado = await guardarEscenario({
      nombre: "Nuevo",
      instante: "2026-12-09T15:00:00Z",
      tramos: [{ idTramo: 11, tipo: "Bloqueo", factor: null, desde: null, hasta: null }],
    });
    expect(guardado.escenario.id).toBe(13);
    const [url, init] = fetchMock.mock.calls[1];
    expect(url).toBe("/api/analisis/escenarios");
    expect(init.method).toBe("POST");
    expect(JSON.parse(init.body)).toEqual({
      nombre: "Nuevo",
      instante: "2026-12-09T15:00:00Z",
      tramos: [{ idTramo: 11, tipo: "Bloqueo", factor: null, desde: null, hasta: null }],
    });
  });

  it("queries Gi* concentration and susceptibility endpoints with query params", async () => {
    fetchMock.mockResolvedValueOnce(json(200, { data: { reportes: 5, zonas: { type: "FeatureCollection", features: [] } }, meta: {} }));
    await getConcentracion({ desde: "2026-11-01T00:00:00Z", hasta: "2026-12-01T00:00:00Z", categoria: "AguaDrenaje" });
    expect(fetchMock.mock.calls[0][0]).toBe("/api/analisis/concentracion?desde=2026-11-01T00%3A00%3A00Z&hasta=2026-12-01T00%3A00%3A00Z&categoria=AguaDrenaje");

    fetchMock.mockResolvedValueOnce(json(400, { detail: "El área tiene 6000 tramos; acercá el mapa." }));
    await expect(getSusceptibilidad([-63.2, -17.8, -63.1, -17.7])).rejects.toBeInstanceOf(ApiError);
  });
});

describe("evaluarUmbral and construirHexagonosSimulados (API parity)", () => {
  it("leaves population indicators null when no justified threshold is configured", () => {
    const pob = new Map([["h1", 100], ["h2", 250]]);
    const sinUmbral = evaluarUmbral([{ idHex: "h1", costoMs: 600_000, minutos: 10 }], pob, { minutos: null, justificacion: null });
    expect(sinUmbral.poblacionSobreUmbral).toBeNull();
    const sinJust = evaluarUmbral([{ idHex: "h1", costoMs: 600_000, minutos: 10 }], pob, { minutos: 15, justificacion: "   " });
    expect(sinJust.poblacionSobreUmbral).toBeNull();
  });

  it("computes poblacionSobreUmbral, poblacionSinRuta and poblacionSinDato exactly like AnalisisEndpoints.Umbral", () => {
    const pob = new Map([["h1", 100], ["h2", 250], ["h3", 400], ["h4", 50]]);
    const res = evaluarUmbral(
      [
        { idHex: "h1", costoMs: 600_000, minutos: 10 }, // <= 10 (not strictly over)
        { idHex: "h2", costoMs: 600_001, minutos: 11 }, // > 10 → sobre
        { idHex: "h3", costoMs: null, minutos: null },  // sinRuta
        // h4 missing from road cells → sinDato
      ],
      pob,
      { minutos: 10, justificacion: "Referencia técnica verificada" },
    );
    expect(res).toMatchObject({
      minutos: 10,
      justificacion: "Referencia técnica verificada",
      poblacionSobreUmbral: 250,
      poblacionSinRuta: 400,
      poblacionSinDato: 50,
    });
  });

  it("merges WASM cell costs onto base H3 polygons with exact diferenciaMinutos", () => {
    const poly = (x: number): GeoJSON.Polygon => ({ type: "Polygon", coordinates: [[[x, -17.78], [x + 0.01, -17.78], [x + 0.01, -17.79], [x, -17.78]]] });
    const baseHex: HexagonosAccesibilidad = {
      type: "FeatureCollection",
      features: [
        { type: "Feature", id: "h1", geometry: poly(-63.18), properties: { idHex: "h1", costoMs: 120_000, minutos: 2, costoMsBase: 120_000, minutosBase: 2, diferenciaMinutos: 0, poblacion: 300 } },
        { type: "Feature", id: "h2", geometry: poly(-63.17), properties: { idHex: "h2", costoMs: 180_000, minutos: 3, costoMsBase: 180_000, minutosBase: 3, diferenciaMinutos: 0, poblacion: 150 } },
      ],
    };
    const fc = construirHexagonosSimulados(
      [
        { idHex: "h1", costoMs: 300_000, minutos: 5 },
        { idHex: "h2", costoMs: null, minutos: null },
      ],
      [
        { idHex: "h1", costoMs: 120_000, minutos: 2 },
        { idHex: "h2", costoMs: 180_000, minutos: 3 },
      ],
      baseHex,
    );
    expect(fc.features).toHaveLength(2);
    expect(fc.features[0].properties).toEqual({
      idHex: "h1",
      costoMs: 300_000,
      minutos: 5,
      costoMsBase: 120_000,
      minutosBase: 2,
      diferenciaMinutos: 3,
      poblacion: 300,
    });
    expect(fc.features[1].properties).toEqual({
      idHex: "h2",
      costoMs: null,
      minutos: null,
      costoMsBase: 180_000,
      minutosBase: 3,
      diferenciaMinutos: null,
      poblacion: 150,
    });
  });
});
