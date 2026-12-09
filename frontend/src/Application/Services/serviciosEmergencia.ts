import { getServiciosPublicos } from "./alertaAnalisis";
import type { Punto } from "./escenarios";

/**
 * Emergency service locations (hospitals, fire stations) for accessibility in the Mesa de escenarios (E9.1).
 * Reads `GET /api/public/servicios` (D8); when the database has none loaded yet, reports the API note honestly
 * without inventing locations (S5).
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
export type EstadoServicios = { disponible: true; servicios: ServicioEmergencia[]; fuente: string | null; fecha: string | null } | { disponible: false; motivo: string };
export interface FuenteServicios { listar(): Promise<EstadoServicios> }

export const MOTIVO_SIN_SERVICIOS = "Todavía no hay hospitales ni bomberos cargados en la API. La accesibilidad se activa cuando se carguen; no mostramos ubicaciones inventadas.";

export const fuenteServiciosApi: FuenteServicios = {
  async listar() {
    const res = await getServiciosPublicos();
    if (!res.items.length) {
      return { disponible: false, motivo: res.nota ?? MOTIVO_SIN_SERVICIOS };
    }
    return {
      disponible: true,
      servicios: res.items.map((s) => ({
        id: s.id,
        nombre: s.nombre ?? `${s.tipo} ${s.id}`,
        tipo: s.tipo,
        lat: s.lat,
        lon: s.lon,
        fuente: s.fuente ?? res.fuente ?? "OpenStreetMap",
        fecha: s.fecha ?? res.fecha ?? "",
      })),
      fuente: res.fuente,
      fecha: res.fecha,
    };
  },
};

/** Fallback stub kept for tests that exercise the unavailable state without mocking fetch. */
export const fuenteServiciosSinEndpoint: FuenteServicios = {
  listar: async () => ({ disponible: false, motivo: MOTIVO_SIN_SERVICIOS }),
};
