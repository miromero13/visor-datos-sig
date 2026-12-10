import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { afterEach, beforeAll, beforeEach, describe, expect, it, vi } from "vitest";
import { PaletaComandos, type AccionPaleta } from "./PaletaComandos";
import type { IncidenteEquipo } from "@/Application/Services/alertaEquipo";
import type { OrdenEquipo } from "@/Application/Services/alertaCuadrillas";

/** Command palette of the Sala (T41c, S15). Fixtures are test data only; Photon is a mocked fetch. */

beforeAll(() => {
  const proto = HTMLDialogElement.prototype as unknown as Record<string, unknown>;
  proto.showModal = function (this: HTMLDialogElement) { this.setAttribute("open", ""); };
  proto.close = function (this: HTMLDialogElement) { if (!this.hasAttribute("open")) return; this.removeAttribute("open"); this.dispatchEvent(new Event("close")); };
});

const fetchMock = vi.fn();
const json = (body: unknown, status = 200) => Promise.resolve(new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } }));
beforeEach(() => { fetchMock.mockReset(); vi.stubGlobal("fetch", fetchMock); vi.stubEnv("VITE_MAP_SERVER_URL", "https://maps.devhooh.com"); });
afterEach(() => { vi.unstubAllGlobals(); vi.unstubAllEnvs(); });

const incidente = (id: string, codigo: string, tipo: string, categoria: string, descripcion: string | null): IncidenteEquipo => ({
  id, codigoSeguimiento: codigo, idTipo: 1, tipo, categoria, restriccionRuteo: null, estado: "Pendiente", lat: -17.78, lon: -63.18, descripcion,
  origen: "App", tieneFoto: false, fotoUrl: null, fechaReporte: "2026-12-09T10:00:00Z", fechaValidacion: null, vigenteHasta: null, derivadoA: null,
  fechaDerivacion: null, ultimaEvidenciaEn: null, idIncidenteFusion: null, fechaCierre: null,
});
const incidentes = [
  incidente("i1", "AC-0012", "Calle anegada", "Anegación", "Agua hasta el tobillo"),
  incidente("i2", "AC-0040", "Sumidero tapado", "Drenaje", null),
];
const ordenes: OrdenEquipo[] = [{
  id: "o1", tipo: "Correctiva", estado: "Asignada", prioridad: "Alta", indicaciones: null, fechaAsignacion: "2026-12-09T10:00:00Z", fechaCierre: null, ultimoResultado: null,
  incidente: { id: "i2", codigoSeguimiento: "AC-0040", idTipo: 2, tipo: "Sumidero tapado", categoria: "Drenaje", estado: "Derivado", lat: -17.7, lon: -63.1, descripcion: null, tieneFoto: false, fotoUrl: null, vigenteHasta: null },
  cuadrilla: { id: "c1", nombre: "Cuadrilla Norte" },
}];

function montar(props: Partial<Parameters<typeof PaletaComandos>[0]> = {}) {
  const acciones: AccionPaleta[] = [
    { id: "capas", etiqueta: "Mostrar u ocultar capas", atajo: "L", ejecutar: vi.fn() },
    { id: "ayuda", etiqueta: "Ver atajos de teclado", atajo: "?", ejecutar: vi.fn() },
  ];
  const cb = { onCerrar: vi.fn(), onAbrirIncidente: vi.fn(), onAbrirOrden: vi.fn(), onIrA: vi.fn() };
  const orden: string[] = [];
  Object.entries(cb).forEach(([k, f]) => f.mockImplementation(() => orden.push(k)));
  acciones.forEach((a) => (a.ejecutar as ReturnType<typeof vi.fn>).mockImplementation(() => orden.push(a.id)));
  const utils = render(<PaletaComandos abierta incidentes={incidentes} ordenes={ordenes} acciones={acciones} {...cb} {...props} />);
  return { ...utils, ...cb, acciones, orden };
}
const buscar = (texto: string) => fireEvent.change(screen.getByRole("combobox", { name: "Buscar o ejecutar" }), { target: { value: texto } });
const grupos = () => screen.queryAllByRole("group").map((g) => g.getAttribute("aria-label"));
const opciones = (grupo: string) => within(screen.getByRole("group", { name: grupo })).getAllByRole("option").map((o) => o.textContent);

