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

const pm = vi.hoisted(() => ({
  protocols: [] as Array<{ tiles: Map<string, unknown>; add: (p: { source: { getKey(): string } }) => void; get: (url: string) => unknown }>,
  instances: [] as Array<{ url: string; getHeader: ReturnType<typeof vi.fn> }>,
}));

vi.mock("pmtiles", () => {
  class Protocol {
    tiles = new Map<string, unknown>();
    tile = () => undefined;
    constructor() { pm.protocols.push(this); }
    add(p: { source: { getKey(): string } }) { this.tiles.set(p.source.getKey(), p); }
    get(url: string) { return this.tiles.get(url); }
  }
  class PMTiles {
    url: string;
    source: { getKey(): string };
    getHeader = vi.fn(async () => ({ minZoom: 0, maxZoom: 14 }));
    constructor(url: string) {
      this.url = url;
      this.source = { getKey: () => url };
      pm.instances.push(this);
    }
  }
  return { Protocol, PMTiles };
});

vi.mock("maplibre-gl", () => ({ setWorkerUrl: vi.fn(), addProtocol: vi.fn() }));

const styleJson = {
  version: 8,
  sources: {
    openmaptiles: { type: "vector", url: "pmtiles://https://maps.example.test/tiles/bolivia.pmtiles" },
    relieve: { type: "raster", tiles: ["https://maps.example.test/hillshade/{z}/{x}/{y}.png"] },
    otra: { type: "vector", url: "https://maps.example.test/tiles.json" },
  },
  layers: [],
};

describe("precargarMapa (T41d, S17)", () => {
  async function freshModule() {
    vi.resetModules();
    return import("./mapServer");
  }

  afterEach(() => {
    vi.unstubAllGlobals();
    document.head.querySelectorAll('link[rel="preconnect"]').forEach((link) => link.remove());
    pm.protocols.length = 0;
    pm.instances.length = 0;
  });

  it("preconnects once, fetches the style once per theme and warms the PMTiles header on the same protocol", async () => {
    vi.stubEnv("VITE_MAP_SERVER_URL", "https://maps.example.test/");
    const fetchMock = vi.fn(async () => new Response(JSON.stringify(styleJson), { status: 200 }));
    vi.stubGlobal("fetch", fetchMock);
    const { precargarMapa, loadMapLibre } = await freshModule();

    const first = precargarMapa("dark");
    expect(precargarMapa("dark")).toBe(first);
    await first;

    const links = document.head.querySelectorAll('link[rel="preconnect"]');
    expect(links).toHaveLength(1);
    expect(links[0].getAttribute("href")).toBe("https://maps.example.test");
    expect(links[0].hasAttribute("crossorigin")).toBe(true);
    expect(fetchMock).toHaveBeenCalledTimes(1);
    expect((fetchMock.mock.calls[0] as unknown[])[0]).toBe("https://maps.example.test/styles/dark.json");

    expect(pm.instances).toHaveLength(1);
    expect(pm.instances[0].url).toBe("https://maps.example.test/tiles/bolivia.pmtiles");
    expect(pm.instances[0].getHeader).toHaveBeenCalledTimes(1);
    expect(pm.protocols).toHaveLength(1);
    expect(pm.protocols[0].get("https://maps.example.test/tiles/bolivia.pmtiles")).toBe(pm.instances[0]);

    // The map then reuses the same warmed-up protocol: no second Protocol is created.
    const maplibre = await loadMapLibre();
    expect(pm.protocols).toHaveLength(1);
    expect(maplibre.addProtocol).toHaveBeenCalledTimes(1);

    await precargarMapa("dark");
    expect(fetchMock).toHaveBeenCalledTimes(1);
    expect(pm.instances[0].getHeader).toHaveBeenCalledTimes(1);

    await precargarMapa("bright");
    expect(fetchMock).toHaveBeenCalledTimes(2);
    expect((fetchMock.mock.calls[1] as unknown[])[0]).toBe("https://maps.example.test/styles/bright.json");
    expect(document.head.querySelectorAll('link[rel="preconnect"]')).toHaveLength(1);
    // The archive already registered is not fetched again.
    expect(pm.instances).toHaveLength(1);
  });

  it("swallows a failing style request so the map loads normally", async () => {
    vi.stubGlobal("fetch", vi.fn(async () => { throw new TypeError("network down"); }));
    const { precargarMapa } = await freshModule();
    await expect(precargarMapa("bright")).resolves.toBeUndefined();
    expect(pm.instances).toHaveLength(0);
  });

  it("ignores a style that is not OK and sources that are not pmtiles://", async () => {
    vi.stubGlobal("fetch", vi.fn(async () => new Response("{}", { status: 404 })));
    const { precargarMapa } = await freshModule();
    await expect(precargarMapa("bright")).resolves.toBeUndefined();
    expect(pm.instances).toHaveLength(0);

    vi.stubGlobal("fetch", vi.fn(async () => new Response(JSON.stringify({ ...styleJson, sources: { otra: styleJson.sources.otra, relieve: styleJson.sources.relieve } }), { status: 200 })));
    await expect(precargarMapa("dark")).resolves.toBeUndefined();
    expect(pm.instances).toHaveLength(0);
  });

  it("registers the pmtiles protocol exactly once when loadMapLibre() runs concurrently with precargarMapa()", async () => {
    vi.stubEnv("VITE_MAP_SERVER_URL", "https://maps.example.test/");
    vi.stubGlobal("fetch", vi.fn(async () => new Response(JSON.stringify(styleJson), { status: 200 })));
    const { precargarMapa, loadMapLibre } = await freshModule();
    await Promise.all([precargarMapa("dark"), loadMapLibre()]);
    expect(pm.protocols).toHaveLength(1);
  });

  it("produces no unhandled promise rejection from its internal chains", async () => {
    vi.stubEnv("VITE_MAP_SERVER_URL", "https://maps.example.test/");
    vi.stubGlobal("fetch", vi.fn(async () => new Response(JSON.stringify(styleJson), { status: 200 })));
    const { precargarMapa } = await freshModule();
    const unhandled: unknown[] = [];
    const handler = (reason: unknown) => unhandled.push(reason);
    const proceso = (globalThis as unknown as { process: { on(e: string, h: (r: unknown) => void): void; off(e: string, h: (r: unknown) => void): void } }).process;
    proceso.on("unhandledRejection", handler);
    await precargarMapa("dark");
    await new Promise((r) => setTimeout(r, 0));
    proceso.off("unhandledRejection", handler);
    expect(unhandled).toHaveLength(0);
  });
});
