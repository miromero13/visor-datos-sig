import { describe, expect, it } from "vitest";

const forbiddenHosts = /tile\.openstreetmap\.org|opentopomap|arcgisonline|amazonaws/i;

describe("map sources", () => {
  it("never requests external basemap, satellite or terrain tile hosts", () => {
    const files = import.meta.glob("./**/*.{ts,tsx,css}", { eager: true, query: "?raw", import: "default" }) as Record<string, string>;
    const offenders = Object.entries(files)
      .filter(([file]) => !/\.test\.tsx?$/.test(file))
      .filter(([, source]) => forbiddenHosts.test(source))
      .map(([file]) => file);
    expect(offenders).toEqual([]);
  });

  it("no longer depends on Leaflet", () => {
    const files = import.meta.glob("./**/*.{ts,tsx}", { eager: true, query: "?raw", import: "default" }) as Record<string, string>;
    const offenders = Object.entries(files).filter(([, source]) => /from\s+["'](react-)?leaflet/.test(source)).map(([file]) => file);
    expect(offenders).toEqual([]);
  });
});
