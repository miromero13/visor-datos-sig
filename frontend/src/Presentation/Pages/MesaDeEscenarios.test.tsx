import { act, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { MemoryRouter } from "react-router-dom";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import MesaDeEscenarios from "./MesaDeEscenarios";
import { engine, resetEngine, type FakeMap } from "@/test/maplibreMock";
import { alertaCoreMock, core, resetCore } from "@/test/alertaCoreMock";
import { cacheEnMemoria } from "@/Infrastructure/Storage/grafoCache";
import { MOTIVO_SIN_SERVICIOS, type FuenteServicios } from "@/Application/Services/serviciosEmergencia";
import type { AlertaCoreModule } from "@/Infrastructure/Engine/motorEscenarios";
import { LIMITES_BOLIVIA, mapStyleUrl, ZOOM_MINIMO_BOLIVIA } from "@/Infrastructure/Maps/mapServer";
import { CLAVE_TEMA } from "@/Presentation/Hooks/useTemaAlerta";

vi.mock("maplibre-gl", async () => (await import("@/test/maplibreMock")).maplibreMock);
vi.stubGlobal("ResizeObserver", class { observe = vi.fn(); disconnect = vi.fn(); });

const json = (status: number, body: unknown) => new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });
const cuenta = { id: "c1", email: "vale@example.com", nombre: "Vale", roles: ["Validador"], estado: "Activa", vinculadaLocal: true };
const bytes = new TextEncoder().encode("grafo vigente");
let sha = "";
let grafoStatus = 200;
let restricciones: { status: number; sha?: string; items: unknown[] } = { status: 200, items: [] };
let serviciosPublicos: unknown[] = [];
let escenariosGuardados: unknown[] = [];
let umbralConfig: { minutos: number | null; justificacion: string | null } = { minutos: null, justificacion: null };
let guardarStatus = 201;
const hexPoly = (x: number) => ({ type: "Polygon", coordinates: [[[x, -17.78], [x + 0.005, -17.78], [x + 0.005, -17.785], [x, -17.78]]] });
const fetchMock = vi.fn(async (input: string, init?: RequestInit) => {
  const url = String(input);
  if (url === "/api/grafo/vigente") {
    if (grafoStatus !== 200) return json(grafoStatus, { detail: "El ruteo no está disponible: todavía no hay un grafo vial cargado. Volvé a intentar en unos minutos." });
    return json(200, { data: { idArchivoGrafo: 7, idInstantanea: 3, versionFormato: 1, versionMotor: "0.1.0", sha256: sha, tamanoBytes: bytes.length, fechaInstantaneaOsm: "2026-12-07T21:21:35+00:00", fechaGeneracion: "2026-12-08T10:00:00Z" } });
  }
  if (url === "/api/grafo/vigente/archivo") return new Response(bytes.slice(), { status: 200 });
  if (url === "/api/restricciones/vigentes") {
    if (restricciones.status !== 200) return json(restricciones.status, { detail: "No se pudieron consultar las restricciones vigentes. Volvé a intentar en unos minutos." });
    return json(200, { data: { idArchivoGrafo: 7, idInstantanea: 3, sha256: restricciones.sha ?? sha, desde: "2026-12-09T15:00:00Z", generadoEn: "2026-12-09T15:00:00Z", restricciones: restricciones.items } });
  }
  if (url === "/api/public/servicios") {
    return json(200, {
      data: {
        items: serviciosPublicos,
        fuente: serviciosPublicos.length ? "© colaboradores de OpenStreetMap (ODbL)" : null,
        fecha: serviciosPublicos.length ? "2026-12-07T21:21:35Z" : null,
        nota: serviciosPublicos.length ? null : MOTIVO_SIN_SERVICIOS,
      },
      meta: {},
    });
  }
  if (url.startsWith("/api/analisis/accesibilidad?")) {
    const params = new URLSearchParams(url.split("?")[1]);
    const esc = params.get("escenario") ?? "Base";
    const srv = params.get("servicio") ?? "Hospital";
    return json(200, {
      data: {
        escenario: esc === "Base" ? "Base" : "Simulado",
        idEscenario: /^\d+$/.test(esc) ? Number(esc) : null,
        nombre: /^\d+$/.test(esc) ? "Guardado de prueba" : null,
        servicio: srv,
        instante: "2026-12-09T15:00:00Z",
        hexagonos: {
          type: "FeatureCollection",
          features: [
            { type: "Feature", id: "898b221a42fffff", geometry: hexPoly(-63.18), properties: { idHex: "898b221a42fffff", costoMs: 60_000, minutos: 1, costoMsBase: 60_000, minutosBase: 1, diferenciaMinutos: 0, poblacion: 500 } },
            { type: "Feature", id: "898b221a43fffff", geometry: hexPoly(-63.17), properties: { idHex: "898b221a43fffff", costoMs: 120_000, minutos: 2, costoMsBase: 120_000, minutosBase: 2, diferenciaMinutos: 0, poblacion: 300 } },
          ],
        },
        resumen: { celdas: 2, celdasSinRuta: 0, serviciosEnRed: 1, serviciosFueraDeRed: 0, idsServiciosFueraDeRed: [] },
        umbral: {
          minutos: umbralConfig.minutos,
          justificacion: umbralConfig.justificacion,
          poblacionSobreUmbral: umbralConfig.minutos !== null ? 0 : null,
          poblacionSinRuta: umbralConfig.minutos !== null ? 0 : null,
          poblacionSinDato: umbralConfig.minutos !== null ? 0 : null,
          nota: umbralConfig.minutos !== null
            ? `Población de los hexágonos a más de ${umbralConfig.minutos} minutos del servicio más cercano, en toda el área.`
            : "No hay un umbral configurado (Analisis__UmbralMinutos con su Analisis__UmbralJustificacion): el indicador de población queda vacío; no se usa un valor inventado.",
        },
        fuentes: {
          servicios: { fuente: "© colaboradores de OpenStreetMap (ODbL)", fecha: "2026-12-07T21:21:35Z" },
          red: { fuente: "© colaboradores de OpenStreetMap (ODbL); grafo vial de alerta-build", fecha: "2026-12-07T21:21:35Z", idArchivoGrafo: 7, sha256: sha },
          poblacion: { fuente: "WorldPop Global2 R2025A", fecha: "2026-01-01" },
          restricciones: { fuente: "Sin restricciones: escenario base de la red.", cantidad: 0, instante: null },
        },
        calculo: { ms: 3.1, enCache: true, calculadoEn: "2026-12-09T15:00:00Z" },
      },
      meta: {},
    });
  }
  if (url === "/api/analisis/escenarios" && (!init?.method || init.method === "GET")) {
    return json(200, { data: { items: escenariosGuardados }, meta: {} });
  }
  if (url === "/api/analisis/escenarios" && init?.method === "POST") {
    if (guardarStatus !== 201) return json(guardarStatus, { detail: "No se pudo guardar el escenario." });
    const body = JSON.parse(String(init.body));
    const nuevo = {
      id: 42,
      tipo: "Simulado",
      nombre: body.nombre,
      fecha: "2026-12-09T15:05:00Z",
      instante: body.instante,
      cantidadTramos: body.tramos.length,
      grafo: { idArchivoGrafo: 7, idInstantanea: 3, sha256: sha },
      calculoMs: 6,
    };
    escenariosGuardados = [nuevo, ...escenariosGuardados];
    return json(201, {
      data: {
        escenario: { ...nuevo, sumaServicios: "cd", maxAjusteM: 250, tramos: body.tramos },
        resultados: {
          Hospital: { hexagonos: { type: "FeatureCollection", features: [] }, resumen: { celdas: 2, celdasSinRuta: 1, serviciosEnRed: 1, serviciosFueraDeRed: 0, idsServiciosFueraDeRed: [] } },
          Bomberos: { hexagonos: { type: "FeatureCollection", features: [] }, resumen: { celdas: 2, celdasSinRuta: 0, serviciosEnRed: 0, serviciosFueraDeRed: 0, idsServiciosFueraDeRed: [] } },
        },
        calculo: { ms: 5.8, enCache: false, calculadoEn: "2026-12-09T15:05:00Z" },
      },
      meta: {},
    });
  }
  return json(404, {});
});