describe("PaletaComandos", () => {
  it("is closed until opened", () => {
    montar({ abierta: false });
    expect(screen.queryByRole("dialog")).toBeNull();
  });

  it("shows the actions and the pending reports with an empty query and focuses the combobox", () => {
    montar();
    const input = screen.getByRole("combobox", { name: "Buscar o ejecutar" });
    expect(document.activeElement).toBe(input);
    expect(grupos()).toEqual(["Acciones", "Reportes pendientes"]);
    expect(opciones("Acciones")).toEqual(["Mostrar u ocultar capasL", "Ver atajos de teclado?"]);
    expect(input.getAttribute("aria-activedescendant")).toBe(screen.getAllByRole("option")[0].id);
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("filters actions by label and incidents by code, type, category or description without accents", () => {
    montar();
    buscar("ac-0012");
    expect(grupos()).toEqual(["Reportes pendientes"]);
    expect(opciones("Reportes pendientes")[0]).toContain("AC-0012");
    buscar("anegacion");
    expect(grupos()).toEqual(["Reportes pendientes"]);
    buscar("TOBILLO");
    expect(opciones("Reportes pendientes")[0]).toContain("AC-0012");
    buscar("atajos");
    expect(grupos()).toEqual(["Acciones"]);
    expect(opciones("Acciones")).toEqual(["Ver atajos de teclado?"]);
  });

  it("finds orders by incident code and crew name", () => {
    montar();
    buscar("norte");
    expect(grupos()).toEqual(["Órdenes"]);
    expect(opciones("Órdenes")[0]).toContain("AC-0040");
    buscar("ac-0040");
    expect(grupos()).toEqual(["Reportes pendientes", "Órdenes"]);
  });

  it("shows no orders when they are not loaded", async () => {
    fetchMock.mockReturnValue(json({ features: [] }));
    montar({ ordenes: null });
    buscar("norte");
    expect(await screen.findByText(/Sin resultados para «norte»/)).toBeTruthy();
    expect(grupos()).toEqual([]);
  });

  it("moves with the arrows and runs the active result with Enter, then closes", () => {
    const { orden, onAbrirIncidente } = montar();
    buscar("ac-00");
    const input = screen.getByRole("combobox");
    const ids = screen.getAllByRole("option").map((o) => o.id);
    expect(ids).toHaveLength(3);
    fireEvent.keyDown(input, { key: "ArrowDown" });
    expect(input.getAttribute("aria-activedescendant")).toBe(ids[1]);
    expect(screen.getAllByRole("option")[1].getAttribute("aria-selected")).toBe("true");
    fireEvent.keyDown(input, { key: "ArrowDown" });
    fireEvent.keyDown(input, { key: "ArrowDown" });
    expect(input.getAttribute("aria-activedescendant")).toBe(ids[2]);
    fireEvent.keyDown(input, { key: "ArrowUp" });
    fireEvent.keyDown(input, { key: "Enter" });
    expect(onAbrirIncidente).toHaveBeenCalledWith("i2");
    expect(orden).toEqual(["onAbrirIncidente", "onCerrar"]);
  });

  it("runs an action or an order on click", () => {
    const { orden, onAbrirOrden } = montar();
    fireEvent.click(screen.getByRole("option", { name: /Ver atajos/ }));
    expect(orden).toEqual(["ayuda", "onCerrar"]);
    buscar("norte");
    fireEvent.click(screen.getByRole("option", { name: /AC-0040/ }));
    expect(onAbrirOrden).toHaveBeenCalledWith("o1");
  });

  it("closes with Escape", () => {
    const { onCerrar } = montar();
    fireEvent.keyDown(screen.getByRole("combobox"), { key: "Escape" });
    expect(onCerrar).toHaveBeenCalledTimes(1);
  });

  it("searches places on the map server's Photon after a pause, only from 3 characters", async () => {
    fetchMock.mockReturnValue(json({ features: [{ type: "Feature", properties: { osm_type: "W", osm_id: 9, name: "Avenida Banzer", city: "Santa Cruz de la Sierra" }, geometry: { type: "Point", coordinates: [-63.18, -17.75] } }] }));
    const { onIrA, orden } = montar();
    buscar("av");
    await new Promise((r) => setTimeout(r, 400));
    expect(fetchMock).not.toHaveBeenCalled();
    buscar("aven");
    expect(fetchMock).not.toHaveBeenCalled();
    await waitFor(() => expect(screen.getByRole("group", { name: "Barrios" })).toBeTruthy());
    expect(fetchMock).toHaveBeenCalledTimes(1);
    const url = new URL(fetchMock.mock.calls[0][0]);
    expect(url.origin + url.pathname).toBe("https://maps.devhooh.com/photon/api");
    expect(url.searchParams.get("q")).toBe("aven");
    fireEvent.click(screen.getByRole("option", { name: /Avenida Banzer/ }));
    expect(onIrA).toHaveBeenCalledWith({ lat: -17.75, lon: -63.18, etiqueta: "Avenida Banzer, Santa Cruz de la Sierra" });
    expect(orden).toEqual(["onIrA", "onCerrar"]);
  });

  it("aborts a stale place search when the query changes", async () => {
    let señal: AbortSignal | undefined;
    fetchMock.mockImplementationOnce((_url: string, init: RequestInit) => { señal = init.signal ?? undefined; return new Promise(() => {}); });
    fetchMock.mockReturnValue(json({ features: [] }));
    montar();
    buscar("aven");
    await waitFor(() => expect(fetchMock).toHaveBeenCalledTimes(1));
    buscar("avenida");
    expect(señal?.aborted).toBe(true);
    await waitFor(() => expect(fetchMock).toHaveBeenCalledTimes(2));
  });

  it("shows a message when places cannot be searched", async () => {
    fetchMock.mockReturnValue(json({}, 500));
    montar();
    buscar("junin");
    expect(await screen.findByText("No pudimos buscar lugares ahora.")).toBeTruthy();
  });
});
