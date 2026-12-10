import { act, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { MemoryRouter } from "react-router-dom";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { SalaDeSituacion } from "./SalaDeSituacion";
import { engine, resetEngine, type FakeMap } from "@/test/maplibreMock";
import { resetSignalr } from "@/test/signalrMock";
import { alertaCoreMock } from "@/test/alertaCoreMock";
import { cacheEnMemoria } from "@/Infrastructure/Storage/grafoCache";
import { guardarTema } from "@/Presentation/Hooks/useTemaAlerta";
import { CAPAS_SERVICIOS_SALA } from "@/Infrastructure/Maps/salaCapasAnalisis";
import type { AlertaCoreModule } from "@/Infrastructure/Engine/motorEscenarios";

vi.mock("maplibre-gl", async () => (await import("@/test/maplibreMock")).maplibreMock);
vi.mock("@microsoft/signalr", async () => (await import("@/test/signalrMock")).signalrMock);
vi.stubGlobal("ResizeObserver", class { observe = vi.fn(); disconnect = vi.fn(); });

const json = (status: number, body: unknown) =>
  new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });

const hexPoly = (x: number) => ({
  type: "Polygon",
  coordinates: [[[x, -17.78], [x + 0.005, -17.78], [x + 0.005, -17.785], [x, -17.78]]],
});

const catalogo = {
  categorias: [{ categoria: "AguaDrenaje", nombre: "Agua y drenaje", tipos: [] }],
  avisoSeguridad: { texto: "", numerosEmergencia: [], numerosVerificados: false },
};