const bloqueo11 = { idTramo: 11, tipo: "Bloqueo", factor: null, desde: "2026-12-09T10:00:00Z", hasta: null };
const plaza = { lat: -17.7834, lng: -63.1821 };
const destino = { lat: -17.79, lng: -63.18 };
const tramo12 = { lat: -17.80, lng: -63.19 };
const tramo13 = { lat: -17.77, lng: -63.16 };

function renderMesa(fuenteServicios?: FuenteServicios) {
  return render(
    <MemoryRouter>
      <MesaDeEscenarios
        cuenta={cuenta}
        dependencias={{ cargarMotor: async () => alertaCoreMock as unknown as AlertaCoreModule, cache: cacheEnMemoria(), ahora: () => new Date("2026-12-09T15:00:00Z") }}
        fuenteServicios={fuenteServicios}
      >
        <p>caja de cuenta</p>
      </MesaDeEscenarios>
    </MemoryRouter>,
  );
}

async function abrir(fuenteServicios?: FuenteServicios): Promise<FakeMap> {
  renderMesa(fuenteServicios);
  await waitFor(() => expect(engine.maps).toHaveLength(1));
  const map = engine.maps[0];
  await act(async () => { map.emit("style.load"); map.emit("load"); });
  await screen.findByText(/Red vial cargada/);
  return map;
}

