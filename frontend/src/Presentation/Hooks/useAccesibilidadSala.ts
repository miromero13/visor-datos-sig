import { useCallback, useEffect, useRef, useState } from "react";
import { tramosDesdeVigentes, type Punto } from "@/Application/Services/escenarios";
import type { RestriccionVigente } from "@/Application/Services/alertaEquipo";
import type { MotorEscenarios, ResultadoAccesibilidad } from "@/Infrastructure/Engine/motorEscenarios";

/**
 * Accessibility to hospitals recomputed in the browser (alerta-core WASM, the Mesa engine) after a validation or a
 * resolution (T54, S29 phase 1 item 15; design 01 `accSummary`): the current restrictions against the network without
 * them. The text is announced in the live feed. No engine or no hospitals loaded → no figure at all.
 */
export interface ResumenAccesibilidad {
  /** Hexagons with a route in the network without restrictions. */
  celdas: number;
  /** Hexagons that take longer (or lost their route) with the current restrictions. */
  empeoradas: number;
  /** Hexagons with no route with the current restrictions. */
  sinRuta: number;
  ms: number;
  restricciones: number;
  calculadoEn: Date;
}
export interface ResumenAccesibilidadSala extends ResumenAccesibilidad { texto: string }

function comparar(base: ResultadoAccesibilidad, actual: ResultadoAccesibilidad, restricciones: number, instante: Date): ResumenAccesibilidad {
  const minutosBase = new Map(base.detalle.map((c) => [c.idHex, c.minutos]));
  let empeoradas = 0;
  for (const c of actual.detalle) {
    const antes = minutosBase.get(c.idHex) ?? null;
    if (antes !== null && (c.minutos === null || c.minutos > antes)) empeoradas += 1;
  }
  return { celdas: actual.celdas, empeoradas, sinRuta: actual.sinRuta, ms: actual.ms, restricciones, calculadoEn: instante };
}

/** One recompute: hospitals `servicios`, current restrictions `vigentes` at `instante`, against no restrictions. */
export function resumirAccesibilidad(motor: MotorEscenarios, servicios: Punto[], vigentes: RestriccionVigente[], instante: Date): ResumenAccesibilidad {
  const tramos = tramosDesdeVigentes(vigentes);
  return comparar(motor.accesibilidad(servicios, [], instante), motor.accesibilidad(servicios, tramos, instante), tramos.length, instante);
}

export function textoResumenAccesibilidad(r: ResumenAccesibilidad): string {
  const inicio = "Accesibilidad a hospitales recalculada: ";
  if (r.empeoradas === 0 && r.sinRuta === 0) return `${inicio}ningún hexágono empeora con las restricciones vigentes.`;
  const tardan = r.empeoradas === 1 ? "tarda" : "tardan";
  return `${inicio}${r.empeoradas} de ${r.celdas} hexágonos ${tardan} más con las restricciones vigentes${r.sinRuta ? `; ${r.sinRuta} sin ruta` : ""}.`;
}

export function useAccesibilidadSala({ motor, servicios, ahora = () => new Date() }: {
  motor: MotorEscenarios | null;
  /** Hospitals (`GET /api/public/servicios`, tipo «Hospital»). */
  servicios: Punto[] | null;
  ahora?: () => Date;
}) {
  const [resumen, setResumen] = useState<ResumenAccesibilidadSala | null>(null);
  const base = useRef<{ motor: MotorEscenarios; servicios: Punto[]; resultado: ResultadoAccesibilidad } | null>(null);
  const ahoraRef = useRef(ahora);
  ahoraRef.current = ahora;

  useEffect(() => { base.current = null; }, [motor, servicios]);

  /** Recomputes now (call after validating or resolving, with the restrictions then in force); null when it cannot. */
  const recalcular = useCallback((vigentes: RestriccionVigente[]): ResumenAccesibilidadSala | null => {
    if (!motor || !servicios?.length) return null;
    const instante = ahoraRef.current();
    try {
      if (!base.current || base.current.motor !== motor || base.current.servicios !== servicios) {
        base.current = { motor, servicios, resultado: motor.accesibilidad(servicios, [], instante) };
      }
      const tramos = tramosDesdeVigentes(vigentes);
      const r = comparar(base.current.resultado, motor.accesibilidad(servicios, tramos, instante), tramos.length, instante);
      const conTexto = { ...r, texto: textoResumenAccesibilidad(r) };
      setResumen(conTexto);
      return conTexto;
    } catch {
      return null;
    }
  }, [motor, servicios]);

  return { resumen, recalcular };
}
