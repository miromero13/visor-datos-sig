import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { listarEventosSala, obtenerLineaTiempo } from "./alertaSala";

/** Sala history (S30 C5, C6; T58). Fixtures are test data only. */

const json = (status: number, body: unknown) => new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });
let fetchMock: ReturnType<typeof vi.fn>;
beforeEach(() => { fetchMock = vi.fn(); vi.stubGlobal("fetch", fetchMock); });
afterEach(() => vi.unstubAllGlobals());

describe("listarEventosSala (C5)", () => {
  it("reads the last 6 h with the session when no date is given", async () => {
    const items = [{ id: 7, ocurridoEn: "2026-12-10T19:00:00Z", tipo: "RestriccionActivada", datos: { idTramo: 4 } }];
    fetchMock.mockResolvedValue(json(200, { data: { items }, meta: {} }));
    expect(await listarEventosSala()).toEqual(items);
    const [url, init] = fetchMock.mock.calls[0];
    expect(String(url)).toBe("/api/sala/eventos");
    expect(init?.credentials).toBe("include");
  });

  it("sends desde encoded and surfaces the API detail on errors", async () => {
    fetchMock.mockResolvedValueOnce(json(200, { data: { items: [] } }));
    await listarEventosSala("2026-12-10T12:00:00-04:00");
    expect(String(fetchMock.mock.calls[0][0])).toBe("/api/sala/eventos?desde=2026-12-10T12%3A00%3A00-04%3A00");
    fetchMock.mockResolvedValueOnce(json(400, { detail: "desde debe ser una fecha ISO 8601 con zona, por ejemplo 2026-12-10T12:00:00-04:00." }));
    await expect(listarEventosSala("ayer")).rejects.toThrow("desde debe ser una fecha ISO 8601 con zona, por ejemplo 2026-12-10T12:00:00-04:00.");
  });
});

describe("obtenerLineaTiempo (C6)", () => {
  it("reads the default window and keeps every list even when the API leaves one out", async () => {
    fetchMock.mockResolvedValue(json(200, { data: { desde: "2026-12-10T14:00:00Z", hasta: "2026-12-10T20:00:00Z", cubetas: [{ inicio: "2026-12-10T14:00:00Z", reportes: 2 }] } }));
    const datos = await obtenerLineaTiempo();
    expect(String(fetchMock.mock.calls[0][0])).toBe("/api/sala/linea-tiempo");
    expect(datos).toEqual({
      desde: "2026-12-10T14:00:00Z", hasta: "2026-12-10T20:00:00Z", cubetas: [{ inicio: "2026-12-10T14:00:00Z", reportes: 2 }],
      incidentes: [], restricciones: [], lluviaObservada: [],
    });
  });

  it("passes the window and shows the API message of a 400", async () => {
    fetchMock.mockResolvedValueOnce(json(400, { detail: "La ventana puede ser de hasta 6 horas." }));
    await expect(obtenerLineaTiempo({ desde: "2026-12-10T08:00:00Z", hasta: "2026-12-10T20:00:00Z" })).rejects.toThrow("La ventana puede ser de hasta 6 horas.");
    expect(String(fetchMock.mock.calls[0][0])).toBe("/api/sala/linea-tiempo?desde=2026-12-10T08%3A00%3A00Z&hasta=2026-12-10T20%3A00%3A00Z");
  });
});
