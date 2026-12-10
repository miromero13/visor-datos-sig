import { act, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { MemoryRouter } from "react-router-dom";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { SalaDeSituacion } from "./SalaDeSituacion";
import { engine, resetEngine, type FakeMap } from "@/test/maplibreMock";
import { resetSignalr } from "@/test/signalrMock";
import { alertaCoreMock } from "@/test/alertaCoreMock";
import { cacheEnMemoria } from "@/Infrastructure/Storage/grafoCache";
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
    await waitFor(() => expect(fuente(map, "analisis-concentracion")?.features).toHaveLength(1));

    fireEvent.click(within(panel).getByRole("button", { name: "Susceptibilidad" }));
    fireEvent.click(within(panel).getByRole("button", { name: "Cargar en área visible" }));
    expect(await within(panel).findByText(/ahp-v1/)).toBeInTheDocument();
    expect(within(panel).getByText(/no anticipa si un tramo se va a anegar/)).toBeInTheDocument();
    await waitFor(() => expect(fuente(map, "analisis-susceptibilidad")?.features).toHaveLength(1));
  });
});
