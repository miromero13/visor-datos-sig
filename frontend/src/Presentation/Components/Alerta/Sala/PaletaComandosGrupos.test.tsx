import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { afterEach, beforeAll, beforeEach, describe, expect, it, vi } from "vitest";
import { PaletaComandos, partesResaltadas } from "./PaletaComandos";
import type { IncidenteEquipo } from "@/Application/Services/alertaEquipo";

/** Palette groups of the artboard (T54, S29 phase 1 item 13; design 01 `buildItems`). Fixtures are test data only. */

beforeAll(() => {
  const proto = HTMLDialogElement.prototype as unknown as Record<string, unknown>;
  proto.showModal = function (this: HTMLDialogElement) { this.setAttribute("open", ""); };
  proto.close = function (this: HTMLDialogElement) { if (!this.hasAttribute("open")) return; this.removeAttribute("open"); this.dispatchEvent(new Event("close")); };
});

const fetchMock = vi.fn();
beforeEach(() => { fetchMock.mockReset(); fetchMock.mockResolvedValue(new Response(JSON.stringify({ features: [] }), { status: 200 })); vi.stubGlobal("fetch", fetchMock); vi.stubEnv("VITE_MAP_SERVER_URL", "https://maps.devhooh.com"); });
afterEach(() => { vi.unstubAllGlobals(); vi.unstubAllEnvs(); });

const incidente = (id: string, codigo: string, tipo: string, estado: string): IncidenteEquipo => ({
  id, codigoSeguimiento: codigo, idTipo: 1, tipo, categoria: "AguaDrenaje", restriccionRuteo: null, estado, lat: -17.78, lon: -63.18, descripcion: null,
  origen: "App", tieneFoto: false, fotoUrl: null, fechaReporte: "2026-12-10T10:00:00Z", fechaValidacion: null, vigenteHasta: null, derivadoA: null,
  fechaDerivacion: null, ultimaEvidenciaEn: null, idIncidenteFusion: null, fechaCierre: null,
});
const linea: GeoJSON.LineString = { type: "LineString", coordinates: [[-63.18, -17.78], [-63.17, -17.77]] };

const montar = (extra: Partial<Parameters<typeof PaletaComandos>[0]> = {}) => {
  const cb = {
    onCerrar: vi.fn(), onAbrirIncidente: vi.fn(), onAbrirOrden: vi.fn(), onIrA: vi.fn(),
    onVerRestriccion: vi.fn(), onVerCalle: vi.fn(), onVerCuadrilla: vi.fn(), onAlternarCapa: vi.fn(),
  };
  const buscarCalles = vi.fn(async () => [{ idTramo: 41, nombre: "Avenida Cañoto", clase: "primary", longitudM: 120, distanciaM: 350, geometria: linea }]);
  render(<PaletaComandos abierta ordenes={[]}
    acciones={[{ id: "validar", etiqueta: "Validar reporte actual", atajo: "V", ejecutar: vi.fn() }]}
    incidentes={[incidente("i1", "AC-0012", "Calle anegada", "Pendiente"), incidente("i2", "AC-0013", "Canal desbordado", "Validado")]}
    restricciones={[{ idTramo: 7, tipo: "Bloqueo", factor: null, hasta: "2026-12-10T22:30:00Z", geometria: linea, nombre: "Calle Junín" }, { idTramo: 8, tipo: "Penalizacion", factor: 3000, hasta: null }]}
    servicios={[{ id: "h1", nombre: "Hospital Japonés", tipo: "Hospital", lat: -17.77, lon: -63.17 }]}
    cuadrillas={[{ idCuenta: "c1", nombre: "Cuadrilla Norte", estado: "EnRuta", lat: -17.7, lon: -63.1 }, { idCuenta: "c2", nombre: null, estado: "SinConexion" }]}
    capas={[{ id: "susceptibilidad", etiqueta: "Índice de susceptibilidad por tramo", visible: false }, { id: "reportes", etiqueta: "Reportes ciudadanos", visible: true }]}
    buscarCalles={buscarCalles}
    {...cb} {...extra} />);
  return { ...cb, buscarCalles };
};
const buscar = (texto: string) => fireEvent.change(screen.getByRole("combobox", { name: "Buscar o ejecutar" }), { target: { value: texto } });
const grupos = () => screen.queryAllByRole("group").map((g) => g.getAttribute("aria-label"));
const opciones = (grupo: string) => within(screen.getByRole("group", { name: grupo })).getAllByRole("option").map((o) => o.textContent);

describe("partesResaltadas", () => {
  it("marks every token occurrence, ignoring accents and case, on the original text", () => {
    expect(partesResaltadas("Avenida Cañoto", ["canoto"])).toEqual([{ texto: "Avenida ", marca: false }, { texto: "Cañoto", marca: true }]);
    expect(partesResaltadas("Índice de susceptibilidad", ["indice", "sus"])).toEqual([
      { texto: "Índice", marca: true }, { texto: " de ", marca: false }, { texto: "sus", marca: true }, { texto: "ceptibilidad", marca: false },
    ]);
    expect(partesResaltadas("Junín", [])).toEqual([{ texto: "Junín", marca: false }]);
  });
});

