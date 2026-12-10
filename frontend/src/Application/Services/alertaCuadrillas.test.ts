import { afterEach, describe, expect, it, vi } from "vitest";
import { ApiError } from "./alertaEquipo";
import {
  ESTADOS_ORDEN, cancelarOrden, crearOrden, generaOrden, listarCuadrillas, listarOrdenes, listarOrdenesAbiertas, obtenerOrden, reasignarOrden, rangoFechas,
} from "./alertaCuadrillas";

const json = (status: number, body: unknown) => new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });
afterEach(() => vi.unstubAllGlobals());

const orden = (id: string, estado = "Asignada") => ({ id, estado, incidente: { id: `i-${id}`, lat: -17.78, lon: -63.18 }, cuadrilla: { id: "c1", nombre: "Ana" } });

describe("alertaCuadrillas", () => {
  it("lists the crews a validator can assign, with cookies", async () => {
    const items = [{ idCuenta: "c1", nombre: "Ana", ordenesAbiertas: 2 }];
    const fetchMock = vi.fn().mockResolvedValue(json(200, { data: { items } }));
    vi.stubGlobal("fetch", fetchMock);
    await expect(listarCuadrillas()).resolves.toEqual(items);
    expect(fetchMock.mock.calls[0][0]).toBe("/api/cuadrillas/cuentas");
    expect(fetchMock.mock.calls[0][1].credentials).toBe("include");
  });

  it("creates an order from an incident and returns the API detail of a 409 or 422 as is", async () => {
    const fetchMock = vi.fn()
      .mockResolvedValueOnce(json(201, { data: orden("o1") }))
      .mockResolvedValueOnce(json(409, { detail: "El incidente ya tiene una orden abierta. Reasignala o cancelala antes de crear otra." }))
      .mockResolvedValueOnce(json(422, { detail: "La cuenta elegida no es una cuadrilla activa." }));
    vi.stubGlobal("fetch", fetchMock);

    await expect(crearOrden({ idIncidente: "i1", idCuenta: "c1", prioridad: "Alta", indicaciones: "Llevar sonda" })).resolves.toMatchObject({ id: "o1" });
    const [url, init] = fetchMock.mock.calls[0];
    expect([url, init.method, JSON.parse(init.body)]).toEqual(["/api/cuadrillas/ordenes", "POST", { idIncidente: "i1", idCuenta: "c1", prioridad: "Alta", indicaciones: "Llevar sonda" }]);
    const conflicto = await crearOrden({ idIncidente: "i1", idCuenta: "c1", prioridad: "Alta" }).catch((e: unknown) => e);
    expect(conflicto).toBeInstanceOf(ApiError);
    expect([(conflicto as ApiError).status, (conflicto as ApiError).message]).toEqual([409, "El incidente ya tiene una orden abierta. Reasignala o cancelala antes de crear otra."]);
    await expect(crearOrden({ idIncidente: "i1", idCuenta: "x", prioridad: "Baja" })).rejects.toThrow("La cuenta elegida no es una cuadrilla activa.");
  });

  it("lists orders with several states, the crew, the dates and the page", async () => {
    const fetchMock = vi.fn().mockImplementation(() => Promise.resolve(json(200, { data: { items: [], total: 0, page: 2, pageSize: 20 } })));
    vi.stubGlobal("fetch", fetchMock);
    await listarOrdenes({ estados: ["Asignada", "Observada"], cuenta: "c1", desde: "2026-12-01T00:00:00-04:00", hasta: "2026-12-10T00:00:00-04:00", page: 2, pageSize: 20 });
    const url = new URL(fetchMock.mock.calls[0][0], "http://x");
    expect(url.pathname).toBe("/api/cuadrillas/ordenes");
    expect(Object.fromEntries(url.searchParams)).toEqual({ estado: "Asignada,Observada", cuenta: "c1", desde: "2026-12-01T00:00:00-04:00", hasta: "2026-12-10T00:00:00-04:00", page: "2", pageSize: "20" });
    await listarOrdenes({ estados: [] });
    expect(fetchMock.mock.calls[1][0]).toBe("/api/cuadrillas/ordenes?page=1&pageSize=20");
  });

  it("turns the date inputs into a Santa Cruz day range (desde included, hasta excluded)", () => {
    expect(rangoFechas("2026-12-01", "2026-12-09")).toEqual({ desde: "2026-12-01T00:00:00-04:00", hasta: "2026-12-10T00:00:00-04:00" });
    expect(rangoFechas("", "2026-12-31")).toEqual({ desde: undefined, hasta: "2027-01-01T00:00:00-04:00" });
    expect(rangoFechas("", "")).toEqual({ desde: undefined, hasta: undefined });
  });

  it("loads every open order page by page for the map", async () => {
    const fetchMock = vi.fn()
      .mockResolvedValueOnce(json(200, { data: { items: [orden("a"), orden("b", "Observada")], total: 3, page: 1, pageSize: 2 } }))
      .mockResolvedValueOnce(json(200, { data: { items: [orden("c")], total: 3, page: 2, pageSize: 2 } }));
    vi.stubGlobal("fetch", fetchMock);
    expect((await listarOrdenesAbiertas(2)).map((o) => o.id)).toEqual(["a", "b", "c"]);
    expect(fetchMock.mock.calls.map(([u]) => String(u))).toEqual([
      "/api/cuadrillas/ordenes?estado=Asignada%2CObservada&page=1&pageSize=2",
      "/api/cuadrillas/ordenes?estado=Asignada%2CObservada&page=2&pageSize=2",
    ]);
  });

  it("reads an order with its executions, cancels with a reason and reassigns", async () => {
    const fetchMock = vi.fn().mockImplementation(() => Promise.resolve(json(200, { data: { ...orden("o1"), ejecuciones: [] } })));
    vi.stubGlobal("fetch", fetchMock);
    await expect(obtenerOrden("o1")).resolves.toMatchObject({ id: "o1", ejecuciones: [] });
    await cancelarOrden("o1", "Lo resolvió el municipio");
    await cancelarOrden("o1");
    await reasignarOrden("o1", "c2");
    expect(fetchMock.mock.calls.map(([u, init]) => [String(u), init?.method ?? "GET", init?.body ? JSON.parse(init.body) : null])).toEqual([
      ["/api/cuadrillas/ordenes/o1", "GET", null],
      ["/api/cuadrillas/ordenes/o1/cancelar", "POST", { motivo: "Lo resolvió el municipio" }],
      ["/api/cuadrillas/ordenes/o1/cancelar", "POST", {}],
      ["/api/cuadrillas/ordenes/o1/reasignar", "POST", { idCuenta: "c2" }],
    ]);
  });

  it("follows each type's «Genera orden de cuadrilla» switch (T74), never its code, and knows the order states", () => {
    expect(ESTADOS_ORDEN).toEqual(["Asignada", "Observada", "Completada", "Cancelada"]);
    const tipo = (codigo: string, generaOrdenCuadrilla?: boolean) => ({ codigo, generaOrdenCuadrilla });
    expect(generaOrden(tipo("CalleAnegada", true))).toBe(true);
    expect(generaOrden(tipo("Bache", true))).toBe(true);
    expect(generaOrden(tipo("SumideroTapado", false))).toBe(false);
    // An older API without the field offers no order; the API still decides with 422.
    expect(generaOrden(tipo("SumideroTapado"))).toBe(false);
    expect(generaOrden(undefined)).toBe(false);
    expect(generaOrden(null)).toBe(false);
  });
});
