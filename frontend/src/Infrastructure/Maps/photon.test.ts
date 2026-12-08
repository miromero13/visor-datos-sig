import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { SANTA_CRUZ_CENTER, reverseGeocode, searchAddresses } from "./photon";

const fetchMock = vi.fn();
const feature = (properties: Record<string, unknown>, coordinates: [number, number]) => ({ type: "Feature", properties, geometry: { type: "Point", coordinates } });
const json = (body: unknown, status = 200) => Promise.resolve(new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } }));

beforeEach(() => { fetchMock.mockReset(); vi.stubGlobal("fetch", fetchMock); vi.stubEnv("VITE_MAP_SERVER_URL", "https://maps.devhooh.com"); });
afterEach(() => { vi.unstubAllGlobals(); vi.unstubAllEnvs(); });

describe("Photon address search", () => {
  it("queries /photon/api on the map server biased to Santa Cruz and parses results", async () => {
    fetchMock.mockReturnValue(json({ type: "FeatureCollection", features: [
      feature({ osm_type: "W", osm_id: 485590018, name: "Avenida Marcelo Terceros Bánzer", district: "Piraí", city: "Santa Cruz de la Sierra" }, [-63.1887241, -17.7598126]),
      feature({ osm_type: "N", osm_id: 7, street: "Calle Junín", housenumber: "150", city: "Santa Cruz de la Sierra" }, [-63.18, -17.78]),
    ] }));
    const controller = new AbortController();
    const results = await searchAddresses("  avenida banzer ", controller.signal);
    const [url, init] = fetchMock.mock.calls[0];
    const parsed = new URL(url);
    expect(parsed.origin + parsed.pathname).toBe("https://maps.devhooh.com/photon/api");
    expect(parsed.searchParams.get("q")).toBe("avenida banzer");
    expect(Number(parsed.searchParams.get("lat"))).toBe(SANTA_CRUZ_CENTER.lat);
    expect(Number(parsed.searchParams.get("lon"))).toBe(SANTA_CRUZ_CENTER.lon);
    expect(init.signal).toBe(controller.signal);
    expect(results).toEqual([
      { id: "W485590018", label: "Avenida Marcelo Terceros Bánzer, Piraí, Santa Cruz de la Sierra", lat: -17.7598126, lon: -63.1887241 },
      { id: "N7", label: "Calle Junín 150, Santa Cruz de la Sierra", lat: -17.78, lon: -63.18 },
    ]);
  });

  it("does not call Photon for blank text", async () => {
    expect(await searchAddresses("   ")).toEqual([]);
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("reports the per-IP rate limit in Spanish", async () => {
    fetchMock.mockReturnValue(json({}, 429));
    await expect(searchAddresses("junin")).rejects.toThrow("Demasiadas búsquedas seguidas. Esperá un momento y probá de nuevo.");
  });

  it("reverse geocodes a point with /photon/reverse", async () => {
    fetchMock.mockReturnValue(json({ features: [feature({ osm_type: "W", osm_id: 1, street: "Calle Ayacucho", city: "Santa Cruz de la Sierra" }, [-63.18, -17.78])] }));
    const result = await reverseGeocode(-17.78, -63.18);
    const parsed = new URL(fetchMock.mock.calls[0][0]);
    expect(parsed.pathname).toBe("/photon/reverse");
    expect(parsed.searchParams.get("lat")).toBe("-17.78");
    expect(parsed.searchParams.get("lon")).toBe("-63.18");
    expect(result?.label).toBe("Calle Ayacucho, Santa Cruz de la Sierra");
  });
});
