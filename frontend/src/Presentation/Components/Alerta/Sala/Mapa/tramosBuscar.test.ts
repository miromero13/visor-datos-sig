import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { BUSCAR_TRAMOS_MIN, buscarTramosPorNombre } from "./tramosBuscar";

/** Street search for the palette (C2 `GET /api/tramos/buscar`; T54, S29/S30). Fixtures are test data only. */

const json = (status: number, body: unknown) => new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });
let fetchMock: ReturnType<typeof vi.fn>;
beforeEach(() => { fetchMock = vi.fn(); vi.stubGlobal("fetch", fetchMock); });
afterEach(() => vi.unstubAllGlobals());

const item = { idTramo: 41, nombre: "Avenida Cañoto", clase: "primary", longitudM: 120, distanciaM: 350, geometria: { type: "LineString", coordinates: [[-63.18, -17.78], [-63.17, -17.77]] }, nivelSusceptibilidad: "alta", indiceSusceptibilidad: 0.8 };

describe("buscarTramosPorNombre", () => {
  it("asks the team API with the query, the reference point and the limit, with the session cookies", async () => {
    fetchMock.mockResolvedValue(json(200, { data: { items: [item] }, meta: {} }));
    expect(await buscarTramosPorNombre("  cañoto ", { lat: -17.78, lon: -63.18 })).toEqual([item]);
    const [url, init] = fetchMock.mock.calls[0];
    const u = new URL(String(url), "http://x");
    expect(u.pathname).toBe("/api/tramos/buscar");
    expect(Object.fromEntries(u.searchParams)).toEqual({ q: "cañoto", lat: "-17.78", lon: "-63.18", limite: "8" });
    expect(init.credentials).toBe("include");
  });

  it("does not call the API below 2 characters", async () => {
    expect(BUSCAR_TRAMOS_MIN).toBe(2);
    expect(await buscarTramosPorNombre(" a ")).toEqual([]);
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("returns no streets without a published graph (503) and passes other errors", async () => {
    fetchMock.mockResolvedValueOnce(json(503, { detail: "Todavía no hay un grafo vial publicado." }));
    expect(await buscarTramosPorNombre("junin")).toEqual([]);
    fetchMock.mockResolvedValueOnce(json(400, { detail: "Indicá al menos 2 letras." }));
    await expect(buscarTramosPorNombre("junin")).rejects.toThrow("Indicá al menos 2 letras.");
  });
});
