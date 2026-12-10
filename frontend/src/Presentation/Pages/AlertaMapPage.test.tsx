import { act, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { MemoryRouter } from "react-router-dom";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { App } from "@/App";
import { engine, resetEngine } from "@/test/maplibreMock";
import { resetGoogleIdentityLoader } from "@/Infrastructure/Google/googleIdentity";
import { resetGsi } from "@/test/googleIdentityMock";
import { LIMITES_BOLIVIA, ZOOM_MINIMO_BOLIVIA } from "@/Infrastructure/Maps/mapServer";
import { CLAVE_TEMA } from "@/Presentation/Hooks/useTemaAlerta";

vi.mock("maplibre-gl", async () => (await import("@/test/maplibreMock")).maplibreMock);
vi.stubGlobal("ResizeObserver", class { observe = vi.fn(); disconnect = vi.fn(); });

const json = (status: number, body: unknown) => new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });
const catalogo = {
  categorias: [
    { categoria: "AguaDrenaje", nombre: "Agua y drenaje", tipos: [] },
    { categoria: "TransitoVias", nombre: "Tránsito y vías", tipos: [] },
  ],
  avisoSeguridad: { texto: "Si hay peligro inmediato, alejate y llamá a emergencias. Después reportá acá.", numerosEmergencia: [], numerosVerificados: false },
};
const feature = (id: string, estado: string, derivadoA: unknown = null) => ({
  type: "Feature", id, geometry: { type: "Point", coordinates: [-63.18, -17.78] },
  properties: { idTipo: 3, tipo: "Calle anegada", categoria: "AguaDrenaje", estado, fechaValidacion: "2026-12-09T10:00:00Z", vigenteHasta: "2026-12-09T22:00:00Z", derivadoA },
});
const derivado = feature("d1", "Derivado", { nombre: "Entidad de prueba", etiqueta: "Derivado a Entidad de prueba", canalOficialUrl: "https://example.org/reclamos", canalOficialTexto: "Reclamos en línea", verificado: false });
const cuenta = { id: "c1", email: "ana@example.com", nombre: "Ana Pérez", roles: ["Ciudadano"], estado: "Activa", vinculadaLocal: false };
const osrmLine = { type: "LineString", coordinates: [[-63.1821, -17.7834], [-63.126, -17.832]] };

const alertaLluvia = (extra: Record<string, unknown> = {}) => ({
  nivel: "SinUmbralCalibrado", alertaActiva: false, aplicaA: "AguaDrenaje",
  mensaje: "Sin umbral calibrado: los umbrales de lluvia todavía no fueron calibrados con eventos históricos.",
  lluviaObservadaMm: 0.4, precipitacionMm: 12.5, precipitacionMaxHorariaMm: 3.1, umbralMm: null, fuenteUmbral: null,
  fuente: "Open-Meteo (https://open-meteo.com)", fechaPronostico: "2026-12-09T14:00:00Z", vigenteDesde: "2026-12-09T14:00:00Z", vigenteHasta: "2026-12-10T14:00:00Z",
  desactualizado: false, atribucion: "Datos meteorológicos de Open-Meteo (CC BY 4.0); condiciones de uso para servicio público pendientes de confirmación (P9).",
  ...extra,
});

