import type { Punto } from "./escenarios";

/**
 * Emergency service locations (hospitals, fire stations) for accessibility in the Mesa de escenarios (E9.1). The API
 * has no public endpoint for `Servicios` yet, so the default source says so: locations are never invented (S5).
 * When the endpoint exists, implement `FuenteServicios` over it and pass it to the Mesa.
 */
export type TipoServicio = "Hospital" | "Bomberos";
export interface ServicioEmergencia extends Punto {
  id: string;
  nombre: string;
  tipo: TipoServicio;
  /** Data source and date, shown with the result (D8). */
  fuente: string;
  fecha: string;
}
export type EstadoServicios = { disponible: true; servicios: ServicioEmergencia[] } | { disponible: false; motivo: string };
export interface FuenteServicios { listar(): Promise<EstadoServicios> }

export const MOTIVO_SIN_SERVICIOS = "Todavía no hay un listado de hospitales y bomberos en la API (falta el endpoint de Servicios). La accesibilidad se activa cuando exista; no mostramos ubicaciones inventadas.";

export const fuenteServiciosSinEndpoint: FuenteServicios = {
  listar: async () => ({ disponible: false, motivo: MOTIVO_SIN_SERVICIOS }),
};
