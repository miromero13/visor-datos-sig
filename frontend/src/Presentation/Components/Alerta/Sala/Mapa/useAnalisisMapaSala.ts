import { useEffect, useState } from "react";
import type { Map as GLMap } from "maplibre-gl";
import type { ServicioPublicoApi } from "@/Application/Services/alertaAnalisis";
import { dibujarServiciosSala } from "@/Infrastructure/Maps/salaCapasAnalisis";
import {
  CAPAS_ANALISIS_RAPIDO, cargarCapaAnalisisSala, dibujarCapaAnalisisSala, estiloSalaDisponible, ordenarCapasAnalisisSala,
  type CapaAnalisisRapido, type DibujoAnalisisSala,
} from "./capasAnalisisSala";

interface Consulta {
  dibujo?: DibujoAnalisisSala;
  nota?: string | null;
  error?: string;
  cargando?: boolean;
}

/** A late response after disable/unmount is discarded, not drawn into whichever style happens to be current. */
export function useConsultaAnalisisSala(map: GLMap | null, capa: CapaAnalisisRapido, visible: boolean, desactivar: (capa: CapaAnalisisRapido) => void) {
  const [consulta, setConsulta] = useState<Consulta>({});
  useEffect(() => {
    if (!visible) {
      setConsulta((previa) => previa.error ? previa : {});
      return;
    }
    setConsulta({ cargando: true });
    if (!map) return;
    let vigente = true;
    cargarCapaAnalisisSala(map, capa)
      .then((resultado) => { if (vigente) setConsulta(resultado); })
      .catch((causa: unknown) => {
        if (!vigente) return;
        setConsulta({ error: causa instanceof Error && causa.message ? causa.message : "No pudimos cargar la capa." });
        desactivar(capa);
      });
    return () => { vigente = false; };
  }, [map, capa, visible, desactivar]);
  return consulta;
}

interface Opciones {
  map: GLMap | null;
  styleVersion: number;
  accesibilidad?: DibujoAnalisisSala;
  concentracion?: DibujoAnalisisSala;
  susceptibilidad?: DibujoAnalisisSala;
  detalle: DibujoAnalisisSala | null;
  servicios: readonly ServicioPublicoApi[];
  coloresServicios: Readonly<Record<string, string>>;
}

/** Single drawing owner for quick switches and detail: detail temporarily overrides only its own layer. */
export function useAnalisisMapaSala({ map, styleVersion, accesibilidad, concentracion, susceptibilidad, detalle, servicios, coloresServicios }: Opciones) {
  const [notas, setNotas] = useState<Partial<Record<CapaAnalisisRapido, string | null>>>({});
  useEffect(() => {
    if (!map || !estiloSalaDisponible(map)) return;
    const rapidas = { accesibilidad, concentracion, susceptibilidad };
    const nuevas: typeof notas = {};
    for (const capa of CAPAS_ANALISIS_RAPIDO) {
      const dibujo = detalle?.capa === capa ? detalle : rapidas[capa];
      const resultado = dibujarCapaAnalisisSala(map, capa, dibujo);
      if (detalle?.capa !== capa && dibujo) nuevas[capa] = resultado?.nota;
    }
    dibujarCapaAnalisisSala(map, "cobertura", detalle?.capa === "cobertura" ? detalle : undefined);
    if (servicios.length || map.getSource("analisis-servicios")) dibujarServiciosSala(map, servicios, coloresServicios);
    ordenarCapasAnalisisSala(map);
    setNotas(nuevas);
  }, [map, styleVersion, accesibilidad, concentracion, susceptibilidad, detalle, servicios, coloresServicios]);
  return notas;
}