let incidentes: unknown[] = [];
let sesion = false;
let lluvia: { status: number; body: unknown } = { status: 200, body: { data: alertaLluvia(), meta: {} } };
const fetchMock = vi.fn(async (input: string, init?: RequestInit) => {
  const url = String(input);
  if (url.startsWith("/api/public/tipos-incidente")) return json(200, { data: catalogo });
  if (url.startsWith("/api/public/incidentes")) return json(200, { data: { type: "FeatureCollection", features: incidentes } });
  if (url === "/api/public/clima/alerta") return json(lluvia.status, lluvia.body);
  if (url === "/api/cuentas/yo") return sesion ? json(200, { data: { cuenta } }) : json(401, {});
  if (url === "/api/auth/alerta/refresh") return json(401, {});
  if (url.includes("/osrm/route/v1/driving/")) return json(200, { code: "Ok", routes: [{ geometry: osrmLine, distance: 9860, duration: 855 }] });
  if (url === "/api/rutas" && init?.method === "POST") return json(200, { data: { motor: "osrm", resultado: "Ruta", fechaInstantaneaOsm: "2026-12-07T21:21:35+00:00", ruta: null } });
  if (url.startsWith("/api/public/accesibilidad?")) {
    return json(200, {
      data: {
        escenario: "Actual",
        idEscenario: null,
        servicio: "Hospital",
        instante: "2026-12-09T15:00:00Z",
        hexagonos: {
          type: "FeatureCollection",
          features: [
            { type: "Feature", id: "898b221a42fffff", geometry: { type: "Polygon", coordinates: [[[-63.18, -17.78], [-63.175, -17.78], [-63.175, -17.785], [-63.18, -17.78]]] }, properties: { idHex: "898b221a42fffff", costoMs: 180_000, minutos: 3, costoMsBase: 120_000, minutosBase: 2, diferenciaMinutos: 1, poblacion: 500 } },
          ],
        },
        resumen: { celdas: 1, celdasSinRuta: 0, serviciosEnRed: 12, serviciosFueraDeRed: 0, idsServiciosFueraDeRed: [] },
        umbral: { minutos: null, justificacion: null, poblacionSobreUmbral: null, poblacionSinRuta: null, poblacionSinDato: null, nota: "No hay un umbral configurado: el indicador de población queda vacío." },
        fuentes: {
          servicios: { fuente: "© colaboradores de OpenStreetMap (ODbL)", fecha: "2026-12-07T21:21:35Z" },
          red: { fuente: "© colaboradores de OpenStreetMap (ODbL); grafo vial de alerta-build", fecha: "2026-12-07T21:21:35Z", idArchivoGrafo: 1, sha256: "ab" },
          poblacion: { fuente: "WorldPop Global2 R2025A", fecha: "2026-01-01" },
          restricciones: { fuente: "Bloqueos y penalizaciones vigentes", cantidad: 1, instante: "2026-12-09T15:00:00Z" },
        },
        calculo: { ms: 3.5, enCache: true, calculadoEn: "2026-12-09T15:00:00Z" },
      },
      meta: {},
    });
  }
  return json(404, {});
});
const publicCalls = () => fetchMock.mock.calls.map(([url]) => String(url)).filter((url) => url.startsWith("/api/public/incidentes"));

async function openMap(path = "/") {
  render(<MemoryRouter initialEntries={[path]}><App /></MemoryRouter>);
  await waitFor(() => expect(engine.maps).toHaveLength(1));
  const map = engine.maps[0];
  await act(async () => { map.emit("style.load"); map.emit("load"); });
  return map;
}

beforeEach(() => {
  resetEngine();
  fetchMock.mockClear();
  incidentes = [];
  sesion = false;
  lluvia = { status: 200, body: { data: alertaLluvia(), meta: {} } };
  vi.stubGlobal("fetch", fetchMock);
  vi.stubEnv("VITE_MAP_SERVER_URL", "https://maps.devhooh.com");
  vi.stubEnv("VITE_GOOGLE_CLIENT_ID", "web-client");
  // jsdom has no prefers-color-scheme: the original tests run on the light theme (bright style), saved as a choice.
  window.localStorage.setItem(CLAVE_TEMA, "light");
});
afterEach(() => {
  window.localStorage.clear();
  resetGsi();
  resetGoogleIdentityLoader();
  vi.unstubAllEnvs();
});

