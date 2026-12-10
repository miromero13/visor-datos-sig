import { afterEach, describe, expect, it, vi } from "vitest";
import { listarBandeja, textoLugar } from "./alertaEquipo";

/** T65 (S31, plan phases 12–13, D8): priority-ordered inbox and «calle · barrio» labels from optional API fields. */

const json = (status: number, body: unknown) => new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });
afterEach(() => vi.unstubAllGlobals());

describe("listarBandeja con orden", () => {
  it("asks the pending inbox by type priority with orden=prioridad (API 7177396)", async () => {
    const fetchMock = vi.fn().mockResolvedValue(json(200, { data: { items: [], total: 0, page: 1, pageSize: 50, restriccionesSinRemapear: 0 } }));
    vi.stubGlobal("fetch", fetchMock);
    await listarBandeja({ estados: ["Pendiente"], orden: "prioridad" });
    expect(fetchMock.mock.calls[0][0]).toBe("/api/incidentes?estado=Pendiente&orden=prioridad&page=1&pageSize=50");
  });

  it("keeps the previous URL when no order is asked", async () => {
    const fetchMock = vi.fn().mockResolvedValue(json(200, { data: { items: [], total: 0, page: 1, pageSize: 50, restriccionesSinRemapear: 0 } }));
    vi.stubGlobal("fetch", fetchMock);
    await listarBandeja({ estados: ["Pendiente"] });
    expect(fetchMock.mock.calls[0][0]).toBe("/api/incidentes?estado=Pendiente&page=1&pageSize=50");
  });
});

describe("textoLugar", () => {
  it("joins street and neighbourhood, omitting what the API did not send", () => {
    expect(textoLugar("Quinto Anillo", "Malvinas")).toBe("Quinto Anillo · Malvinas");
    expect(textoLugar("Quinto Anillo", null)).toBe("Quinto Anillo");
    expect(textoLugar(undefined, "Malvinas")).toBe("Malvinas");
    expect(textoLugar("  ", "")).toBeNull();
    expect(textoLugar(null, undefined)).toBeNull();
  });
});