async function tocar(map: FakeMap, punto: { lat: number; lng: number }) {
  await act(async () => { map.emit("click", { lngLat: punto, point: { x: 1, y: 1 } }); });
}
async function herramienta(nombre: string) {
  fireEvent.click(screen.getByRole("button", { name: nombre }));
}
const fuente = (map: FakeMap, id: string) => map.getSource(id)?.data as GeoJSON.FeatureCollection;

beforeEach(async () => {
  sha = Array.from(new Uint8Array(await crypto.subtle.digest("SHA-256", bytes)), (b) => b.toString(16).padStart(2, "0")).join("");
  grafoStatus = 200;
  restricciones = { status: 200, items: [bloqueo11] };
  serviciosPublicos = [];
  escenariosGuardados = [];
  umbralConfig = { minutos: null, justificacion: null };
  guardarStatus = 201;
  fetchMock.mockClear();
  resetEngine();
  resetCore();
  vi.stubGlobal("fetch", fetchMock);
});
afterEach(() => {
  vi.unstubAllGlobals();
  window.localStorage.clear();
});

describe("Mesa de escenarios", () => {
  it("loads the verified graph, the active restrictions and the engine, and describes the network", async () => {
    await abrir();
    expect(screen.getByRole("heading", { name: "Mesa de escenarios", level: 1 })).toBeInTheDocument();
    const red = screen.getByRole("region", { name: "Red vial" });
    expect(within(red).getByText(/30\.056 nodos · 74\.871 aristas/)).toBeInTheDocument();
    expect(within(red).getByText(/Instantánea OSM: 7\/12\/2026/)).toBeInTheDocument();
    expect(within(red).getByText(`Descargada y verificada (SHA-256 ${sha.slice(0, 12)}…)`)).toBeInTheDocument();
    expect(core.loads).toBe(1);
    expect(screen.getByText("caja de cuenta")).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "Sala de situación" })).toHaveAttribute("href", "/panel");
  });

  it("lists the segments that came from active restrictions and draws them", async () => {
    const map = await abrir();
    const lista = screen.getByRole("region", { name: "Tramos en el escenario" });
    const vigentes = within(lista).getByRole("list", { name: "De restricciones vigentes" });
    expect(within(vigentes).getByText("Tramo 11 · Bloqueo")).toBeInTheDocument();
    expect(within(lista).getByText("Todavía no agregaste tramos a mano.")).toBeInTheDocument();
    expect(fuente(map, "escenario-tramos").features).toHaveLength(1);
    expect(fuente(map, "escenario-tramos").features[0].properties).toEqual({ idTramo: 11, tipo: "Bloqueo", origen: "vigente" });
  });

  it("recomputes the route live in the browser, with no API call (V40), and shows the time", async () => {
    const map = await abrir();
    const llamadas = fetchMock.mock.calls.length;
    await herramienta("Elegir origen");
    await tocar(map, plaza);
    await herramienta("Elegir destino");
    await tocar(map, destino);
    const ruta = screen.getByRole("region", { name: "Ruta del escenario" });
    expect(within(ruta).getByText("2,6 km · 3 min")).toBeInTheDocument();
    expect(within(ruta).getByText(/^Recalculada en tu navegador en \d+(,\d+)? ms$/)).toBeInTheDocument();
    // Segment 11 is blocked by the active restriction: the engine's polyline goes through 12.
    expect(fuente(map, "alerta-ruta").features[0].geometry).toEqual({ type: "LineString", coordinates: [[-63.1821, -17.7834], [-63.19, -17.8], [-63.17, -17.79]] });
    expect(core.routeCalls.at(-1)?.restrictions.items).toEqual([{ segment_id: 11, kind: "Bloqueo", desde: Date.parse("2026-12-09T10:00:00Z") / 1000, hasta: Number.MAX_SAFE_INTEGER }]);

    await herramienta("Cortar tramo");
    await tocar(map, tramo12);
    expect(within(ruta).getByText("No hay ruta con este escenario: los cortes dejan el destino sin acceso.")).toBeInTheDocument();
    const manuales = screen.getByRole("list", { name: "Agregados a mano" });
    expect(within(manuales).getByText("Tramo 12 · Bloqueo")).toBeInTheDocument();
    expect(fuente(map, "alerta-ruta").features).toHaveLength(0);

    fireEvent.click(within(screen.getByRole("list", { name: "De restricciones vigentes" })).getByRole("button", { name: "Quitar tramo 11 del escenario" }));
    expect(within(ruta).getByText("1,5 km · 2 min")).toBeInTheDocument();
    expect(fuente(map, "alerta-ruta").features[0].geometry).toEqual({ type: "LineString", coordinates: [[-63.1821, -17.7834], [-63.17, -17.79]] });

    fireEvent.click(screen.getByRole("button", { name: "Restablecer restricciones vigentes" }));
    expect(within(screen.getByRole("list", { name: "De restricciones vigentes" })).getByText("Tramo 11 · Bloqueo")).toBeInTheDocument();
    expect(fetchMock.mock.calls.length).toBe(llamadas);
  });

  it("penalizes a tapped segment with the chosen factor, and toggles it off with a second tap", async () => {
    const map = await abrir();
    await herramienta("Penalizar tramo");
    fireEvent.change(screen.getByLabelText("Factor de penalización (×)"), { target: { value: "2,5" } });
    await tocar(map, tramo13);
    const manuales = screen.getByRole("list", { name: "Agregados a mano" });
    expect(within(manuales).getByText("Tramo 13 · Penalización ×2,5")).toBeInTheDocument();
    expect(fuente(map, "escenario-manuales").features.map((f) => f.properties)).toEqual([{ idTramo: 13, tipo: "Penalizacion", origen: "manual" }]);
    expect(fuente(map, "escenario-tramos").features).toHaveLength(1);
    await tocar(map, tramo13);
    expect(screen.getByText("Todavía no agregaste tramos a mano.")).toBeInTheDocument();
  });

  it("refuses a factor under 1", async () => {
    const map = await abrir();
    await herramienta("Penalizar tramo");
    fireEvent.change(screen.getByLabelText("Factor de penalización (×)"), { target: { value: "0,5" } });
    await tocar(map, tramo13);
    expect(screen.getByRole("alert")).toHaveTextContent("El factor tiene que ser un número de 1 o más (por ejemplo 2 o 1,5).");
    expect(screen.getByText("Todavía no agregaste tramos a mano.")).toBeInTheDocument();
  });

  it("says when a tap is not near a street", async () => {
    const map = await abrir();
    await herramienta("Cortar tramo");
    await tocar(map, { lat: -16.5, lng: -63 });
    expect(screen.getByRole("status", { name: "Aviso de la Mesa" })).toHaveTextContent("No hay una calle a menos de 50 m de ese punto.");
  });

  it("adds a segment by ID from the keyboard and reports one that is not in the graph", async () => {
    await abrir();
    fireEvent.change(screen.getByLabelText("ID del tramo"), { target: { value: "13" } });
    fireEvent.click(screen.getByRole("button", { name: "Cortar por ID" }));
    expect(within(screen.getByRole("list", { name: "Agregados a mano" })).getByText("Tramo 13 · Bloqueo")).toBeInTheDocument();
    fireEvent.change(screen.getByLabelText("ID del tramo"), { target: { value: "999" } });
    fireEvent.click(screen.getByRole("button", { name: "Cortar por ID" }));
    expect(screen.getByRole("alert")).toHaveTextContent("El tramo 999 no está en el grafo vigente.");
  });

  it("shows an honest state when no graph is published (503), without a map or demo data", async () => {
    grafoStatus = 503;
    renderMesa();
    expect(await screen.findByText(/Todavía no hay un grafo vial publicado/)).toBeInTheDocument();
    expect(engine.maps).toHaveLength(0);
    expect(core.loads).toBe(0);
  });

  it("shows an honest state when the current graph has no streets", async () => {
    core.nodeCount = 0;
    core.edgeCount = 0;
    renderMesa();
    expect(await screen.findByText("El grafo vigente no tiene calles cargadas: no hay nada para simular todavía.")).toBeInTheDocument();
    expect(engine.maps).toHaveLength(0);
  });

  it("keeps working on the free network when the restrictions cannot be loaded, and says so", async () => {
    restricciones = { status: 503, items: [] };
    await abrir();
    expect(screen.getByText(/No se pudieron cargar las restricciones vigentes: el escenario arranca con la red libre\./)).toBeInTheDocument();
    expect(screen.getByText("No hay restricciones vigentes en el escenario.")).toBeInTheDocument();
  });

  it("warns when the restrictions belong to another graph", async () => {
    restricciones = { status: 200, sha: "ff".repeat(32), items: [bloqueo11] };
    await abrir();
    expect(screen.getByText("Las restricciones vigentes son de otra versión del grafo. Recargá la página para usar la misma versión.")).toBeInTheDocument();
  });

  it("states the accessibility gap instead of inventing service locations", async () => {
    await abrir();
    const acc = screen.getByRole("region", { name: "Accesibilidad a servicios de emergencia" });
    expect(within(acc).getByText(MOTIVO_SIN_SERVICIOS)).toBeInTheDocument();
    expect(core.accessCalls).toHaveLength(0);
  });

  it("computes accessibility live from GET /api/public/servicios, draws H3 hexagons and recomputes with zero API calls (V40)", async () => {
    serviciosPublicos = [{ id: "1", tipo: "Hospital", nombre: "Hospital Japonés", lat: -17.78, lon: -63.18, fuente: "© colaboradores de OpenStreetMap (ODbL)", fecha: "2026-12-07T21:21:35Z", osm: "way1" }];
    umbralConfig = { minutos: 1, justificacion: "Referencia técnica verificada" };
    const map = await abrir();
    const acc = screen.getByRole("region", { name: "Accesibilidad a servicios de emergencia" });
    expect(await within(acc).findByText(/2 hexágonos H3 · sin ruta: base 0, escenario 1/)).toBeInTheDocument();
    expect(within(acc).getByText(/Recalculada en tu navegador en \d+(,\d+)? ms/)).toBeInTheDocument();
    expect(within(acc).getByText(/Población a más de 1 min: 0 · sin ruta: 300/)).toBeInTheDocument();
    expect(within(acc).getByText(/WorldPop Global2 R2025A/)).toBeInTheDocument();
    await waitFor(() => expect(fuente(map, "analisis-accesibilidad")?.features).toHaveLength(2));

    // Toggling a segment recomputes accessibility in-browser with ZERO API calls (V40).
    const llamadas = fetchMock.mock.calls.length;
    await herramienta("Cortar tramo");
    await tocar(map, tramo13);
    expect(fetchMock.mock.calls.length).toBe(llamadas);
    expect(core.accessCalls.length).toBeGreaterThanOrEqual(3);
  });

  it("saves a confirmed scenario via POST /api/analisis/escenarios, lists saved ones, and keeps JSON export", async () => {
    const createObjectURL = vi.fn((_blob: Blob) => "blob:escenario");
    const originales = { createObjectURL: URL.createObjectURL, revokeObjectURL: URL.revokeObjectURL };
    Object.assign(URL, { createObjectURL, revokeObjectURL: vi.fn() });
    const click = vi.spyOn(HTMLAnchorElement.prototype, "click").mockImplementation(() => {});
    const map = await abrir();
    await herramienta("Cortar tramo");
    await tocar(map, tramo13);
    fireEvent.change(screen.getByLabelText("Nombre del escenario"), { target: { value: "Prueba canal" } });
    fireEvent.click(screen.getByRole("button", { name: "Guardar escenario" }));

    expect(await screen.findByText(/Escenario guardado \(#42/)).toBeInTheDocument();
    const guardados = screen.getByRole("region", { name: "Escenarios guardados" });
    expect(await within(guardados).findByText("Prueba canal")).toBeInTheDocument();

    // JSON export still works as a secondary action.
    fireEvent.click(screen.getByRole("button", { name: "Exportar JSON" }));
    expect(click).toHaveBeenCalledTimes(1);
    const texto = await new Promise<string>((resolve) => { const lector = new FileReader(); lector.onload = () => resolve(String(lector.result)); lector.readAsText(createObjectURL.mock.calls[0][0]); });
    const doc = JSON.parse(texto);
    expect(doc).toMatchObject({ formato: "alerta-crucena/escenario", version: 1, nombre: "Prueba canal", grafo: { idArchivoGrafo: 7, sha256: sha } });
    expect(doc.tramos.map((t: { idTramo: number; origen: string }) => [t.idTramo, t.origen])).toEqual([[11, "vigente"], [13, "manual"]]);
    click.mockRestore();
    await new Promise((resolve) => setTimeout(resolve, 0));
    Object.assign(URL, originales);
  });
});

describe("diseño flotante y temas (T43b, S18-S20)", () => {
  it("shows the map full-bleed under floating panels, without MapLibre's own zoom control", async () => {
    await abrir();
    const mapa = screen.getByRole("region", { name: "Mapa del escenario" });
    expect(mapa).toHaveClass("absolute", "inset-0");
    const raiz = mapa.closest<HTMLElement>("[data-tema]");
    expect(raiz).toHaveClass("relative", "h-[100dvh]", "overflow-hidden", "[&_.maplibregl-ctrl-top-left]:hidden");
    expect(screen.getByRole("complementary", { name: "Herramientas" })).toBeInTheDocument();
    expect(screen.getByRole("complementary", { name: "Resultados del escenario" })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "Mapa público" })).toHaveAttribute("href", "/");
    expect(screen.getByText("Tu cuenta")).toBeInTheDocument();
  });

  it("uses the map server's bright style with the saved light theme and exposes the light tokens", async () => {
    window.localStorage.setItem(CLAVE_TEMA, "light");
    const map = await abrir();
    expect(map.options.style).toMatch(/\/styles\/bright\.json$/);
    const raiz = screen.getByRole("heading", { name: "Mesa de escenarios", level: 1 }).closest<HTMLElement>("[data-tema]");
    expect(raiz).toHaveAttribute("data-tema", "light");
    expect(raiz!.style.getPropertyValue("--a-fondo")).toBe("#eef2f6");
    expect(raiz!.style.getPropertyValue("--a-acento")).toBe("#0e7490");
  });

  it("uses the dark style with the saved dark theme, and the toggle swaps the map style and the tokens", async () => {
    window.localStorage.setItem(CLAVE_TEMA, "dark");
    const map = await abrir();
    expect(map.options.style).toMatch(/\/styles\/dark\.json$/);
    const raiz = screen.getByRole("heading", { name: "Mesa de escenarios", level: 1 }).closest<HTMLElement>("[data-tema]");
    expect(raiz!.style.getPropertyValue("--a-fondo")).toBe("#0a0d11");

    fireEvent.click(screen.getByRole("button", { name: "Cambiar a modo claro" }));
    await waitFor(() => expect(map.setStyle).toHaveBeenCalledWith(expect.stringMatching(/\/styles\/bright\.json$/), { diff: false }));
    expect(raiz).toHaveAttribute("data-tema", "light");
    expect(raiz!.style.getPropertyValue("--a-fondo")).toBe("#eef2f6");
    expect(window.localStorage.getItem(CLAVE_TEMA)).toBe("light");
  });

  it("adjusts the map server dark style on the client like the Sala, and leaves the bright one as served (T75, S35)", async () => {
    window.localStorage.setItem(CLAVE_TEMA, "dark");
    const map = await abrir();
    expect(map.options.style).toBe(mapStyleUrl("dark"));
    const capas = [
      { id: "highway_major_inner", type: "line", source: "openmaptiles", "source-layer": "transportation", paint: { "line-color": "#222", "line-width": { stops: [[10, 1], [16, 4]] } } },
      { id: "place_suburb", type: "symbol", source: "openmaptiles", "source-layer": "place", paint: { "text-color": "#888" } },
    ];
    const oscuro = { id: "dark", version: 8, sources: { openmaptiles: { type: "vector" } }, layers: capas };
    const claro = { ...oscuro, id: "bright" };
    const ajustar = map.options.transformStyle;
    expect(ajustar(undefined, oscuro).layers.map((c: { paint: unknown }) => c.paint)).toEqual([
      { "line-color": "#596677", "line-width": { stops: [[10, 2.8], [16, 4]] } },
      { "text-color": "#e5edf7" },
    ]);
    expect(ajustar(oscuro, claro)).toBe(claro);
  });

  it("keeps the map inside Bolivia and never zooms out past the country", async () => {
    const map = await abrir();
    expect(map.options.maxBounds).toEqual(LIMITES_BOLIVIA);
    expect(map.options.minZoom).toBe(ZOOM_MINIMO_BOLIVIA);
  });

  it("zooms with the floating controls and goes back to Santa Cruz", async () => {
    const map = await abrir();
    const controles = screen.getByRole("group", { name: "Controles del mapa" });
    fireEvent.click(within(controles).getByRole("button", { name: "Acercar" }));
    fireEvent.click(within(controles).getByRole("button", { name: "Alejar" }));
    fireEvent.click(within(controles).getByRole("button", { name: "Volver a Santa Cruz" }));
    expect(map.zoomIn).toHaveBeenCalledTimes(1);
    expect(map.zoomOut).toHaveBeenCalledTimes(1);
    expect(map.easeTo).toHaveBeenCalledWith(expect.objectContaining({ zoom: 13 }));
  });

  it("shows the location problems of the map controls in the Mesa notice", async () => {
    await abrir();
    Object.defineProperty(navigator, "geolocation", {
      configurable: true,
      value: { getCurrentPosition: (_ok: unknown, error: (e: { code: number }) => void) => error({ code: 1 }) },
    });
    try {
      fireEvent.click(within(screen.getByRole("group", { name: "Controles del mapa" })).getByRole("button", { name: "Mi ubicación" }));
    } finally {
      Reflect.deleteProperty(navigator, "geolocation");
    }
    expect(await screen.findByRole("status", { name: "Aviso de la Mesa" })).toHaveTextContent("Permití la ubicación en tu navegador para usar este botón.");
  });
});