describe("PaletaComandos groups", () => {
  it("without a query lists actions, pending reports, current restrictions, crews and layers", () => {
    montar();
    expect(grupos()).toEqual(["Acciones", "Reportes pendientes", "Restricciones vigentes", "Cuadrillas", "Capas"]);
    expect(opciones("Reportes pendientes")).toEqual(["AC-0012 · Calle anegadaPendiente"]);
    expect(opciones("Restricciones vigentes")).toEqual(["Calle Junín · Bloqueohasta las 18:30", "Tramo 8 · Penalización ×3sin fin"]);
    expect(opciones("Cuadrillas")).toEqual(["Cuadrilla Norteen ruta", "Cuadrilla sin nombresin conexión"]);
    expect(opciones("Capas")).toEqual(["Mostrar capa: Índice de susceptibilidad por tramo", "Ocultar capa: Reportes ciudadanos"]);
  });

  it("searches every group without accents and highlights the matches with <mark>", async () => {
    montar();
    buscar("junin");
    expect(grupos()).toEqual(["Restricciones vigentes"]);
    expect(screen.getByRole("option", { name: /Calle Junín/ }).querySelector("mark")?.textContent).toBe("Junín");
    buscar("hospital");
    expect(grupos()).toEqual(["Servicios"]);
    buscar("ac-0013");
    expect(grupos()).toEqual(["Otros reportes"]);
    expect(opciones("Otros reportes")).toEqual(["AC-0013 · Canal desbordadoValidado"]);
  });

  it("finds streets through the segment search (C2) from 2 characters, after a pause", async () => {
    const { buscarCalles, onVerCalle, onCerrar } = montar();
    buscar("c");
    await new Promise((r) => setTimeout(r, 350));
    expect(buscarCalles).not.toHaveBeenCalled();
    buscar("canoto");
    await waitFor(() => expect(screen.getByRole("group", { name: "Calles" })).toBeTruthy());
    expect(buscarCalles).toHaveBeenCalledTimes(1);
    expect((buscarCalles.mock.calls[0] as unknown[])[0]).toBe("canoto");
    expect(opciones("Calles")).toEqual(["Avenida CañotoAvenida principal · a 350 m"]);
    fireEvent.click(screen.getByRole("option", { name: /Avenida Cañoto/ }));
    expect(onVerCalle).toHaveBeenCalledWith(expect.objectContaining({ idTramo: 41, nombre: "Avenida Cañoto" }));
    expect(onCerrar).toHaveBeenCalled();
  });

  it("names Photon results «Barrios»", async () => {
    fetchMock.mockResolvedValue(new Response(JSON.stringify({ features: [{ type: "Feature", properties: { osm_type: "N", osm_id: 3, name: "Equipetrol", city: "Santa Cruz de la Sierra" }, geometry: { type: "Point", coordinates: [-63.19, -17.76] } }] }), { status: 200 }));
    montar({ buscarCalles: undefined });
    buscar("equipe");
    await waitFor(() => expect(screen.getByRole("group", { name: "Barrios" })).toBeTruthy());
    expect(opciones("Barrios")[0]).toContain("Equipetrol");
  });

  it("runs the item of each group", () => {
    const cb = montar();
    fireEvent.click(screen.getByRole("option", { name: /Calle Junín/ }));
    expect(cb.onVerRestriccion).toHaveBeenCalledWith(expect.objectContaining({ idTramo: 7 }));
    fireEvent.click(screen.getByRole("option", { name: /Cuadrilla Norte/ }));
    expect(cb.onVerCuadrilla).toHaveBeenCalledWith(expect.objectContaining({ idCuenta: "c1" }));
    fireEvent.click(screen.getByRole("option", { name: /Mostrar capa: Índice/ }));
    expect(cb.onAlternarCapa).toHaveBeenCalledWith("susceptibilidad");
    buscar("hospital");
    fireEvent.click(screen.getByRole("option", { name: /Hospital Japonés/ }));
    expect(cb.onIrA).toHaveBeenCalledWith({ lat: -17.77, lon: -63.17, etiqueta: "Hospital Japonés" });
    expect(cb.onCerrar).toHaveBeenCalledTimes(4);
  });

  it("moves through groups with the arrows and runs with Enter", () => {
    const cb = montar();
    const input = screen.getByRole("combobox");
    fireEvent.keyDown(input, { key: "ArrowDown" });
    fireEvent.keyDown(input, { key: "ArrowDown" });
    fireEvent.keyDown(input, { key: "Enter" });
    expect(cb.onVerRestriccion).toHaveBeenCalledWith(expect.objectContaining({ idTramo: 7 }));
  });

  it("says «Sin resultados» with nothing found", async () => {
    montar({ buscarCalles: vi.fn(async () => []) });
    buscar("zzzz");
    expect(await screen.findByText(/Sin resultados para «zzzz»/)).toBeTruthy();
    expect(screen.getByText("0 resultados")).toBeTruthy();
  });
});
