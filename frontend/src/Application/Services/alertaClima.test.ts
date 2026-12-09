import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { crearOrdenPreventiva, getAlertaLluvia, guardarUmbrales, obtenerPrioridades, obtenerUmbrales, sondearAhora } from "./alertaClima";
import { ApiError } from "./alertaEquipo";

/** Rain alert client (T34; backend `docs/alerta-lluvia.md`). Fixtures are test data only. */

const json = (status: number, body: unknown) => new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });
const alerta = { nivel: "SinUmbralCalibrado", alertaActiva: false, aplicaA: "AguaDrenaje", mensaje: "Sin umbral calibrado: los umbrales de lluvia todavía no fueron calibrados con eventos históricos.", lluviaObservadaMm: 0.4, precipitacionMm: 12.5, precipitacionMaxHorariaMm: 3.1, umbralMm: null, fuenteUmbral: null, fuente: "Open-Meteo (https://open-meteo.com)", fechaPronostico: "2026-12-09T14:00:00Z", vigenteDesde: "2026-12-09T14:00:00Z", vigenteHasta: "2026-12-10T14:00:00Z", desactualizado: false, atribucion: "Datos meteorológicos de Open-Meteo (CC BY 4.0)" };
let fetchMock: ReturnType<typeof vi.fn>;
const llamada = (i = 0) => { const [url, init] = fetchMock.mock.calls[i]; return { url: String(url), method: init?.method ?? "GET", body: init?.body ? JSON.parse(String(init.body)) : undefined, credentials: init?.credentials }; };

beforeEach(() => { fetchMock = vi.fn(); vi.stubGlobal("fetch", fetchMock); });
afterEach(() => vi.unstubAllGlobals());

describe("alertaClima", () => {
  it("reads the public rain alert without cookies", async () => {
    fetchMock.mockResolvedValue(json(200, { data: alerta, meta: {} }));
    expect(await getAlertaLluvia()).toEqual(alerta);
    expect(llamada()).toMatchObject({ url: "/api/public/clima/alerta", method: "GET" });
    expect(llamada().credentials).toBeUndefined();
  });

  it("passes the API detail of a failed public read, or a fixed message", async () => {
    fetchMock.mockResolvedValueOnce(json(503, { detail: "El servicio de alerta de lluvia no está disponible. Volvé a intentar en unos minutos." }));
    await expect(getAlertaLluvia()).rejects.toThrow("El servicio de alerta de lluvia no está disponible. Volvé a intentar en unos minutos.");
    fetchMock.mockResolvedValueOnce(new Response("", { status: 500 }));
    await expect(getAlertaLluvia()).rejects.toThrow("No pudimos cargar la alerta de lluvia. Volvé a intentar en unos minutos.");
  });

  it("reads the prioritized drainage list and creates a preventive order with the element", async () => {
    fetchMock.mockResolvedValueOnce(json(200, { data: { alertaActiva: true, mensaje: "m", alerta, items: [] } }));
    expect((await obtenerPrioridades()).mensaje).toBe("m");
    expect(llamada(0)).toMatchObject({ url: "/api/clima/alerta/prioridades", credentials: "include" });

    fetchMock.mockResolvedValueOnce(json(201, { data: { id: "o1" } }));
    await crearOrdenPreventiva({ idCuenta: "c-ana", prioridad: "Alta", idElemento: "17", tipoElemento: "canal", nombreElemento: "Canal Isuto" });
    expect(llamada(1)).toEqual({ url: "/api/clima/alerta/ordenes-preventivas", method: "POST", credentials: "include", body: { idCuenta: "c-ana", prioridad: "Alta", idElemento: "17", tipoElemento: "canal", nombreElemento: "Canal Isuto" } });

    fetchMock.mockResolvedValueOnce(json(409, { detail: "No hay una alerta de lluvia activa para crear órdenes preventivas." }));
    const error = await crearOrdenPreventiva({ idCuenta: "c-ana", prioridad: "Alta" }).catch((e) => e);
    expect(error).toBeInstanceOf(ApiError);
    expect(error).toMatchObject({ status: 409, message: "No hay una alerta de lluvia activa para crear órdenes preventivas." });
  });

  it("reads and saves the thresholds and polls Open-Meteo on demand", async () => {
    fetchMock.mockResolvedValueOnce(json(200, { data: { calibrado: false, umbrales: [] } }));
    await obtenerUmbrales();
    expect(llamada(0)).toMatchObject({ url: "/api/admin/clima/umbrales", method: "GET" });

    fetchMock.mockResolvedValueOnce(json(200, { data: { calibrado: true, umbrales: [] } }));
    const umbrales = [{ nivel: "Amarilla", umbralMm: 30, ventanaHoras: 24, fuente: "Registro SENAMHI 2019–2025", fechaCalibracion: "2026-12-01" }];
    await guardarUmbrales(umbrales);
    expect(llamada(1)).toMatchObject({ url: "/api/admin/clima/umbrales", method: "PUT", body: { umbrales } });

    fetchMock.mockResolvedValueOnce(json(200, { data: alerta }));
    expect(await sondearAhora()).toEqual(alerta);
    expect(llamada(2)).toMatchObject({ url: "/api/admin/clima/sondear", method: "POST" });
  });
});
