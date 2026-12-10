import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { beforeAll, beforeEach, describe, expect, it, vi } from "vitest";
import { OrdenesPreventivasModal } from "./OrdenesPreventivasModal";

/** «Órdenes preventivas antes de la lluvia» modal (T54, S29 phase 1 item 12, D3; design 01 `#prev-dlg`). Fixtures are test data only. */

beforeAll(() => {
  const proto = HTMLDialogElement.prototype as unknown as Record<string, unknown>;
  proto.showModal = function (this: HTMLDialogElement) { this.setAttribute("open", ""); };
  proto.close = function (this: HTMLDialogElement) { if (!this.hasAttribute("open")) return; this.removeAttribute("open"); this.dispatchEvent(new Event("close")); };
});

const json = (status: number, body: unknown) => new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });
const alerta = { nivel: "Naranja", alertaActiva: true, aplicaA: "AguaDrenaje", mensaje: "", lluviaObservadaMm: null, precipitacionMm: null, precipitacionMaxHorariaMm: null, umbralMm: 30, fuenteUmbral: "SENAMHI", fuente: "Open-Meteo", fechaPronostico: null, vigenteDesde: null, vigenteHasta: null, desactualizado: false, atribucion: "" };
const elemento = (id: string, nombre: string, prioridad: string) => ({ origen: "RedDrenaje", idElemento: id, tipo: "canal", nombre, lat: -17.78, lon: -63.18, idTramoCercano: 70, susceptibilidadIndice: 0.81, susceptibilidadClase: "Alta", distanciaM: 42.4, prioridadSugerida: prioridad });
const prioridades = { alertaActiva: true, mensaje: "Alerta activa.", alerta, items: [elemento("17", "Canal Isuto", "Alta"), elemento("18", "Canal Guapilo", "Media")] };
const cuadrillas = [{ idCuenta: "c-ana", nombre: "Cuadrilla Norte", ordenesAbiertas: 2 }, { idCuenta: "c-beto", nombre: "Cuadrilla Sur", ordenesAbiertas: 0 }];

let ordenes: Array<() => Response>;
let datosPrioridades: unknown;
const fetchMock = vi.fn(async (input: string, init?: RequestInit) => {
  const url = String(input);
  if (url === "/api/clima/alerta/prioridades") return json(200, { data: datosPrioridades });
  if (url === "/api/cuadrillas/cuentas") return json(200, { data: { items: cuadrillas } });
  if (url === "/api/clima/alerta/ordenes-preventivas" && init?.method === "POST") return (ordenes.shift() ?? (() => json(201, { data: { id: "o" } })))();
  return json(404, {});
});
const enviados = () => fetchMock.mock.calls.filter(([u]) => String(u) === "/api/clima/alerta/ordenes-preventivas").map(([, init]) => JSON.parse(String(init?.body)));

beforeEach(() => { fetchMock.mockClear(); ordenes = []; datosPrioridades = prioridades; vi.stubGlobal("fetch", fetchMock); });

const montar = () => {
  const onCerrar = vi.fn();
  const onEnviadas = vi.fn();
  render(<OrdenesPreventivasModal abierto onCerrar={onCerrar} onEnviadas={onEnviadas} />);
  return { onCerrar, onEnviadas };
};

