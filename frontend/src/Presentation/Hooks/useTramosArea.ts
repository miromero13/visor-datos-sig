import { useEffect, useMemo, useState } from "react";
import { cargarTramosArea, mismaVersionTramosArea, ZOOM_MINIMO_TRAMOS_AREA, zoomTramosAreaHabilitado, type TramosArea, type VistaTramosArea } from "@/Application/Services/alertaTramosArea";
import type { HitTramoArea } from "@/Infrastructure/Maps/salaTramosArea";

type Consulta =
  | { estado: "inactivo" | "cargando"; area: null; error: null }
  | { estado: "listo"; area: TramosArea; error: null }
  | { estado: "error"; area: null; error: unknown };
export type EstadoTramosArea = Consulta & { pick: HitTramoArea | null; elegir: (hit: HitTramoArea | null) => void };

/** Loads the caller's settled viewport. Pass null to disable. The pick is transient:
 * it belongs to the currently loaded area, not to the incident's selected segment list.
 */
export function useTramosArea(vista: VistaTramosArea | null): EstadoTramosArea {
  const habilitada = vista !== null && zoomTramosAreaHabilitado(vista.zoom);
  const [o, s, e, n] = vista?.bbox ?? [NaN, NaN, NaN, NaN];
  const solicitud = useMemo<VistaTramosArea | null>(
    () => habilitada ? { zoom: ZOOM_MINIMO_TRAMOS_AREA, bbox: [o, s, e, n] } : null,
    [habilitada, o, s, e, n],
  );
  const [resultado, setResultado] = useState<{ solicitud: VistaTramosArea; consulta: Consulta } | null>(null);
  const [seleccion, setSeleccion] = useState<{ area: TramosArea; hit: HitTramoArea } | null>(null);
  useEffect(() => {
    setResultado(null);
    setSeleccion(null);
    if (!solicitud) return;
    const controller = new AbortController();
    void cargarTramosArea(solicitud, controller.signal).then((area) => {
      if (!controller.signal.aborted && area) setResultado({ solicitud, consulta: { estado: "listo", area, error: null } });
    }, (error: unknown) => {
      if (!controller.signal.aborted) setResultado({ solicitud, consulta: { estado: "error", area: null, error } });
    });
    return () => controller.abort();
  }, [solicitud]);

  const consulta: Consulta = resultado?.solicitud === solicitud
    ? resultado.consulta
    : { estado: solicitud ? "cargando" : "inactivo", area: null, error: null };
  const { area } = consulta;
  return {
    ...consulta,
    pick: seleccion?.area === area ? seleccion.hit : null,
    elegir(hit) {
      if (!hit) setSeleccion(null);
      else if (area && mismaVersionTramosArea(area, hit) && area.features.includes(hit.tramo)) setSeleccion({ area, hit });
    },
  };
}