describe("Alerta Cruceña public map at / (D24, PT-43)", () => {
  it("shows validated and derived incidents of the visible area with the derived label and official link", async () => {
    incidentes = [feature("v1", "Validado"), derivado];
    const map = await openMap();
    expect(screen.getByRole("heading", { level: 1, name: "Alerta Cruceña" })).toBeInTheDocument();
    expect(map.options.style).toBe("https://maps.devhooh.com/styles/bright.json");
    expect(map.options.attributionControl.customAttribution.join(" ")).toMatch(/OpenStreetMap[\s\S]*OpenMapTiles/);
    expect(await screen.findByText("2 incidentes validados en el área visible.")).toBeInTheDocument();
    expect(publicCalls()[0]).toBe("/api/public/incidentes?bbox=-63.25%2C-17.85%2C-63.1%2C-17.7");
    const list = screen.getByRole("list", { name: "Incidentes en el área visible" });
    expect(within(list).getAllByRole("listitem")).toHaveLength(2);
    expect(within(list).getByText("Derivado a Entidad de prueba")).toBeInTheDocument();
    expect(within(list).getByRole("link", { name: /Reclamos en línea/ })).toHaveAttribute("href", "https://example.org/reclamos");
    expect(within(list).getByText("Canal todavía sin verificar con una fuente oficial.")).toBeInTheDocument();
    expect(map.getSource("alerta-incidentes").data.features.map((f: { id: string }) => f.id)).toEqual(["v1", "d1"]);
  });

  it("refetches once after the map stops moving and filters by category chips", async () => {
    const map = await openMap();
    expect(await screen.findByText("No hay incidentes validados en esta zona por ahora.")).toBeInTheDocument();
    map.bounds = [-63.3, -17.9, -63.2, -17.8];
    act(() => { map.emit("moveend"); map.emit("moveend"); });
    await waitFor(() => expect(publicCalls()).toHaveLength(2));
    expect(publicCalls()[1]).toBe("/api/public/incidentes?bbox=-63.3%2C-17.9%2C-63.2%2C-17.8");
    await new Promise((resolve) => setTimeout(resolve, 400));
    expect(publicCalls()).toHaveLength(2);

    const chips = await screen.findByRole("group", { name: "Filtrar por categoría" });
    expect(within(chips).getAllByRole("button").map((b) => b.textContent)).toEqual(["Todas", "Agua y drenaje", "Tránsito y vías"]);
    fireEvent.click(within(chips).getByRole("button", { name: "Agua y drenaje" }));
    await waitFor(() => expect(publicCalls().at(-1)).toBe("/api/public/incidentes?bbox=-63.3%2C-17.9%2C-63.2%2C-17.8&categoria=AguaDrenaje"));
    expect(within(chips).getByRole("button", { name: "Agua y drenaje" })).toHaveAttribute("aria-pressed", "true");
  });

  it("offers no reporting and no route option without a Google session, and links the legal drafts", async () => {
    await openMap();
    expect(await screen.findByText("Ingresá con Google para pedir rutas.")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Calcular ruta" })).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /reportar/i })).not.toBeInTheDocument();
    expect(screen.getByText("En la web no se reporta. Los reportes se envían desde la app Android Alerta Cruceña.")).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "Aviso de privacidad" })).toHaveAttribute("href", "/privacidad");
    expect(screen.getByRole("link", { name: "Condiciones de uso" })).toHaveAttribute("href", "/condiciones");
    expect(fetchMock.mock.calls.some(([url]) => String(url) === "/api/rutas")).toBe(false);
    // The water-module session is never checked here, so an anonymous visitor is never sent to /login.
    expect(fetchMock.mock.calls.some(([url]) => ["/api/auth/session", "/api/auth/refresh"].includes(String(url)))).toBe(false);
  });

  it("with a Google session picks origin and destination on the map, asks the API first (graph-first, 030a2a9), falls back to OSRM and draws the route", async () => {
    sesion = true;
    const map = await openMap();
    expect(await screen.findByText("Sesión iniciada como Ana Pérez")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Elegir origen en el mapa" }));
    act(() => map.emit("click", { lngLat: { lat: -17.7834, lng: -63.1821 }, point: { x: 1, y: 1 } }));
    fireEvent.click(screen.getByRole("button", { name: "Elegir destino en el mapa" }));
    act(() => map.emit("click", { lngLat: { lat: -17.832, lng: -63.126 }, point: { x: 2, y: 2 } }));
    expect(screen.getByText("Punto en el mapa (-17.78340, -63.18210)")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Calcular ruta" }));

    const status = await screen.findByText("La ruta no pasa por ningún corte validado.");
    const box = status.closest("[role=status]") as HTMLElement;
    expect(within(box).getByText("9,9 km · 14 min")).toBeInTheDocument();
    expect(within(box).getByText("Motor: OSRM (servidor de mapas)")).toBeInTheDocument();
    expect(within(box).getByText("Red vial: OpenStreetMap del 07/12/2026.")).toBeInTheDocument();
    const rutas = fetchMock.mock.calls.find(([url]) => String(url) === "/api/rutas")!;
    expect(JSON.parse(String(rutas[1]!.body))).toEqual({ origen: { lat: -17.7834, lon: -63.1821 }, destino: { lat: -17.832, lon: -63.126 }, canal: "Web" });
    await waitFor(() => expect(map.getSource("alerta-ruta").data.features[0].geometry).toEqual(osrmLine));
    expect(map.getSource("alerta-ruta-puntos").data.features.map((f: { properties: { rol: string } }) => f.properties.rol)).toEqual(["origen", "destino"]);
    expect(map.fitBounds).toHaveBeenCalledWith([[-63.1821, -17.832], [-63.126, -17.7834]], { padding: 60, maxZoom: 16 });
  });

  it("has no fair mode: the public map stays on the bright style with routes and the panel link", async () => {
    incidentes = [derivado];
    sesion = true;
    const map = await openMap();
    await screen.findByText("1 incidente validado en el área visible.");
    expect(map.options.style).toBe("https://maps.devhooh.com/styles/bright.json");
    expect(screen.queryByRole("button", { name: /modo feria/i })).not.toBeInTheDocument();
    expect(screen.queryByText(/modo feria/i)).not.toBeInTheDocument();
    expect(screen.getByRole("heading", { name: "Rutas que evitan los cortes" })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "Panel del equipo" })).toHaveAttribute("href", "/panel");
  });

  it("does not serve /feria as a route of the public map", async () => {
    render(<MemoryRouter initialEntries={["/feria"]}><App /></MemoryRouter>);
    expect(await screen.findByRole("heading", { name: /información geográfica, vista con contexto/i })).toBeInTheDocument();
    expect(screen.queryByRole("region", { name: "Mapa de incidentes" })).not.toBeInTheDocument();
    expect(engine.maps).toHaveLength(0);
  });

  it("loads public accessibility without session when enabled, drawing H3 hexagons with D8 source and date", async () => {
    const map = await openMap();
    fireEvent.click(screen.getByRole("button", { name: "Mostrar accesibilidad" }));
    const acc = await screen.findByRole("region", { name: "Accesibilidad a emergencias" });
    expect(await within(acc).findByText(/1 hexágono H3 · sin ruta: 0/)).toBeInTheDocument();
    expect(within(acc).getByText(/WorldPop Global2 R2025A/)).toBeInTheDocument();
    expect(within(acc).getByText(/No hay un umbral configurado/)).toBeInTheDocument();
    await waitFor(() => expect(map.getSource("analisis-accesibilidad")?.data.features).toHaveLength(1));
  });
});

