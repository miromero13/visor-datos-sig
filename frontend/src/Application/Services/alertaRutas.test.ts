import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { fechaInstantanea, formatoDistancia, formatoDuracion, pedirRuta } from "./alertaRutas";

const json = (status: number, body: unknown) => new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });
const origen = { lat: -17.7834, lon: -63.1821 };
const destino = { lat: -17.832, lon: -63.126 };
const osrmLine = { type: "LineString", coordinates: [[-63.1821, -17.7834], [-63.15, -17.8], [-63.126, -17.832]] };
const osrmOk = () => json(200, { code: "Ok", routes: [{ geometry: osrmLine, distance: 9860, duration: 855 }] });

beforeEach(() => vi.stubEnv("VITE_MAP_SERVER_URL", "https://maps.devhooh.com"));
afterEach(() => { vi.unstubAllGlobals(); vi.unstubAllEnvs(); });

describe("pedirRuta (plan §5.2)", () => {
  it("asks OSRM from the browser, then confirms the geometry with POST /api/rutas (motor osrm)", async () => {
    const fetchMock = vi.fn()
      .mockResolvedValueOnce(osrmOk())
      .mockResolvedValueOnce(json(200, { data: { motor: "osrm", resultado: "Ruta", fechaInstantaneaOsm: "2026-12-07T21:21:35+00:00", ruta: null } }));
    vi.stubGlobal("fetch", fetchMock);
    const result = await pedirRuta(origen, destino);
    expect(fetchMock.mock.calls[0][0]).toBe("https://maps.devhooh.com/osrm/route/v1/driving/-63.1821,-17.7834;-63.126,-17.832?overview=full&geometries=geojson");
    const [url, init] = fetchMock.mock.calls[1];
    expect(url).toBe("/api/rutas");
    expect(init.method).toBe("POST");
    expect(init.credentials).toBe("include");
    expect(JSON.parse(init.body)).toEqual({ origen, destino, osrm: osrmLine, canal: "Web" });
    expect(result).toEqual({ resultado: "Ruta", motor: "osrm", osrmRespondio: true, fechaInstantaneaOsm: "2026-12-07T21:21:35+00:00", ruta: { geometria: osrmLine, distanciaM: 9860, duracionS: 855 } });
  });

  it("draws the graph route when a validated restriction is on the way (motor grafo)", async () => {
    const grafoLine = { type: "LineString", coordinates: [[-63.1821, -17.7834], [-63.17, -17.81], [-63.126, -17.832]] };
    vi.stubGlobal("fetch", vi.fn()
      .mockResolvedValueOnce(osrmOk())
      .mockResolvedValueOnce(json(200, { data: { motor: "grafo", resultado: "Ruta", fechaInstantaneaOsm: "2026-12-07T21:21:35+00:00", ruta: { geometria: grafoLine, distanciaM: 10500, duracionS: 930, tramos: [] } } })));
    await expect(pedirRuta(origen, destino)).resolves.toEqual({ resultado: "Ruta", motor: "grafo", osrmRespondio: true, fechaInstantaneaOsm: "2026-12-07T21:21:35+00:00", ruta: { geometria: grafoLine, distanciaM: 10500, duracionS: 930 } });
  });

  it.each([429, 502])("calls the API with only origin and destination when OSRM answers %s (step 4)", async (status) => {
    const fetchMock = vi.fn()
      .mockResolvedValueOnce(json(status, {}))
      .mockResolvedValueOnce(json(200, { data: { motor: "grafo", resultado: "SinRuta", fechaInstantaneaOsm: "2026-12-07T21:21:35+00:00", ruta: null } }));
    vi.stubGlobal("fetch", fetchMock);
    await expect(pedirRuta(origen, destino)).resolves.toEqual({ resultado: "SinRuta", motor: "grafo", osrmRespondio: false, fechaInstantaneaOsm: "2026-12-07T21:21:35+00:00" });
    expect(JSON.parse(fetchMock.mock.calls[1][1].body)).toEqual({ origen, destino, canal: "Web" });
  });

  it("returns FueraDeRed with the point and the distance to the nearest street", async () => {
    vi.stubGlobal("fetch", vi.fn()
      .mockRejectedValueOnce(new TypeError("Failed to fetch"))
      .mockResolvedValueOnce(json(200, { data: { motor: "grafo", resultado: "FueraDeRed", fechaInstantaneaOsm: null, ruta: null, punto: "destino", nearest_cm: 41250 } })));
    await expect(pedirRuta(origen, destino)).resolves.toEqual({ resultado: "FueraDeRed", motor: "grafo", osrmRespondio: false, fechaInstantaneaOsm: null, punto: "destino", nearestCm: 41250 });
  });

  it("keeps the OSRM route and flags sinCoberturaIncidentes when outside graph coverage", async () => {
    vi.stubGlobal("fetch", vi.fn()
      .mockResolvedValueOnce(osrmOk())
      .mockResolvedValueOnce(json(200, { data: { motor: "osrm", resultado: "Ruta", fechaInstantaneaOsm: "2026-12-07T21:21:35+00:00", ruta: null, sinCoberturaIncidentes: true, punto: "destino", nearest_cm: 41250 } })));
    await expect(pedirRuta(origen, destino)).resolves.toEqual({
      resultado: "Ruta",
      motor: "osrm",
      osrmRespondio: true,
      fechaInstantaneaOsm: "2026-12-07T21:21:35+00:00",
      ruta: { geometria: osrmLine, distanciaM: 9860, duracionS: 855 },
      sinCoberturaIncidentes: true,
      puntoFuera: "destino",
    });
  });

  it("renews the session once on 401 and explains a lost session", async () => {
    const fetchMock = vi.fn()
      .mockResolvedValueOnce(osrmOk())
      .mockResolvedValueOnce(json(401, {}))
      .mockResolvedValueOnce(json(401, {}));
    vi.stubGlobal("fetch", fetchMock);
    await expect(pedirRuta(origen, destino)).rejects.toThrow("Tu sesión venció. Ingresá con Google de nuevo para pedir rutas.");
    expect(fetchMock.mock.calls[2][0]).toBe("/api/auth/alerta/refresh");
  });

  it("shows the API detail on 503", async () => {
    vi.stubGlobal("fetch", vi.fn()
      .mockResolvedValueOnce(osrmOk())
      .mockResolvedValueOnce(json(503, { detail: "El ruteo no está disponible: todavía no hay un grafo vial cargado. Volvé a intentar en unos minutos." })));
    await expect(pedirRuta(origen, destino)).rejects.toThrow("El ruteo no está disponible: todavía no hay un grafo vial cargado. Volvé a intentar en unos minutos.");
  });
});

describe("route formatting", () => {
  it("formats the OSM snapshot date in Santa Cruz time and the distance and duration", () => {
    expect(fechaInstantanea("2026-12-07T21:21:35+00:00")).toBe("07/12/2026");
    expect(fechaInstantanea("2026-12-08T02:00:00Z")).toBe("07/12/2026");
    expect(fechaInstantanea(null)).toBeNull();
    expect(formatoDistancia(9856)).toBe("9,9 km");
    expect(formatoDistancia(640)).toBe("640 m");
    expect(formatoDuracion(870)).toBe("15 min");
    expect(formatoDuracion(4000)).toBe("1 h 7 min");
  });
});
