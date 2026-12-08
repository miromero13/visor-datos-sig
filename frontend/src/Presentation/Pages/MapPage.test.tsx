import { act, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { MemoryRouter } from "react-router-dom";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { MapPage } from "./MapPage";

const view = vi.hoisted(() => ({ props: null as any, instances: 0, capture: vi.fn(), showAddress: vi.fn() }));
vi.mock("./Map3D", async () => {
  const React = await import("react");
  return { Map3D: (props: any) => {
    view.props = props;
    React.useEffect(() => { view.instances++; }, []);
    React.useImperativeHandle(props.ref, () => ({ capture: view.capture, zoomIn: vi.fn(), zoomOut: vi.fn(), center: vi.fn(), showAddress: view.showAddress }));
    const features = props.layers.flatMap((layer: any) => (props.data[layer.id]?.features ?? []).map((feature: any) => ({ layer, feature })));
    return <div aria-label={props.flat ? "Mapa 2D interactivo" : "Mapa 3D interactivo"}>
      {features.map(({ layer, feature }: any) => <button key={`${layer.id}-${feature.id}`} onClick={() => props.onSelect(feature, layer)}>Select feature {feature.id}</button>)}
      {!props.flat && <button onClick={() => props.onFallback()}>Volver a vista 2D</button>}
    </div>;
  } };
});
vi.mock("@/Presentation/Components/AddressSearch", () => ({
  AddressSearch: ({ onSelect }: { onSelect: (address: unknown) => void }) => <button onClick={() => onSelect({ id: "W1", label: "Calle Junín, Santa Cruz de la Sierra", lat: -17.78, lon: -63.18 })}>Elegir dirección de prueba</button>,
}));

const mocks = vi.hoisted(() => ({ getLayerDetail: vi.fn(), getLayers: vi.fn(), getLayerFeatures: vi.fn(), getAllFixedCodeFeatures: vi.fn(), getLayerExtent: vi.fn(), searchLayer: vi.fn(), requests: [] as Array<{ signal: AbortSignal; options: { pageSize: number; minimal: boolean; onPage: (page: any, count: number) => void | Promise<void> }; resolve: (value: unknown) => void; reject: (error: unknown) => void }> }));
vi.mock("@/Application/Services/layers", () => mocks);
vi.mock("@/Presentation/Layouts/AuthenticatedLayout", () => ({ AuthenticatedLayout: ({ children }: { children: React.ReactNode }) => <>{children}</> }));

const layer = { id: "Lotes", label: "Lotes", geometryType: "Polygon", srid: 4326 };
const fixedLayer = { id: "CodigosFijos", label: "Códigos fijos", geometryType: "Point", srid: 4326 };
const collection: { type: string; features: Array<{ type: string; id: number; geometry: null; properties: Record<string, unknown> }>; numberReturned: number; limit: number; srid: number } = { type: "FeatureCollection", features: [{ type: "Feature", id: 12, geometry: null, properties: { IdLote: 12 } }], numberReturned: 1, limit: 1000, srid: 4326 };
const pendingFixedRequests = () => mocks.getAllFixedCodeFeatures.mockImplementation((_filters: unknown, signal: AbortSignal, options: any) => new Promise((resolve, reject) => { mocks.requests.push({ signal, options, resolve, reject }); }));
const fixed = (id: number) => ({ type: "Feature", id, geometry: null, properties: { Nombre: "Ana", Estado: 1 } });
const mapFeatureIds = () => (view.props.data.CodigosFijos?.features ?? []).map((feature: { id: number }) => feature.id);

describe("MapPage on MapLibre", () => {
  beforeEach(() => {
    vi.clearAllMocks();
    mocks.requests = []; view.props = null; view.instances = 0;
    mocks.getLayers.mockResolvedValue([layer]);
    mocks.getLayerFeatures.mockResolvedValue(collection);
    mocks.getAllFixedCodeFeatures.mockResolvedValue(collection);
    mocks.getLayerExtent.mockResolvedValue({ west: 0, south: 0, east: 1, north: 1 });
    mocks.searchLayer.mockResolvedValue({ data: { items: [] } });
    mocks.getLayerDetail.mockResolvedValue({ ...collection.features[0], properties: { IdLote: 12, Descripcion: "Full detail" } });
  });

  it("starts with no basemap and no layers visible, offering only the map server styles", async () => {
    render(<MemoryRouter><MapPage /></MemoryRouter>);
    fireEvent.click(screen.getByRole("tab", { name: "Capas" }));
    const panel = screen.getByRole("tabpanel", { name: "Capas" });
    const basemap = within(panel).getByRole("combobox", { name: "Estilo de fondo" });
    expect(basemap).toHaveValue("none");
    expect(within(basemap).getAllByRole("option").map((option) => option.textContent)).toEqual(["Sin mapa base", "Claro · operación", "Oscuro · Modo feria"]);
    expect(view.props.basemap).toBe("none");
    await screen.findByRole("checkbox", { name: "Lotes" });
    within(panel).getAllByRole("checkbox").forEach((cb) => expect(cb).not.toBeChecked());
    expect(screen.queryByRole("button", { name: "Select feature 12" })).not.toBeInTheDocument();
    expect(screen.getByLabelText("Mapa 2D interactivo")).toBeInTheDocument();
  });

  it("switches the base map to the dark fair style without recreating the map", async () => {
    render(<MemoryRouter><MapPage /></MemoryRouter>);
    fireEvent.click(screen.getByRole("tab", { name: "Capas" }));
    fireEvent.change(screen.getByRole("combobox", { name: "Estilo de fondo" }), { target: { value: "dark" } });
    expect(view.props.basemap).toBe("dark");
    fireEvent.change(screen.getByRole("combobox", { name: "Estilo de fondo" }), { target: { value: "bright" } });
    expect(view.props.basemap).toBe("bright");
    expect(view.instances).toBe(1);
  });

  it("locates a Photon address on the map", async () => {
    render(<MemoryRouter><MapPage /></MemoryRouter>);
    fireEvent.click(screen.getByRole("button", { name: "Elegir dirección de prueba" }));
    expect(view.showAddress).toHaveBeenCalledWith({ id: "W1", label: "Calle Junín, Santa Cruz de la Sierra", lat: -17.78, lon: -63.18 });
  });

  it("sends each fixed-code page to the map as it arrives and preserves the selection", async () => {
    mocks.getLayers.mockResolvedValue([fixedLayer]);
    pendingFixedRequests();
    render(<MemoryRouter><MapPage /></MemoryRouter>);
    fireEvent.click(await screen.findByRole("button", { name: "Activar capa ahora" }));
    await waitFor(() => expect(mocks.requests.length).toBeGreaterThan(0));
    fireEvent.change(screen.getByLabelText("Nombre o Código Fijo"), { target: { value: "Ana" } });
    await waitFor(() => expect(mocks.requests.length).toBeGreaterThan(1), { timeout: 1500 });
    const request = mocks.requests.at(-1)!;
    expect(request.options).toMatchObject({ pageSize: 5000, minimal: true });
    await act(async () => { await request.options.onPage({ features: [fixed(41)] }, 1); });
    expect(mapFeatureIds()).toEqual([41]);
    fireEvent.click(await screen.findByRole("button", { name: /Ubicar Ana, código 41/ }));
    expect(await screen.findByLabelText("Atributos del elemento seleccionado")).toBeInTheDocument();
    await act(async () => { await request.options.onPage({ features: [fixed(42)] }, 2); });
    expect(mapFeatureIds()).toEqual([41, 42]);
    expect(screen.getByText("2 códigos recibidos")).toBeInTheDocument();
    expect(screen.getByLabelText("Atributos del elemento seleccionado")).toBeInTheDocument();
    expect(view.props.selected.feature.id).toBe(41);
  });

  it("aborts stale filter requests and never shows their pages", async () => {
    mocks.getLayers.mockResolvedValue([fixedLayer]);
    pendingFixedRequests();
    render(<MemoryRouter><MapPage /></MemoryRouter>);
    fireEvent.click(await screen.findByRole("button", { name: "Activar capa ahora" }));
    await waitFor(() => expect(mocks.requests.length).toBeGreaterThan(0));
    const oldRequest = mocks.requests.at(-1)!;
    fireEvent.change(screen.getByLabelText("Estado"), { target: { value: "1" } });
    await waitFor(() => expect(mocks.requests.length).toBeGreaterThan(1));
    expect(oldRequest.signal.aborted).toBe(true);
    await act(async () => { await oldRequest.options.onPage({ features: [{ id: 90, geometry: null, properties: {} }] }, 1); });
    expect(mapFeatureIds()).toEqual([]);
    mocks.requests.at(-1)!.reject(new Error("stopped"));
  });

  it("retains partial page results on failure and retry starts with an empty layer", async () => {
    mocks.getLayers.mockResolvedValue([fixedLayer]);
    pendingFixedRequests();
    render(<MemoryRouter><MapPage /></MemoryRouter>);
    fireEvent.click(await screen.findByRole("button", { name: "Activar capa ahora" }));
    await waitFor(() => expect(mocks.requests.length).toBeGreaterThan(0));
    fireEvent.change(screen.getByLabelText("Nombre o Código Fijo"), { target: { value: "Ana" } });
    await waitFor(() => expect(mocks.requests.length).toBeGreaterThan(1), { timeout: 1500 });
    const request = mocks.requests.at(-1)!;
    await act(async () => { await request.options.onPage({ features: [{ id: 51, geometry: null, properties: { Nombre: "Ana" } }] }, 1); });
    await act(async () => { request.reject(new Error("network interrupted")); });
    expect(await screen.findByText(/Resultados incompletos: network interrupted/)).toBeInTheDocument();
    expect(screen.getByText("1 códigos recibidos · mapa parcial")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /Ubicar Ana, código 51/ })).toBeInTheDocument();
    expect(mapFeatureIds()).toEqual([51]);
    fireEvent.click(screen.getByRole("button", { name: "Reintentar" }));
    await waitFor(() => expect(mocks.requests.length).toBeGreaterThan(2));
    expect(mapFeatureIds()).toEqual([]);
    expect(screen.queryByText(/1 códigos recibidos/)).not.toBeInTheDocument();
    mocks.requests.at(-1)!.reject(new Error("stop test"));
  });

  it("keeps view, rotation and pitch controls inside Layers, not in the heading", async () => {
    render(<MemoryRouter><MapPage /></MemoryRouter>);
    expect(screen.queryByRole("group", { name: "Modo de vista 2D o 3D" })).not.toBeInTheDocument();
    fireEvent.click(screen.getByRole("tab", { name: "Capas" }));
    const panel = screen.getByRole("tabpanel", { name: "Capas" });
    expect(within(panel).getByRole("group", { name: "Modo de vista 2D o 3D" })).toBeInTheDocument();
    fireEvent.click(within(panel).getByRole("button", { name: /Vista 3D/ }));
    expect(within(panel).queryByRole("spinbutton")).not.toBeInTheDocument();

    const rotationSlider = within(panel).getByRole("slider", { name: "Rotación de orientación en vista 3D" });
    expect(rotationSlider).toHaveAttribute("step", "0.1");
    fireEvent.change(rotationSlider, { target: { value: "12.3" } });
    expect(view.props.bearing).toBe(12.3);
    fireEvent.click(within(panel).getByRole("button", { name: "Orientar al norte" }));
    expect(view.props.bearing).toBe(0);

    const pitchSlider = within(panel).getByRole("slider", { name: "Inclinación de perspectiva en vista 3D" });
    expect(pitchSlider).toHaveAttribute("min", "35");
    expect(pitchSlider).toHaveAttribute("max", "65");
    fireEvent.change(pitchSlider, { target: { value: "45" } });
    expect(view.props.pitch).toBe(45);
    fireEvent.click(within(panel).getByRole("button", { name: "Restablecer (60°)" }));
    expect(view.props.pitch).toBe(60);

    fireEvent.click(within(panel).getByRole("button", { name: /Vista 2D/ }));
    expect(within(panel).queryByRole("slider")).not.toBeInTheDocument();
  });

  it("switches between flat 2D and pitched 3D on the same MapLibre map, keeping loaded layers", async () => {
    render(<MemoryRouter><MapPage /></MemoryRouter>);
    fireEvent.click(screen.getByRole("tab", { name: "Capas" }));
    fireEvent.click(await screen.findByRole("checkbox", { name: "Lotes" }));
    await screen.findByRole("button", { name: "Select feature 12" });
    expect(view.props.flat).toBe(true);
    fireEvent.click(screen.getByRole("button", { name: /Vista 3D/ }));
    expect(await screen.findByLabelText("Mapa 3D interactivo")).toBeInTheDocument();
    expect(view.props.flat).toBe(false);
    expect(view.props.layers[0].id).toBe("Lotes");
    expect(view.props.data.Lotes.features[0].id).toBe(12);
    fireEvent.click(screen.getByRole("button", { name: "Volver a vista 2D" }));
    expect(await screen.findByLabelText("Mapa 2D interactivo")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Select feature 12" })).toBeInTheDocument();
    expect(mocks.getLayerFeatures).toHaveBeenCalledTimes(1);
    expect(view.instances).toBe(1);
  });

  it("exports the WebGL capture in 2D and reports a failed capture", async () => {
    view.capture.mockRejectedValueOnce(new Error("tiles"));
    render(<MemoryRouter><MapPage /></MemoryRouter>);
    fireEvent.click(screen.getByRole("button", { name: "Exportar vista actual como PNG" }));
    expect(await screen.findByRole("alert")).toHaveTextContent("No se pudo exportar el mapa.");
    expect(view.capture).toHaveBeenCalledOnce();
  });

  it("hydrates full details on feature selection", async () => {
    render(<MemoryRouter><MapPage /></MemoryRouter>);
    fireEvent.click(screen.getByRole("tab", { name: "Capas" }));
    fireEvent.click(await screen.findByRole("checkbox", { name: "Lotes" }));
    fireEvent.click(await screen.findByRole("button", { name: "Select feature 12" }));
    await waitFor(() => expect(mocks.getLayerDetail).toHaveBeenCalledWith("Lotes", 12, expect.any(AbortSignal)));
    expect(await screen.findByText("Full detail")).toBeInTheDocument();
  });

  it("ignores stale detail responses after selecting another feature", async () => {
    let resolveA!: (value: typeof collection.features[number]) => void;
    mocks.getLayerFeatures.mockResolvedValue({ ...collection, features: [...collection.features, { ...collection.features[0], id: 13 }] });
    mocks.getLayerDetail.mockImplementation((_layer: string, id: number) => id === 12 ? new Promise((resolve) => { resolveA = resolve; }) : Promise.resolve({ ...collection.features[0], id: 13, properties: { Descripcion: "B details" } }));
    render(<MemoryRouter><MapPage /></MemoryRouter>);
    fireEvent.click(screen.getByRole("tab", { name: "Capas" }));
    fireEvent.click(await screen.findByRole("checkbox", { name: "Lotes" }));
    fireEvent.click(await screen.findByRole("button", { name: "Select feature 12" }));
    fireEvent.click(screen.getByRole("button", { name: "Select feature 13" }));
    expect(await screen.findByText("B details")).toBeInTheDocument();
    resolveA({ ...collection.features[0], properties: { Descripcion: "Stale A" } });
    await waitFor(() => expect(screen.queryByText("Stale A")).not.toBeInTheDocument());
  });

  it("allows retry after detail failure", async () => {
    mocks.getLayerDetail.mockRejectedValueOnce(new Error("Temporary failure")).mockResolvedValueOnce({ ...collection.features[0], properties: { Descripcion: "Retried detail" } });
    render(<MemoryRouter><MapPage /></MemoryRouter>);
    fireEvent.click(screen.getByRole("tab", { name: "Capas" }));
    fireEvent.click(await screen.findByRole("checkbox", { name: "Lotes" }));
    fireEvent.click(await screen.findByRole("button", { name: "Select feature 12" }));
    fireEvent.click(await screen.findByRole("button", { name: "Reintentar" }));
    expect(await screen.findByText("Retried detail")).toBeInTheDocument();
    expect(mocks.getLayerDetail).toHaveBeenCalledTimes(2);
  });

  it("aborts detail requests when the selection closes and when the page unmounts", async () => {
    mocks.getLayerDetail.mockReturnValue(new Promise(() => {}));
    const page = render(<MemoryRouter><MapPage /></MemoryRouter>);
    fireEvent.click(screen.getByRole("tab", { name: "Capas" }));
    fireEvent.click(await screen.findByRole("checkbox", { name: "Lotes" }));
    fireEvent.click(await screen.findByRole("button", { name: "Select feature 12" }));
    await waitFor(() => expect(mocks.getLayerDetail).toHaveBeenCalled());
    const closeSignal = mocks.getLayerDetail.mock.calls.at(-1)?.[2] as AbortSignal;
    fireEvent.click(screen.getByRole("button", { name: "Cerrar detalle del elemento" }));
    expect(closeSignal.aborted).toBe(true);
    fireEvent.click(await screen.findByRole("button", { name: "Select feature 12" }));
    const unmountSignal = mocks.getLayerDetail.mock.calls.at(-1)?.[2] as AbortSignal;
    page.unmount();
    expect(unmountSignal.aborted).toBe(true);
  });
});
