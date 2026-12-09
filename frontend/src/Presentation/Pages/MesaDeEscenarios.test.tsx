import { act, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { MemoryRouter } from "react-router-dom";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import MesaDeEscenarios from "./MesaDeEscenarios";
import { engine, resetEngine, type FakeMap } from "@/test/maplibreMock";
import { alertaCoreMock, core, resetCore } from "@/test/alertaCoreMock";
import { cacheEnMemoria } from "@/Infrastructure/Storage/grafoCache";
import { MOTIVO_SIN_SERVICIOS, type FuenteServicios } from "@/Application/Services/serviciosEmergencia";
import type { AlertaCoreModule } from "@/Infrastructure/Engine/motorEscenarios";

vi.mock("maplibre-gl", async () => (await import("@/test/maplibreMock")).maplibreMock);
vi.stubGlobal("ResizeObserver", class { observe = vi.fn(); disconnect = vi.fn(); });

const json = (status: number, body: unknown) => new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });
const cuenta = { id: "c1", email: "vale@example.com", nombre: "Vale", roles: ["Validador"], estado: "Activa", vinculadaLocal: true };
const bytes = new TextEncoder().encode("grafo vigente");
let sha = "";
let grafoStatus = 200;
let restricciones: { status: number; sha?: string; items: unknown[] } = { status: 200, items: [] };
const fetchMock = vi.fn(async (input: string) => {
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
  fetchMock.mockClear();
  resetEngine();
  resetCore();
  vi.stubGlobal("fetch", fetchMock);
});
afterEach(() => vi.unstubAllGlobals());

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

  it("computes accessibility live from a service source when one exists", async () => {
    const servicios: FuenteServicios = { listar: async () => ({ disponible: true, servicios: [{ id: "h1", nombre: "Hospital de prueba", tipo: "Hospital", lat: -17.78, lon: -63.18, fuente: "fuente de prueba", fecha: "2026-12-01" }] }) };
    await abrir(servicios);
    const acc = screen.getByRole("region", { name: "Accesibilidad a servicios de emergencia" });
    expect(await within(acc).findByText("2 hexágonos H3 alcanzados · sin ruta: base 0, escenario 1")).toBeInTheDocument();
    expect(within(acc).getByText(/1 servicio · fuente de prueba \(2026-12-01\)/)).toBeInTheDocument();
    expect(core.accessCalls.map((c) => c.restrictions.items.length)).toEqual([0, 1]);
  });

  it("reports that saving in the API does not exist and exports the scenario as JSON", async () => {
    const createObjectURL = vi.fn((_blob: Blob) => "blob:escenario");
    const originales = { createObjectURL: URL.createObjectURL, revokeObjectURL: URL.revokeObjectURL };
    Object.assign(URL, { createObjectURL, revokeObjectURL: vi.fn() });
    const click = vi.spyOn(HTMLAnchorElement.prototype, "click").mockImplementation(() => {});
    const map = await abrir();
    await herramienta("Cortar tramo");
    await tocar(map, tramo13);
    expect(screen.getByText(/Guardar en la API todavía no está disponible \(falta POST \/api\/analisis\/escenarios\)/)).toBeInTheDocument();
    fireEvent.change(screen.getByLabelText("Nombre del escenario"), { target: { value: "Prueba canal" } });
    fireEvent.click(screen.getByRole("button", { name: "Exportar JSON" }));
    expect(click).toHaveBeenCalledTimes(1);
    // jsdom's Blob has no text(): read it with FileReader.
    const texto = await new Promise<string>((resolve) => { const lector = new FileReader(); lector.onload = () => resolve(String(lector.result)); lector.readAsText(createObjectURL.mock.calls[0][0]); });
    const doc = JSON.parse(texto);
    expect(doc).toMatchObject({ formato: "alerta-crucena/escenario", version: 1, nombre: "Prueba canal", grafo: { idArchivoGrafo: 7, sha256: sha } });
    expect(doc.tramos.map((t: { idTramo: number; origen: string }) => [t.idTramo, t.origen])).toEqual([[11, "vigente"], [13, "manual"]]);
    click.mockRestore();
    await new Promise((resolve) => setTimeout(resolve, 0)); // saveFile revokes the URL on the next tick
    Object.assign(URL, originales);
  });
});
