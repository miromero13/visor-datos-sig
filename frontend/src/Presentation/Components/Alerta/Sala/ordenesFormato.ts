import { nombreCuadrilla, type CuadrillaDisponible } from "@/Application/Services/alertaCuadrillas";
import { COLOR_ORDEN_ABIERTA, COLOR_ORDEN_OBSERVADA } from "@/Infrastructure/Maps/alertaLayers";

/** Labels and colors of crew orders in the Sala (T23). */

export const COLOR_ESTADO_ORDEN: Record<string, string> = {
  Asignada: COLOR_ORDEN_ABIERTA,
  Observada: COLOR_ORDEN_OBSERVADA,
  Completada: "#8794a1",
  Cancelada: "#8794a1",
};

export function textoOrdenesAbiertas(n: number): string {
  if (n === 0) return "sin órdenes abiertas";
  return n === 1 ? "1 orden abierta" : `${n} órdenes abiertas`;
}

/** A crew in a picker: its name and how busy it is. */
export const textoOpcionCuadrilla = (c: CuadrillaDisponible) => `${nombreCuadrilla(c.nombre)} · ${textoOrdenesAbiertas(c.ordenesAbiertas)}`;

export const AVISO_SIN_CUADRILLAS = "Todavía no hay cuentas activas con rol Cuadrilla. Una persona administradora tiene que asignar el rol desde las cuentas.";
export const AVISO_SIN_PERMISO_CUADRILLAS = "Tu rol no tiene permiso para ver las cuadrillas. Pedile a una persona administradora que revise tus roles.";