describe("OrdenesPreventivasModal", () => {
  it("lists the prioritized drainage with a crew picker each, defaulting to the least busy crew", async () => {
    montar();
    const dialogo = screen.getByRole("dialog", { name: "Órdenes preventivas antes de la lluvia" });
    expect(await within(dialogo).findByRole("checkbox", { name: /Canal Isuto/ })).not.toBeChecked();
    expect(within(dialogo).getByText("canal · índice 0,81 (alta) · a 42 m del tramo 70 · prioridad alta")).toBeInTheDocument();
    const selector = within(dialogo).getByRole("combobox", { name: "Cuadrilla para Canal Isuto" }) as HTMLSelectElement;
    expect(selector.value).toBe("c-beto");
    expect(within(dialogo).getByRole("button", { name: "Elegí al menos una" })).toBeDisabled();
  });

  it("sends one preventive order per checked row with its crew, then reports and closes", async () => {
    const { onEnviadas, onCerrar } = montar();
    fireEvent.click(await screen.findByRole("checkbox", { name: /Canal Isuto/ }));
    fireEvent.click(screen.getByRole("checkbox", { name: /Canal Guapilo/ }));
    fireEvent.change(screen.getByRole("combobox", { name: "Cuadrilla para Canal Guapilo" }), { target: { value: "c-ana" } });
    fireEvent.click(screen.getByRole("button", { name: "Enviar 2 órdenes" }));
    await waitFor(() => expect(onEnviadas).toHaveBeenCalledWith("2 órdenes preventivas enviadas a las cuadrillas."));
    expect(enviados()).toEqual([
      { idCuenta: "c-beto", prioridad: "Alta", idElemento: "17", tipoElemento: "canal", nombreElemento: "Canal Isuto" },
      { idCuenta: "c-ana", prioridad: "Media", idElemento: "18", tipoElemento: "canal", nombreElemento: "Canal Guapilo" },
    ]);
    expect(onCerrar).toHaveBeenCalled();
  });

  it("says no order was created when the first one fails, keeping the selection", async () => {
    ordenes = [() => json(409, { detail: "No hay una alerta de lluvia activa para crear órdenes preventivas." })];
    const { onEnviadas } = montar();
    fireEvent.click(await screen.findByRole("checkbox", { name: /Canal Isuto/ }));
    fireEvent.click(screen.getByRole("button", { name: "Enviar 1 orden" }));
    const error = await screen.findByRole("alert");
    expect(error).toHaveTextContent("No se enviaron las órdenes. Ninguna orden se creó; reintentar es seguro.");
    expect(error).toHaveTextContent("No hay una alerta de lluvia activa para crear órdenes preventivas.");
    expect(screen.getByRole("checkbox", { name: /Canal Isuto/ })).toBeChecked();
    expect(onEnviadas).not.toHaveBeenCalled();
  });

  it("says how many were created when a later one fails and leaves only the pending rows", async () => {
    ordenes = [() => json(201, { data: { id: "o1" } }), () => json(500, { detail: "Error interno." })];
    const { onEnviadas } = montar();
    fireEvent.click(await screen.findByRole("checkbox", { name: /Canal Isuto/ }));
    fireEvent.click(screen.getByRole("checkbox", { name: /Canal Guapilo/ }));
    fireEvent.click(screen.getByRole("button", { name: "Enviar 2 órdenes" }));
    expect(await screen.findByRole("alert")).toHaveTextContent("Se creó 1 de 2 órdenes. La siguiente falló: Error interno. Reintentá con las que quedan.");
    expect(screen.queryByRole("checkbox", { name: /Canal Isuto/ })).toBeNull();
    expect(screen.getByRole("checkbox", { name: /Canal Guapilo/ })).toBeChecked();
    expect(onEnviadas).toHaveBeenCalledWith("1 orden preventiva enviada a las cuadrillas.");
  });

  it("shows the API message without an active alert and nothing to send", async () => {
    datosPrioridades = { alertaActiva: false, mensaje: "No hay alerta de lluvia activa.", alerta, items: [] };
    montar();
    expect(await screen.findByText("No hay alerta de lluvia activa.")).toBeInTheDocument();
    expect(screen.queryByRole("checkbox")).toBeNull();
    expect(screen.getByRole("button", { name: "Elegí al menos una" })).toBeDisabled();
  });

  it("cancels", async () => {
    const { onCerrar } = montar();
    await screen.findByRole("checkbox", { name: /Canal Isuto/ });
    fireEvent.click(screen.getByRole("button", { name: "Cancelar" }));
    expect(onCerrar).toHaveBeenCalledTimes(1);
    expect(enviados()).toEqual([]);
  });

  it("excludes offline crews from the default proposal (P8) and never preselects when every crew is offline", async () => {
    const onCerrar = vi.fn();
    const onEnviadas = vi.fn();
    const { rerender } = render(<OrdenesPreventivasModal abierto onCerrar={onCerrar} onEnviadas={onEnviadas} idsSinConexion={["c-beto"]} />);
    const selector = (await screen.findByRole("combobox", { name: "Cuadrilla para Canal Isuto" })) as HTMLSelectElement;
    // c-beto has 0 orders but is offline, so c-ana (2 orders, online) is proposed by default.
    expect(selector.value).toBe("c-ana");
    expect(screen.getAllByRole("option", { name: /sin conexión/ }).length).toBeGreaterThan(0);

    rerender(<OrdenesPreventivasModal abierto onCerrar={onCerrar} onEnviadas={onEnviadas} idsSinConexion={["c-ana", "c-beto"]} />);
    expect(screen.getByText(/Las cuadrillas disponibles están sin conexión/)).toBeInTheDocument();
    expect(selector.value).toBe("");
  });
});
