import { describe, expect, it, vi } from "vitest";

const control = vi.hoisted(() => ({ fail: true }));
const maplibreMock = vi.hoisted(() => ({
  setWorkerUrl: vi.fn(),
  addProtocol: vi.fn(() => { if (control.fail) throw new Error("boom"); }),
}));
vi.mock("maplibre-gl", () => maplibreMock);
vi.mock("pmtiles", () => ({ Protocol: class { tile = () => undefined; } }));

describe("loadMapLibre resets its cached protocol promise after a failure (T41d, S17)", () => {
  it("lets a retry succeed after addProtocol throws the first time", async () => {
    vi.resetModules();
    const mod = await import("./mapServer");
    await expect(mod.loadMapLibre()).rejects.toThrow("boom");
    control.fail = false;
    const lib = await mod.loadMapLibre();
    expect(lib && typeof lib === "object").toBe(true);
    expect(maplibreMock.addProtocol).toHaveBeenCalledTimes(2);
  });
});