const fetchMock = vi.fn(async (input: string) => {
  const url = String(input);
  // S30 C5, C6, C7 (T58): history, timeline and crews on shift; empty unless a test sets them.
  if (url.startsWith("/api/sala/eventos")) return json(200, { data: { items: [] }, meta: {} });
  if (url === "/api/cuadrillas/en-turno") return json(200, { data: { items: [] }, meta: {} });
  if (url.startsWith("/api/sala/linea-tiempo")) return json(200, { data: { desde: "2026-12-09T08:00:00Z", hasta: "2026-12-09T14:00:00Z", cubetas: [], incidentes: [], restricciones: [], lluviaObservada: [] } });
  if (url === "/api/public/tipos-incidente") return json(200, { data: catalogo });
  if (url === "/api/public/tipos-servicio") return json(200, { data: { items: [
    { codigo: "Hospital", nombre: "Hospitales", colorHex: "#a01020", activo: true, enAccesibilidad: true },
    { codigo: "Policia", nombre: "Policía", colorHex: "#345678", activo: true, enAccesibilidad: false },
  ] } });
  if (url.startsWith("/api/public/servicios?")) {
    const tipos = new URL(url, "http://fixture").searchParams.get("tipos")?.split(",") ?? [];
    return json(200, { data: { items: [
      { id: "h1", tipo: "Hospital", nombre: "Hospital de prueba", lon: -63.18, lat: -17.78 },
      { id: "p1", tipo: "Policia", nombre: "Puesto de prueba", lon: -63.19, lat: -17.79 },
    ].filter((item) => tipos.includes(item.tipo)) } });
  }
  if (url.startsWith("/api/incidentes?")) return json(200, { data: { items: [], total: 0, page: 1, pageSize: 50, restriccionesSinRemapear: 0 } });
  if (url.startsWith("/api/restricciones/vigentes")) return json(200, { data: { restricciones: [] } });
  if (url.startsWith("/api/restricciones/sin-remapear")) return json(200, { data: { restricciones: [] } });
  if (url.startsWith("/api/cuadrillas/ordenes?")) return json(200, { data: { items: [], total: 0, page: 1, pageSize: 200 } });
  if (url === "/api/analisis/escenarios") {
    return json(200, {
      data: {
        items: [
          { id: 7, tipo: "Simulado", nombre: "Corte canal", fecha: "2026-12-09T15:00:00Z", instante: "2026-12-09T15:00:00Z", cantidadTramos: 2, grafo: { idArchivoGrafo: 1, idInstantanea: 1, sha256: "ab" }, calculoMs: 6 },
        ],
      },
      meta: {},
    });
  }
  if (url.startsWith("/api/analisis/accesibilidad?")) {
    const params = new URLSearchParams(url.split("?")[1]);
    const esc = params.get("escenario") ?? "Actual";
    const srv = params.get("servicio") ?? "Hospital";
    return json(200, {
      data: {
        escenario: esc === "7" ? "Simulado" : esc,
        idEscenario: esc === "7" ? 7 : null,
        nombre: esc === "7" ? "Corte canal" : null,
        servicio: srv,
        instante: "2026-12-09T15:00:00Z",
        hexagonos: {
          type: "FeatureCollection",
          features: [
            { type: "Feature", id: "898b221a42fffff", geometry: hexPoly(-63.18), properties: { idHex: "898b221a42fffff", costoMs: 180_000, minutos: 3, costoMsBase: 120_000, minutosBase: 2, diferenciaMinutos: 1, poblacion: 450 } },
          ],
        },
        resumen: { celdas: 1, celdasSinRuta: 0, serviciosEnRed: 12, serviciosFueraDeRed: 0, idsServiciosFueraDeRed: [] },
        comparacionBase: esc === "7" ? "Diferencia contra el escenario base vigente (mismo grafo y mismos servicios)." : undefined,
        umbral: {
          minutos: 15,
          justificacion: "Referencia técnica verificada",
          poblacionSobreUmbral: 450,
          poblacionSinRuta: 0,
          poblacionSinDato: 0,
          nota: "Población de los hexágonos a más de 15 minutos del servicio más cercano.",
        },
        fuentes: {
          servicios: { fuente: "© colaboradores de OpenStreetMap (ODbL)", fecha: "2026-12-07T21:21:35Z" },
          red: { fuente: "© colaboradores de OpenStreetMap (ODbL); grafo vial de alerta-build", fecha: "2026-12-07T21:21:35Z", idArchivoGrafo: 1, sha256: "ab" },
          poblacion: { fuente: "WorldPop Global2 R2025A", fecha: "2026-01-01" },
          restricciones: { fuente: "Bloqueos y penalizaciones vigentes", cantidad: 2, instante: "2026-12-09T15:00:00Z" },
        },
        calculo: { ms: 4.5, enCache: false, calculadoEn: "2026-12-09T15:00:00Z" },
      },
      meta: {},
    });
  }
  if (url.startsWith("/api/analisis/concentracion?")) {
    return json(200, {
      data: {
        desde: "2026-11-09T00:00:00Z",
        hasta: "2026-12-09T00:00:00Z",
        categoria: "AguaDrenaje",
        idTipo: null,
        anillos: 1,
        alfa: 0.05,
        celdasAnalizadas: 20,
        reportes: 14,
        reportesFueraDelArea: 0,
        zonas: {
          type: "FeatureCollection",
          features: [
            { type: "Feature", id: "898b221a42fffff", geometry: hexPoly(-63.18), properties: { idHex: "898b221a42fffff", reportes: 6, vecinos: 6, z: 3.1, p: 0.002, concentracion: "Alta" } },
          ],
        },
        metodo: "Getis-Ord Gi* (alerta-core) con pesos binarios de 1 anillo(s) H3.",
        aviso: "Muestran dónde se concentran los reportes; no indican causa ni explican por qué ocurren.",
        nota: null,
      },
      meta: {},
    });
  }
  if (url.startsWith("/api/analisis/susceptibilidad?")) {
    return json(200, {
      data: {
        idInstantanea: 1,
        versionModelo: "ahp-v1",
        fuente: "AHP Sentinel-2 + OSM + GLO-30",
        fechaModelo: "2026-12-08",
        clases: ["Muy baja", "Baja", "Media", "Alta", "Muy alta"],
        tramos: {
          type: "FeatureCollection",
          features: [
            { type: "Feature", id: 11, geometry: { type: "LineString", coordinates: [[-63.18, -17.78], [-63.17, -17.79]] }, properties: { idTramo: 11, indice: 0.82, clase: "Muy alta", versionModelo: "ahp-v1" } },
          ],
        },
        nota: "Índice de susceptibilidad a anegamiento por tramo: no anticipa si un tramo se va a anegar.",
      },
      meta: {},
    });
  }
  return json(404, {});
});

