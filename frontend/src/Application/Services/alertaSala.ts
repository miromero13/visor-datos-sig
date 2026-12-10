import { leer } from "./alertaEquipo";

/**
 * Sala de situación history (S30 C5, C6; `backend/docs/sala.md`), Validador or Administrador only: the persisted hub
 * events of the last 6 h that seed «Eventos en vivo», and the 6 h timeline of «Repetir 6 h». Nothing is filled in here.
 */

/** A persisted hub publication (C5): `tipo` is the hub event name and `datos` the same payload the hub sent. */
export interface EventoOperacionGuardado { id: number | string; ocurridoEn: string; tipo: string; datos: unknown }

/** C6 `cubetas`: reports per 10-minute bucket aligned to the clock. */
export interface CubetaLineaTiempo { inicio: string; reportes: number }
export interface IncidenteLineaTiempo {
  id: string;
  codigo: string;
  idTipo: number;
  categoria: string | null;
  lat: number;
  lon: number;
  reportadoEn: string;
  validadoEn?: string | null;
  cerradoEn?: string | null;
  estado: string;
}
export interface RestriccionLineaTiempo {
  id: number;
  idIncidente: string | null;
  tipo: string;
  desde: string;
  /** Real end (planned end or the earlier withdrawal); null = until resolved. */
  hasta?: string | null;
  /** Null when the restriction is of another snapshot or there is no graph. */
  geometria: GeoJSON.LineString | null;
}
/** Observed hourly rain of Open-Meteo (`hora` is the hourly mark); empty without polls. */
export interface LluviaObservadaHora { hora: string; mm: number }
export interface LineaTiempoSala {
  desde: string;
  hasta: string;
  cubetas: CubetaLineaTiempo[];
  incidentes: IncidenteLineaTiempo[];
  restricciones: RestriccionLineaTiempo[];
  lluviaObservada: LluviaObservadaHora[];
}

/** C5 `GET /api/sala/eventos?desde=`: up to 200, newest first; without `desde` the API gives the last 6 h. */
export async function listarEventosSala(desde?: string, signal?: AbortSignal): Promise<EventoOperacionGuardado[]> {
  const ruta = desde ? `/api/sala/eventos?${new URLSearchParams({ desde })}` : "/api/sala/eventos";
  return (await leer<{ items: EventoOperacionGuardado[] }>(ruta, signal ? { signal } : undefined)).items ?? [];
}

/** C6 `GET /api/sala/linea-tiempo?desde=&hasta=` (at most 6 h; without them, the last 6 h up to now). */
export async function obtenerLineaTiempo(rango: { desde?: string; hasta?: string } = {}, signal?: AbortSignal): Promise<LineaTiempoSala> {
  const params = new URLSearchParams();
  if (rango.desde) params.set("desde", rango.desde);
  if (rango.hasta) params.set("hasta", rango.hasta);
  const consulta = params.toString();
  const datos = await leer<LineaTiempoSala>(`/api/sala/linea-tiempo${consulta ? `?${consulta}` : ""}`, signal ? { signal } : undefined);
  return {
    ...datos,
    cubetas: datos.cubetas ?? [],
    incidentes: datos.incidentes ?? [],
    restricciones: datos.restricciones ?? [],
    lluviaObservada: datos.lluviaObservada ?? [],
  };
}
