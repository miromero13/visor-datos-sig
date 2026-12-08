import { afterEach, describe, expect, it, vi } from "vitest";
import { DEFAULT_MAP_SERVER_URL, MAP_ATTRIBUTION, MAP_ATTRIBUTION_TEXT, basemapStyle, mapServerUrl, mapStyleUrl } from "./mapServer";

afterEach(() => vi.unstubAllEnvs());

describe("map server configuration", () => {
  it("defaults to maps.devhooh.com when VITE_MAP_SERVER_URL is not set", () => {
    vi.stubEnv("VITE_MAP_SERVER_URL", "");
    expect(DEFAULT_MAP_SERVER_URL).toBe("https://maps.devhooh.com");
    expect(mapServerUrl()).toBe("https://maps.devhooh.com");
    expect(mapStyleUrl()).toBe("https://maps.devhooh.com/styles/bright.json");
    expect(mapStyleUrl("dark")).toBe("https://maps.devhooh.com/styles/dark.json");
  });

  it("uses the configured map server without a trailing slash", () => {
    vi.stubEnv("VITE_MAP_SERVER_URL", "https://maps.example.test/ ");
    expect(mapServerUrl()).toBe("https://maps.example.test");
    expect(mapStyleUrl("bright")).toBe("https://maps.example.test/styles/bright.json");
    expect(basemapStyle("dark")).toBe("https://maps.example.test/styles/dark.json");
  });

  it("offers a plain background without any remote tiles when the basemap is off", () => {
    const style = basemapStyle("none");
    expect(typeof style).toBe("object");
    expect(style).toMatchObject({ version: 8, sources: {} });
  });

  it("carries the mandatory OpenStreetMap and OpenMapTiles attribution", () => {
    expect(MAP_ATTRIBUTION.join(" ")).toContain("OpenStreetMap</a> contributors");
    expect(MAP_ATTRIBUTION.join(" ")).toContain("OpenMapTiles</a>");
    expect(MAP_ATTRIBUTION_TEXT).toBe("© OpenStreetMap contributors · © OpenMapTiles");
  });
});