describe("Rain alert on the public map (T34, D8, E9.4)", () => {
  it("shows the honest uncalibrated state with observed and forecast rain, source and date", async () => {
    await openMap();
    const aviso = await screen.findByRole("region", { name: "Alerta de lluvia" });
    expect(await within(aviso).findByText("Sin umbral calibrado")).toBeInTheDocument();
    expect(within(aviso).getByText("Sin umbral calibrado: los umbrales de lluvia todavía no fueron calibrados con eventos históricos.")).toBeInTheDocument();
    expect(within(aviso).getByText("Lluvia observada: 0,4 mm · Pronóstico: 12,5 mm (máx. 3,1 mm por hora)")).toBeInTheDocument();
    expect(within(aviso).getByText("Fuente: Open-Meteo (https://open-meteo.com) · pronóstico del 09/12/2026 10:00 (hora de Santa Cruz)")).toBeInTheDocument();
    expect(within(aviso).getByText(/CC BY 4\.0/)).toBeInTheDocument();
    expect(within(aviso).queryByText(/Umbral:/)).not.toBeInTheDocument();
    expect(screen.queryByText(/La alerta de lluvia todavía no está publicada/)).not.toBeInTheDocument();
  });

  it("shows an active level with its calibrated threshold and source, and warns when the data are stale", async () => {
    lluvia = { status: 200, body: { data: alertaLluvia({ nivel: "Naranja", alertaActiva: true, mensaje: "Alerta Naranja por lluvia para zonas anegables (Agua y drenaje).", umbralMm: 45, fuenteUmbral: "Registro histórico de eventos 2015–2025", desactualizado: true }) } };
    await openMap();
    const aviso = await screen.findByRole("region", { name: "Alerta de lluvia" });
    expect(await within(aviso).findByText("Alerta naranja")).toBeInTheDocument();
    expect(within(aviso).getByText("Alerta Naranja por lluvia para zonas anegables (Agua y drenaje).")).toBeInTheDocument();
    expect(within(aviso).getByText("Umbral: 45 mm · fuente: Registro histórico de eventos 2015–2025")).toBeInTheDocument();
    expect(within(aviso).getByText("Los datos de Open-Meteo pueden estar desactualizados.")).toBeInTheDocument();
  });

  it("shows the no-readings state as the API gives it, without figures", async () => {
    lluvia = { status: 200, body: { data: alertaLluvia({ nivel: "SinDatos", mensaje: "Todavía no hay lecturas de precipitación disponibles.", lluviaObservadaMm: null, precipitacionMm: null, precipitacionMaxHorariaMm: null, fechaPronostico: null, desactualizado: true }) } };
    await openMap();
    const aviso = await screen.findByRole("region", { name: "Alerta de lluvia" });
    expect(await within(aviso).findByText("Sin datos")).toBeInTheDocument();
    expect(within(aviso).getByText("Todavía no hay lecturas de precipitación disponibles.")).toBeInTheDocument();
    expect(within(aviso).queryByText(/Lluvia observada/)).not.toBeInTheDocument();
    expect(within(aviso).queryByText(/desactualizados/)).not.toBeInTheDocument();
  });

  it("says so when the alert cannot be loaded", async () => {
    lluvia = { status: 503, body: { detail: "El servicio de alerta de lluvia no está disponible. Volvé a intentar en unos minutos." } };
    await openMap();
    const aviso = await screen.findByRole("region", { name: "Alerta de lluvia" });
    expect(await within(aviso).findByRole("alert")).toHaveTextContent("El servicio de alerta de lluvia no está disponible. Volvé a intentar en unos minutos.");
  });
});