const cuentaValidador = { id: "v1", email: "vale@example.com", nombre: "Vale", roles: ["Validador"], estado: "Activa", vinculadaLocal: true };
const cuentaCuadrilla = { id: "c1", email: "ana@example.com", nombre: "Ana", roles: ["Cuadrilla"], estado: "Activa", vinculadaLocal: true };

async function abrirSala(cuenta = cuentaValidador): Promise<FakeMap> {
  render(
    <MemoryRouter>
      <SalaDeSituacion
        cuenta={cuenta}
        dependenciasMotor={{ cargarMotor: async () => alertaCoreMock as unknown as AlertaCoreModule, cache: cacheEnMemoria() }}
      />
    </MemoryRouter>,
  );
  await waitFor(() => expect(engine.maps).toHaveLength(1));
  const map = engine.maps[0];
  const images = new Set<string>();
  Object.assign(map, {
    hasImage: (id: string) => images.has(id),
    addImage: (id: string) => images.add(id),
    removeLayer: (id: string) => map.layers.delete(id),
    getLayersOrder: () => [...map.layers.keys()],
    moveLayer: (id: string, antes: string) => {
      const layer = map.layers.get(id);
      map.layers.delete(id);
      const entries = [...map.layers];
      entries.splice(entries.findIndex(([key]) => key === antes), 0, [id, layer]);
      map.layers = new Map(entries);
    },
  });
  map.setStyle.mockImplementation(() => { map.layers.clear(); map.sources.clear(); images.clear(); });
  await act(async () => { map.emit("style.load"); map.emit("load"); });
  return map;
}

/** D3 (T58): the full analysis opens from the «Capas» panel (the former «Análisis» tab). */
async function abrirAnalisis() {
  fireEvent.click(screen.getByRole("button", { name: /^Capas/ }));
  fireEvent.click(await screen.findByRole("button", { name: "Abrir el análisis detallado: escenarios, cálculos y fuentes" }));
}

const fuente = (map: FakeMap, id: string) => map.getSource(id)?.data as GeoJSON.FeatureCollection | undefined;

beforeEach(() => {
  fetchMock.mockClear();
  localStorage.removeItem("alerta-crucena.tema");
  resetEngine();
  resetSignalr();
  vi.stubGlobal("fetch", fetchMock);
});
afterEach(() => vi.unstubAllGlobals());

