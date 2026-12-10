import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { fechaInstantanea, formatoDistancia, formatoDuracion, pedirRuta } from "./alertaRutas";

const json = (status: number, body: unknown) => new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });
const origen = { lat: -17.7834, lon: -63.1821 };
const destino = { lat: -17.832, lon: -63.126 };
const osrmLine = { type: "LineString", coordinates: [[-63.1821, -17.7834], [-63.15, -17.8], [-63.126, -17.832]] };
const osrmOk = () => json(200, { code: "Ok", routes: [{ geometry: osrmLine, distance: 9860, duration: 855 }] });

beforeEach(() => vi.stubEnv("VITE_MAP_SERVER_URL", "https://maps.devhooh.com"));
afterEach(() => { vi.unstubAllGlobals(); vi.unstubAllEnvs(); });

describe("pedirRuta (motor Rust unificado + respaldo OSRM fuera de cobertura)", () => {
  it("routes directly through POST /api/rutas with the Rust graph inside coverage without calling OSRM first", async () => {
    const grafoLine = { type: "LineString", coordinates: [[-63.1821, -17.7834], [-63.17, -17.81], [-63.126, -17.832]] };
    const fetchMock = vi.fn()
      .mockResolvedValueOnce(json(200, { data: { motor: "grafo", resultado: "Ruta", fechaInstantaneaOsm: "2026-12-07T21:21:35+00:00", ruta: { geometria: grafoLine, distanciaM: 10500, duracionS: 930, tramos: [] } } }));
    vi.stubGlobal("fetch", fetchMock);
    const result = await pedirRuta(origen, destino);
    expect(fetchMock).toHaveBeenCalledTimes(1);
    const [url, init] = fetchMock.mock.calls[0];
    expect(url).toBe("/api/rutas");
    expect(init.method).toBe("POST");
    expect(init.credentials).toBe("include");
    expect(JSON.parse(init.body)).toEqual({ origen, destino, canal: "Web" });
    expect(result).toEqual({ resultado: "Ruta", motor: "grafo", osrmRespondio: true, fechaInstantaneaOsm: "2026-12-07T21:21:35+00:00", ruta: { geometria: grafoLine, distanciaM: 10500, duracionS: 930 } });
  });

  it("returns SinRuta without falling back to OSRM", async () => {
    const fetchMock = vi.fn()
      .mockResolvedValueOnce(json(200, { data: { motor: "grafo", resultado: "SinRuta", fechaInstantaneaOsm: "2026-12-07T21:21:35+00:00", ruta: null } }));
    vi.stubGlobal("fetch", fetchMock);
    await expect(pedirRuta(origen, destino)).resolves.toEqual({ resultado: "SinRuta", motor: "grafo", osrmRespondio: true, fechaInstantaneaOsm: "2026-12-07T21:21:35+00:00" });
    expect(fetchMock).toHaveBeenCalledTimes(1);
  });

  it("returns FueraDeRed with the point and distance when both graph and OSRM fail", async () => {
    vi.stubGlobal("fetch", vi.fn()
      .mockResolvedValueOnce(json(200, { data: { motor: "grafo", resultado: "FueraDeRed", fechaInstantaneaOsm: null, ruta: null, punto: "destino", nearest_cm: 41250 } }))
      .mockRejectedValueOnce(new TypeError("Failed to fetch")));
    await expect(pedirRuta(origen, destino)).resolves.toEqual({ resultado: "FueraDeRed", motor: "grafo", osrmRespondio: false, fechaInstantaneaOsm: null, punto: "destino", nearestCm: 41250 });
  });

  it("stitches Rust detour inside Santa Cruz when outside graph coverage enters the network, and falls back to pure OSRM far away", async () => {
    const stitchedLine = { type: "LineString", coordinates: [[-63.1821, -17.7834], [-63.16, -17.80], [-63.126, -17.832]] };
    const fetchMock = vi.fn()
      .mockResolvedValueOnce(json(200, { data: { motor: "grafo", resultado: "FueraDeRed", fechaInstantaneaOsm: "2026-12-07T21:21:35+00:00", ruta: null, punto: "destino", nearest_cm: 41250 } }))
      .mockResolvedValueOnce(osrmOk())
      .mockResolvedValueOnce(json(200, { data: { motor: "grafo", resultado: "Ruta", fechaInstantaneaOsm: "2026-12-07T21:21:35+00:00", sinCoberturaIncidentes: true, coberturaParcial: true, punto: "destino", ruta: { geometria: stitchedLine, distanciaM: 11200, duracionS: 990, tramos: [] } } }));
    vi.stubGlobal("fetch", fetchMock);
    await expect(pedirRuta(origen, destino)).resolves.toEqual({
      resultado: "Ruta",
      motor: "grafo",
      osrmRespondio: true,
      fechaInstantaneaOsm: "2026-12-07T21:21:35+00:00",
      ruta: { geometria: stitchedLine, distanciaM: 11200, duracionS: 990 },
      sinCoberturaIncidentes: true,
      coberturaParcial: true,
      puntoFuera: "destino",
    });
    expect(fetchMock.mock.calls[1][0]).toBe("https://maps.devhooh.com/osrm/route/v1/driving/-63.1821,-17.7834;-63.126,-17.832?overview=full&geometries=geojson");
    expect(JSON.parse(fetchMock.mock.calls[2][1].body)).toEqual({ origen, destino, osrm: osrmLine, canal: "Web", preferirGrafo: true });
  });

  const sinRutaSegura = "No pudimos calcular una ruta que evite las calles bloqueadas. Probá de nuevo en un momento.";
  const fueraDeRed = () => json(200, { data: { motor: "grafo", resultado: "FueraDeRed", fechaInstantaneaOsm: "2026-12-07T21:21:35+00:00", ruta: null, punto: "destino", nearest_cm: 41250 } });
  const conflicto = () => json(409, { codigo: "SinRutaSegura", detail: sinRutaSegura });

  it("draws the OSRM geometry only when the API confirmed it avoids every block (motor osrm after the stitch request)", async () => {
    vi.stubGlobal("fetch", vi.fn()
      .mockResolvedValueOnce(fueraDeRed())
      .mockResolvedValueOnce(osrmOk())
      .mockResolvedValueOnce(json(200, { data: { motor: "osrm", resultado: "Ruta", fechaInstantaneaOsm: "2026-12-07T21:21:35+00:00", sinCoberturaIncidentes: true, punto: "destino", ruta: null } })));
    await expect(pedirRuta(origen, destino)).resolves.toMatchObject({ resultado: "Ruta", motor: "osrm", ruta: { geometria: osrmLine, distanciaM: 9860, duracionS: 855 }, puntoFuera: "destino" });
  });

  it("never draws raw OSRM when the stitch request fails: it explains that no block-free route could be computed", async () => {
    for (const falla of [() => json(500, { detail: "x" }), () => Promise.reject(new TypeError("Failed to fetch"))]) {
      vi.stubGlobal("fetch", vi.fn().mockResolvedValueOnce(fueraDeRed()).mockResolvedValueOnce(osrmOk()).mockImplementationOnce(falla));
      await expect(pedirRuta(origen, destino)).rejects.toThrow(sinRutaSegura);
    }
  });

  it("shows no route when the API answers 409 SinRutaSegura, on the first or the stitch request", async () => {
    vi.stubGlobal("fetch", vi.fn().mockResolvedValueOnce(conflicto()));
    await expect(pedirRuta(origen, destino)).rejects.toThrow(sinRutaSegura);
    const fetchMock = vi.fn().mockResolvedValueOnce(fueraDeRed()).mockResolvedValueOnce(osrmOk()).mockResolvedValueOnce(conflicto());
    vi.stubGlobal("fetch", fetchMock);
    await expect(pedirRuta(origen, destino)).rejects.toThrow(sinRutaSegura);
    expect(fetchMock).toHaveBeenCalledTimes(3);
  });

  it("asks the API to check an OSRM route before drawing it when the first answer has no geometry", async () => {
    const fetchMock = vi.fn()
      .mockResolvedValueOnce(json(200, { data: { motor: "osrm", resultado: "Ruta", fechaInstantaneaOsm: null, ruta: null, sinCoberturaIncidentes: true } }))
      .mockResolvedValueOnce(osrmOk())
      .mockResolvedValueOnce(conflicto());
    vi.stubGlobal("fetch", fetchMock);
    await expect(pedirRuta(origen, destino)).rejects.toThrow(sinRutaSegura);
    expect(JSON.parse(fetchMock.mock.calls[2][1].body)).toEqual({ origen, destino, osrm: osrmLine, canal: "Web" });
  });

  it("renews the session once on 401 and explains a lost session", async () => {
    const fetchMock = vi.fn()
      .mockResolvedValueOnce(json(401, {}))
      .mockResolvedValueOnce(json(401, {}));
    vi.stubGlobal("fetch", fetchMock);
    await expect(pedirRuta(origen, destino)).rejects.toThrow("Tu sesión venció. Ingresá con Google de nuevo para pedir rutas.");
    expect(fetchMock.mock.calls[1][0]).toBe("/api/auth/alerta/refresh");
  });

  it("shows the API detail on 503", async () => {
    vi.stubGlobal("fetch", vi.fn()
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