describe("diseño flotante y temas (T43c, S18-S20)", () => {
  const raiz = () => screen.getByRole("region", { name: "Mapa de incidentes" }).parentElement as HTMLElement;

  it("with the light theme saved uses the map server bright style, bounded to Bolivia", async () => {
    window.localStorage.setItem(CLAVE_TEMA, "light");
    const map = await openMap();
    expect(map.options.style).toBe("https://maps.devhooh.com/styles/bright.json");
    expect(map.options.maxBounds).toEqual(LIMITES_BOLIVIA);
    expect(map.options.minZoom).toBe(ZOOM_MINIMO_BOLIVIA);
    expect(raiz().style.getPropertyValue("--a-fondo")).toBe("#eef2f6");
    expect(screen.getByRole("button", { name: "Cambiar a modo oscuro" })).toBeInTheDocument();
  });

  it("with the dark theme saved uses the map server dark style and the dark tokens on the page root", async () => {
    window.localStorage.setItem(CLAVE_TEMA, "dark");
    const map = await openMap();
    expect(map.options.style).toBe("https://maps.devhooh.com/styles/dark.json");
    expect(raiz().style.getPropertyValue("--a-fondo")).toBe("#0a0d11");
    expect(raiz().style.getPropertyValue("--a-texto")).toBe("#e7edf3");
    expect(raiz().className).toContain("h-[100dvh]");
    expect(screen.queryByText(/modo feria/i)).not.toBeInTheDocument();
  });

  it("the theme button swaps the map style and redraws incidents and the route after style.load", async () => {
    window.localStorage.setItem(CLAVE_TEMA, "dark");
    incidentes = [feature("v1", "Validado")];
    sesion = true;
    const map = await openMap();
    await screen.findByText("1 incidente validado en el área visible.");
    await screen.findByText("Sesión iniciada como Ana Pérez");
    fireEvent.click(screen.getByRole("button", { name: "Elegir origen en el mapa" }));
    act(() => map.emit("click", { lngLat: { lat: -17.7834, lng: -63.1821 }, point: { x: 1, y: 1 } }));

    fireEvent.click(screen.getByRole("button", { name: "Cambiar a modo claro" }));
    await waitFor(() => expect(map.setStyle).toHaveBeenCalledWith("https://maps.devhooh.com/styles/bright.json", { diff: false }));
    expect(window.localStorage.getItem(CLAVE_TEMA)).toBe("light");
    expect(raiz().style.getPropertyValue("--a-fondo")).toBe("#eef2f6");
    // A new style drops every overlay: they must come back once it loads.
    map.sources.clear();
    map.layers.clear();
    await act(async () => { map.emit("style.load"); });
    await waitFor(() => expect(map.getSource("alerta-incidentes")?.data.features.map((f: { id: string }) => f.id)).toEqual(["v1"]));
    expect(map.getSource("alerta-ruta-puntos")?.data.features.map((f: { properties: { rol: string } }) => f.properties.rol)).toEqual(["origen"]);
    expect(screen.queryByText(/modo feria/i)).not.toBeInTheDocument();

    fireEvent.click(screen.getByRole("button", { name: "Cambiar a modo oscuro" }));
    await waitFor(() => expect(map.setStyle).toHaveBeenLastCalledWith("https://maps.devhooh.com/styles/dark.json", { diff: false }));
  });

  it("adjusts the map server dark style on the client like the Sala, and leaves the bright one as served (T75, S35)", async () => {
    window.localStorage.setItem(CLAVE_TEMA, "dark");
    const map = await openMap();
    expect(map.options.style).toBe("https://maps.devhooh.com/styles/dark.json");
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

  it("replaces MapLibre's zoom control with floating buttons", async () => {
    const map = await openMap();
    expect(raiz().className).toContain("[&_.maplibregl-ctrl-top-left]:hidden");
    const controles = screen.getByRole("group", { name: "Controles del mapa" });
    fireEvent.click(within(controles).getByRole("button", { name: "Acercar" }));
    expect(map.zoomIn).toHaveBeenCalledTimes(1);
    fireEvent.click(within(controles).getByRole("button", { name: "Alejar" }));
    expect(map.zoomOut).toHaveBeenCalledTimes(1);
    fireEvent.click(within(controles).getByRole("button", { name: "Volver a Santa Cruz" }));
    expect(map.easeTo).toHaveBeenCalledWith({ center: [-63.1821, -17.7833], zoom: 12 });
  });

  it("shows the location problems of the map controls in the map status area", async () => {
    await openMap();
    Object.defineProperty(navigator, "geolocation", {
      configurable: true,
      value: { getCurrentPosition: (_ok: unknown, error: (e: { code: number }) => void) => error({ code: 1 }) },
    });
    try {
      fireEvent.click(within(screen.getByRole("group", { name: "Controles del mapa" })).getByRole("button", { name: "Mi ubicación" }));
    } finally {
      Reflect.deleteProperty(navigator, "geolocation");
    }
    expect(await screen.findByText("Permití la ubicación en tu navegador para usar este botón.")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Cerrar" }));
    expect(screen.queryByText("Permití la ubicación en tu navegador para usar este botón.")).not.toBeInTheDocument();
  });

  it("puts brand, rain level, theme button and the panel link on the glass top bar and the rest in one floating panel", async () => {
    await openMap();
    const barra = screen.getByRole("banner");
    expect(within(barra).getByRole("heading", { level: 1, name: "Alerta Cruceña" })).toBeInTheDocument();
    expect(within(barra).getByText("Mapa público de Santa Cruz de la Sierra")).toBeInTheDocument();
    expect(await within(barra).findByText("Lluvia: Sin umbral calibrado")).toBeInTheDocument();
    expect(within(barra).getByRole("button", { name: "Cambiar a modo oscuro" })).toBeInTheDocument();
    expect(within(barra).getByRole("link", { name: "Panel del equipo" })).toHaveAttribute("href", "/panel");
    const panel = screen.getByRole("complementary", { name: "Mapa público" });
    expect(within(panel).getByRole("region", { name: "Incidentes" })).toBeInTheDocument();
    expect(within(panel).getByRole("region", { name: "Alerta de lluvia" })).toBeInTheDocument();
    expect(within(panel).getByRole("heading", { name: "Rutas que evitan los cortes" })).toBeInTheDocument();
    expect(within(panel).getByRole("link", { name: "Aviso de privacidad" })).toBeInTheDocument();
  });
});