describe("Sala de situación — Análisis espacial (E9)", () => {
  it("hides the Análisis tab from Cuadrilla accounts (requires Validador or Administrador)", async () => {
    await abrirSala(cuentaCuadrilla);
    expect(screen.queryByRole("tab", { name: "Análisis" })).not.toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: /^Capas/ }));
    expect(await screen.findByRole("dialog", { name: "Capas del mapa" })).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /análisis detallado/ })).not.toBeInTheDocument();
  });

  it("loads accessibility (Actual/Base/Saved), draws H3 hexagons, shows threshold population and D8 sources", async () => {
    const map = await abrirSala(cuentaValidador);
    await abrirAnalisis();

    const panel = await screen.findByRole("region", { name: "Análisis espacial" });
    expect(await within(panel).findByText(/1 hexágono H3 · sin ruta: 0/)).toBeInTheDocument();
    expect(within(panel).getByText(/Población a más de 15 min: 450/)).toBeInTheDocument();
    expect(within(panel).getByText(/WorldPop Global2 R2025A/)).toBeInTheDocument();
    expect(within(panel).getByText(/4,5 ms/)).toBeInTheDocument();
    await waitFor(() => expect(fuente(map, "analisis-accesibilidad")?.features).toHaveLength(1));

    // Switch to saved scenario #7 ("Corte canal").
    const selectEsc = within(panel).getByLabelText("Escenario");
    await within(selectEsc).findByRole("option", { name: /Corte canal/ });
    fireEvent.change(selectEsc, { target: { value: "7" } });
    expect(await within(panel).findByText(/Diferencia contra el escenario base vigente/)).toBeInTheDocument();
  });

  it("loads Gi* concentration and AHP susceptibility onto the Sala map with honest method disclaimers", async () => {
    const map = await abrirSala(cuentaValidador);
    await abrirAnalisis();
    const panel = await screen.findByRole("region", { name: "Análisis espacial" });

    fireEvent.click(within(panel).getByRole("button", { name: "Concentración (Gi*)" }));
    fireEvent.click(within(panel).getByRole("button", { name: "Calcular concentración" }));
    expect(await within(panel).findByText(/no indican causa ni explican por qué ocurren/)).toBeInTheDocument();
    await waitFor(() => expect(fuente(map, "analisis-concentracion")?.features[0]?.properties?.bandaSala).toBe("p99"));

    fireEvent.click(within(panel).getByRole("button", { name: "Susceptibilidad" }));
    fireEvent.click(within(panel).getByRole("button", { name: "Cargar en área visible" }));
    expect(await within(panel).findByText(/ahp-v1/)).toBeInTheDocument();
    expect(within(panel).getByText(/no anticipa si un tramo se va a anegar/)).toBeInTheDocument();
    await waitFor(() => expect(fuente(map, "analisis-susceptibilidad")?.features[0]?.properties).toMatchObject({ bandaSala: "alto", indice: 0.82 }));
  });

  it("draws the active quick layers under operations and restores them without refetching on theme swaps", async () => {
    const map = await abrirSala();
    fireEvent.click(screen.getByRole("button", { name: /^Capas/ }));
    const panel = screen.getByRole("dialog", { name: "Capas del mapa" });
    const indice = within(panel).getByRole("checkbox", { name: /^Índice de susceptibilidad/ });
    fireEvent.click(indice);
    fireEvent.click(within(panel).getByRole("checkbox", { name: /^Concentración/ }));
    fireEvent.click(within(panel).getByRole("checkbox", { name: /^Accesibilidad/ }));
    fireEvent.click(await within(panel).findByRole("button", { name: "Hospitales" }));
    const capasEsperadas = ["analisis-accesibilidad-fill", "analisis-concentracion-fill", "analisis-susceptibilidad-line", ...CAPAS_SERVICIOS_SALA, "sala-restricciones-line", "sala-incidentes-simbolos-icono"];
    const verificar = () => {
      expect([...map.layers.keys()].filter((id) => capasEsperadas.includes(id))).toEqual(capasEsperadas);
      expect(fuente(map, "analisis-accesibilidad")?.features[0]?.properties?.bandaSala).toBe("menos10");
      expect(fuente(map, "analisis-servicios")?.features[0]?.properties?.icono).toBe("sala-servicio-hospital");
    };
    await waitFor(verificar);
    const leyenda = within(screen.getByRole("list", { name: "Leyenda del mapa" }));
    expect(leyenda.getAllByRole("listitem")).toHaveLength(7);
    for (const texto of ["95 %", "99 %", "Bajo", "Medio", "Alto", "<10 min", "Hospitales"]) expect(leyenda.getByText(texto)).toBeInTheDocument();
    expect(leyenda.queryByText("Bomberos")).not.toBeInTheDocument();
    expect(screen.getAllByRole("link", { name: "OpenStreetMap" })).toHaveLength(1);
    const consultas = () => fetchMock.mock.calls.filter(([u]) => /api\/(analisis|public\/servicios\?)/.test(u));
    const antes = consultas().length;
    for (const tema of ["light", "dark"] as const) {
      act(() => guardarTema(tema));
      await act(async () => { map.emit("style.load"); });
      verificar();
      expect(consultas()).toHaveLength(antes);
    }

    fireEvent.click(indice);
    expect(fuente(map, "analisis-susceptibilidad")?.features ?? []).toEqual([]);
    expect(leyenda.queryByText("Bajo")).not.toBeInTheDocument();
    fireEvent.click(within(panel).getByRole("button", { name: "Hospitales" }));
    expect(fuente(map, "analisis-servicios")?.features ?? []).toEqual([]);
    expect(leyenda.queryByText("Hospitales")).not.toBeInTheDocument();
  });

  it("opens service detail from points, icons and names using the new query IDs", async () => {
    const map = await abrirSala();
    const query = vi.spyOn(map, "queryRenderedFeatures");
    fireEvent.click(screen.getByRole("button", { name: /^Capas/ }));
    const capas = within(screen.getByRole("dialog", { name: "Capas del mapa" }));
    fireEvent.click(await capas.findByRole("button", { name: "Todos" }));
    await waitFor(() => expect(fuente(map, "analisis-servicios")?.features).toHaveLength(2));
    for (const [index, id] of CAPAS_SERVICIOS_SALA.entries()) {
      const esPunto = index === 0;
      map.hits = [{ layer: { id }, properties: { id: esPunto ? "p1" : "h1" } }];
      act(() => map.emit("click", { lngLat: { lat: -17.78, lng: -63.18 }, point: { x: 10, y: 20 } }));
      expect(query).toHaveBeenLastCalledWith([10, 20], { layers: expect.arrayContaining([...CAPAS_SERVICIOS_SALA]) });
      const detalle = within(screen.getByRole("region", { name: "Detalle del servicio" }));
      expect(detalle.getByRole("heading", { name: esPunto ? "Puesto de prueba" : "Hospital de prueba" })).toBeInTheDocument();
      fireEvent.click(detalle.getByRole("button", { name: "Cerrar detalle de servicio" }));
    }
  });

  it("ignores a quick result after the operator switches its layer off while loading", async () => {
    const responder = fetchMock.getMockImplementation()!;
    let entregar!: (r: Response) => void;
    fetchMock.mockImplementation((url) => url.startsWith("/api/analisis/susceptibilidad?")
      ? new Promise((resolve) => { entregar = resolve; }) : responder(url));
    try {
      const map = await abrirSala();
      fireEvent.click(screen.getByRole("button", { name: /^Capas/ }));
      const panel = within(screen.getByRole("dialog", { name: "Capas del mapa" }));
      const control = panel.getByRole("checkbox", { name: /^Índice de susceptibilidad/ });
      fireEvent.click(control);
      expect(panel.getByText("Cargando…")).toBeInTheDocument();
      fireEvent.click(control);
      const respuesta = await responder("/api/analisis/susceptibilidad?bbox=x");
      await act(async () => entregar(respuesta));
      expect(control).not.toBeChecked();
      expect(panel.queryByText(/no anticipa si un tramo/)).not.toBeInTheDocument();
      expect(fuente(map, "analisis-susceptibilidad")?.features ?? []).toEqual([]);
    } finally {
      fetchMock.mockImplementation(responder);
    }
  });

  it("adapts only the dark base style on first load and after toggling back", async () => {
    const map = await abrirSala();
    const capas = [
      { id: "highway_major_inner", type: "line", source: "openmaptiles", "source-layer": "transportation", paint: { "line-color": "#222", "line-width": { stops: [[10, 1], [16, 4]] } } },
      { id: "place_suburb", type: "symbol", source: "openmaptiles", "source-layer": "place", paint: { "text-color": "#888" } },
    ];
    const dark = { id: "dark", version: 8, sources: { openmaptiles: { type: "vector" } }, layers: capas };
    const bright = { ...dark, id: "bright" };
    expect(map.options.style).toMatch(/\/dark\.json$/);
    expect(map.options.attributionControl).toBe(false);
    const ajustar = map.options.transformStyle;
    expect(ajustar(undefined, dark).layers.map((c: { paint: unknown }) => c.paint)).toEqual([
      { "line-color": "#596677", "line-width": { stops: [[10, 2.8], [16, 4]] } },
      { "text-color": "#e5edf7" },
    ]);
    act(() => guardarTema("light"));
    expect(map.setStyle).toHaveBeenLastCalledWith(expect.stringMatching(/\/bright\.json$/), { diff: false });
    expect(ajustar(dark, bright)).toBe(bright);
    await act(async () => { map.emit("style.load"); });
    act(() => guardarTema("dark"));
    expect(map.setStyle).toHaveBeenLastCalledWith(expect.stringMatching(/\/dark\.json$/), { diff: false });
    expect(ajustar(bright, dark)).not.toBe(dark);
    expect(dark.layers).toEqual(capas);
  });
});
