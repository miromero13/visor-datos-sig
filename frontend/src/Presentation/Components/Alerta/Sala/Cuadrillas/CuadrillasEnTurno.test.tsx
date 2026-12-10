import { fireEvent, render, screen, within } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import { CuadrillasEnTurno } from "./CuadrillasEnTurno";
import type { CuadrillaEnTurnoAhora } from "@/Presentation/Hooks/useCuadrillasEnTurno";
import type { OrdenEquipo } from "@/Application/Services/alertaCuadrillas";

/** «Cuadrillas en turno» of the Sala (design 01 `.crews`, S30 C7, D3; T58). Times are America/La_Paz. Fixtures are test data only. */

const crew = (idCuenta: string, nombre: string | null, extra: Partial<CuadrillaEnTurnoAhora> = {}): CuadrillaEnTurnoAhora => ({
  idCuenta, nombre, lat: -17.78, lon: -63.18, ultimaPosicionEn: "2026-12-10T20:31:00Z", ejecucionesEnCola: 0, estado: "EnTurno", estadoAhora: "EnTurno",
  ordenesAbiertas: 0, idOrdenEnCurso: null, ...extra,
});
const orden = (id: string, estado: string, idCuenta: string, codigo: string): OrdenEquipo => ({
  id, tipo: "Correctiva", estado, prioridad: "Alta", indicaciones: null, fechaAsignacion: "2026-12-10T19:00:00Z", fechaCierre: null, ultimoResultado: null,
  incidente: { id: `i-${id}`, codigoSeguimiento: codigo, idTipo: 2, tipo: "Sumidero tapado", categoria: null, estado: "Validado", lat: 0, lon: 0, descripcion: null, tieneFoto: false, fotoUrl: null, vigenteHasta: null },
  cuadrilla: { id: idCuenta, nombre: null },
});

const montar = (props: Partial<Parameters<typeof CuadrillasEnTurno>[0]> = {}) => {
  const handlers = { onVerCuadrilla: vi.fn(), onAbrirOrden: vi.fn(), onVerOrdenes: vi.fn() };
  render(<CuadrillasEnTurno cuadrillas={[]} error="" ordenes={[]} {...handlers} {...props} />);
  return handlers;
};

describe("CuadrillasEnTurno", () => {
  it("lists the real crews with their state; offline ones with the last position and the queued executions", () => {
    const handlers = montar({
      cuadrillas: [
        crew("a", "Cuadrilla Norte", { estado: "EnRuta", estadoAhora: "EnRuta", ordenesAbiertas: 2 }),
        crew("b", "Cuadrilla Sur", { ordenesAbiertas: 0 }),
        crew("c", null, { estadoAhora: "SinConexion", ultimaPosicionEn: "2026-12-10T20:31:00Z", ejecucionesEnCola: 2 }),
      ],
      ordenes: [orden("o1", "Observada", "a", "AC-SUMI1-00001"), orden("o2", "Asignada", "a", "AC-SUMI2-00002"), orden("o3", "Asignada", "zz", "AC-OTRA-00003")],
    });
    const seccion = screen.getByRole("region", { name: "Cuadrillas en turno" });
    const norte = within(seccion).getByRole("button", { name: /Cuadrilla Norte/ });
    expect(norte).toHaveTextContent("CNCuadrilla NorteEn ruta2 órdenes abiertas · posición de las 16:31");
    expect(within(seccion).getByRole("button", { name: /Cuadrilla Sur/ })).toHaveTextContent("En turnoSin órdenes abiertas · posición de las 16:31");
    const sin = within(seccion).getByRole("button", { name: /Cuadrilla sin nombre/ });
    expect(sin).toHaveTextContent("Sin conexión");
    expect(sin).toHaveTextContent("última posición 16:31 · 2 ejecuciones en cola");
    expect(sin).toHaveAttribute("data-estado", "SinConexion");
    fireEvent.click(norte);
    expect(handlers.onVerCuadrilla).toHaveBeenCalledWith(expect.objectContaining({ idCuenta: "a" }));
    const ordenes = within(seccion).getByRole("list", { name: "Órdenes abiertas de Cuadrilla Norte" });
    fireEvent.click(within(ordenes).getByRole("button", { name: "Orden AC-SUMI1-00001 · Observada" }));
    expect(handlers.onAbrirOrden).toHaveBeenCalledWith("o1");
    fireEvent.click(within(seccion).getByRole("button", { name: "Ver todas las órdenes · 1 observada" }));
    expect(handlers.onVerOrdenes).toHaveBeenCalledTimes(1);
  });

  it("says honestly when no crew shares its position, while loading and on error", () => {
    const { rerender } = render(<CuadrillasEnTurno cuadrillas={[]} error="" ordenes={null} onVerCuadrilla={vi.fn()} onAbrirOrden={vi.fn()} onVerOrdenes={vi.fn()} />);
    expect(screen.getByText("Ninguna cuadrilla está compartiendo su ubicación ahora.")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Ver todas las órdenes" })).toBeInTheDocument();
    rerender(<CuadrillasEnTurno cuadrillas={null} error="" ordenes={null} onVerCuadrilla={vi.fn()} onAbrirOrden={vi.fn()} onVerOrdenes={vi.fn()} />);
    expect(screen.getByText("Cargando cuadrillas…")).toBeInTheDocument();
    rerender(<CuadrillasEnTurno cuadrillas={null} error="La base de datos no responde." ordenes={null} onVerCuadrilla={vi.fn()} onAbrirOrden={vi.fn()} onVerOrdenes={vi.fn()} />);
    expect(screen.getByRole("alert")).toHaveTextContent("La base de datos no responde.");
  });

  it("shows the administrator crew code (D10) instead of initials when present", () => {
    montar({
      cuadrillas: [
        crew("a", "Cuadrilla Norte", { codigo: "C-02", estado: "EnRuta", estadoAhora: "EnRuta" }),
        crew("b", "Cuadrilla Sur", { codigo: null }),
      ],
    });
    const seccion = screen.getByRole("region", { name: "Cuadrillas en turno" });
    expect(within(seccion).getByRole("button", { name: /Cuadrilla Norte/ })).toHaveTextContent("C-02Cuadrilla Norte");
    expect(within(seccion).getByRole("button", { name: /Cuadrilla Sur/ })).toHaveTextContent("CSCuadrilla Sur");
  });
});
