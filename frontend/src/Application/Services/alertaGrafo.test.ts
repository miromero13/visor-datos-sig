import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { GrafoInvalido, GrafoNoDisponible, cargarGrafoVigente, cargarRestriccionesVigentes, sha256Hex, type CacheGrafo } from "./alertaGrafo";
import { ApiError } from "./alertaEquipo";
import { cacheEnMemoria } from "@/Infrastructure/Storage/grafoCache";

const json = (status: number, body: unknown) => new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });
const bytes = new TextEncoder().encode("grafo de prueba v1");
// sha256("grafo de prueba v1"), computed independently in the test with SubtleCrypto below.
let sha = "";
const meta = () => ({ idArchivoGrafo: 7, idInstantanea: 3, versionFormato: 1, versionMotor: "0.1.0", sha256: sha, tamanoBytes: bytes.length, fechaInstantaneaOsm: "2026-12-07T21:21:35+00:00", fechaGeneracion: "2026-12-08T10:00:00Z" });

let archivo: () => Response;
const fetchMock = vi.fn(async (input: string, _init?: RequestInit) => {
  const url = String(input);
  if (url === "/api/grafo/vigente") return json(200, { data: meta(), meta: {} });
  if (url === "/api/grafo/vigente/archivo") return archivo();
  return json(404, {});
});
const archivoCalls = () => fetchMock.mock.calls.filter(([url]) => url === "/api/grafo/vigente/archivo");
const ifNoneMatch = (call: [string, RequestInit?]) => new Headers(call[1]?.headers).get("If-None-Match");

beforeEach(async () => {
  sha = Array.from(new Uint8Array(await crypto.subtle.digest("SHA-256", bytes)), (b) => b.toString(16).padStart(2, "0")).join("");
  fetchMock.mockClear();
  archivo = () => new Response(bytes.slice(), { status: 200, headers: { ETag: `"${sha}"` } });
  vi.stubGlobal("fetch", fetchMock);
});
afterEach(() => vi.unstubAllGlobals());

describe("sha256Hex", () => {
  it("hashes with SubtleCrypto (FIPS 180-2 vector 'abc')", async () => {
    expect(await sha256Hex(new TextEncoder().encode("abc"))).toBe("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad");
  });
});

describe("cargarGrafoVigente", () => {
  it("downloads the current graph with the session, verifies its sha256 and caches it by sha256", async () => {
    const cache = cacheEnMemoria();
    const pasos: string[] = [];
    const r = await cargarGrafoVigente(cache, (paso) => pasos.push(paso));
    expect(r.desdeCache).toBe(false);
    expect(r.meta.sha256).toBe(sha);
    expect(Array.from(r.bytes)).toEqual(Array.from(bytes));
    expect(archivoCalls()).toHaveLength(1);
    expect(ifNoneMatch(archivoCalls()[0] as [string, RequestInit?])).toBeNull();
    expect(archivoCalls()[0][1]?.credentials).toBe("include");
    expect(Array.from((await cache.leer(sha))!)).toEqual(Array.from(bytes));
    expect(pasos).toEqual(["metadatos", "descarga", "verificacion"]);
  });

  it("revalidates a cached graph with If-None-Match and uses the cache on 304", async () => {
    const cache = cacheEnMemoria();
    await cache.guardar(sha, bytes.slice());
    const guardar = vi.spyOn(cache, "guardar");
    archivo = () => new Response(null, { status: 304 });
    const r = await cargarGrafoVigente(cache);
    expect(r.desdeCache).toBe(true);
    expect(Array.from(r.bytes)).toEqual(Array.from(bytes));
    expect(ifNoneMatch(archivoCalls()[0] as [string, RequestInit?])).toBe(`"${sha}"`);
    expect(guardar).not.toHaveBeenCalled();
  });

  it("rejects a download whose sha256 does not match and never caches it", async () => {
    const cache = cacheEnMemoria();
    archivo = () => new Response(new TextEncoder().encode("otro contenido"), { status: 200 });
    await expect(cargarGrafoVigente(cache)).rejects.toThrow(new GrafoInvalido("La suma SHA-256 del grafo descargado no coincide con la publicada. No se carga; recargá la página."));
    expect(await cache.leer(sha)).toBeNull();
  });

  it("re-downloads when the cached copy is corrupted", async () => {
    const cache = cacheEnMemoria();
    await cache.guardar(sha, new TextEncoder().encode("copia dañada"));
    let first = true;
    archivo = () => {
      if (first) { first = false; return new Response(null, { status: 304 }); }
      return new Response(bytes.slice(), { status: 200 });
    };
    const r = await cargarGrafoVigente(cache);
    expect(r.desdeCache).toBe(false);
    expect(archivoCalls()).toHaveLength(2);
    expect(ifNoneMatch(archivoCalls()[1] as [string, RequestInit?])).toBeNull();
    expect(Array.from((await cache.leer(sha))!)).toEqual(Array.from(bytes));
  });

  it("reports an unpublished graph (503) as GrafoNoDisponible", async () => {
    fetchMock.mockImplementationOnce(async () => json(503, { detail: "El ruteo no está disponible: todavía no hay un grafo vial cargado. Volvé a intentar en unos minutos." }));
    await expect(cargarGrafoVigente(cacheEnMemoria())).rejects.toBeInstanceOf(GrafoNoDisponible);
    expect(archivoCalls()).toHaveLength(0);
  });

  it("keeps working when the cache fails", async () => {
    const roto: CacheGrafo = { leer: vi.fn().mockRejectedValue(new Error("quota")), guardar: vi.fn().mockRejectedValue(new Error("quota")) };
    const r = await cargarGrafoVigente(roto);
    expect(r.desdeCache).toBe(false);
    expect(r.meta.sha256).toBe(sha);
  });
});

describe("cargarRestriccionesVigentes", () => {
  it("returns the active restrictions with the graph they belong to", async () => {
    const body = { idArchivoGrafo: 7, idInstantanea: 3, sha256: "ab", desde: "2026-12-09T12:00:00Z", generadoEn: "2026-12-09T12:00:01Z", restricciones: [{ idTramo: 11, tipo: "Bloqueo", factor: null, desde: "2026-12-09T10:00:00Z", hasta: null }] };
    fetchMock.mockImplementationOnce(async () => json(200, { data: body }));
    expect(await cargarRestriccionesVigentes()).toEqual(body);
    expect(fetchMock.mock.calls[0][0]).toBe("/api/restricciones/vigentes");
  });

  it("throws ApiError with the status on failure", async () => {
    fetchMock.mockImplementationOnce(async () => json(503, { detail: "sin grafo" }));
    await expect(cargarRestriccionesVigentes()).rejects.toEqual(new ApiError("sin grafo", 503));
  });
});

describe("cacheEnMemoria", () => {
  it("keeps only the latest graph", async () => {
    const cache = cacheEnMemoria();
    await cache.guardar("a", new Uint8Array([1]));
    await cache.guardar("b", new Uint8Array([2]));
    expect(await cache.leer("a")).toBeNull();
    expect(Array.from((await cache.leer("b"))!)).toEqual([2]);
  });
});
