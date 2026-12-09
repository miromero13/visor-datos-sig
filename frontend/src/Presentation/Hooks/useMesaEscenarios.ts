import { useEffect, useState } from "react";
import { ApiError } from "@/Application/Services/alertaEquipo";
import { GrafoInvalido, GrafoNoDisponible, cargarGrafoVigente, cargarRestriccionesVigentes, type CacheGrafo, type GrafoVigente, type PasoCarga, type RestriccionesVigentes } from "@/Application/Services/alertaGrafo";
import { crearMotor, type AlertaCoreModule, type MotorEscenarios } from "@/Infrastructure/Engine/motorEscenarios";

export type PasoMesa = PasoCarga | "motor";
export type RestriccionesMesa = { estado: "ok"; datos: RestriccionesVigentes } | { estado: "error"; mensaje: string };
export type CargaMesa =
  | { estado: "cargando"; paso: PasoMesa }
  | { estado: "error"; motivo: "sin-grafo" | "invalido" | "acceso" | "motor" | "red"; mensaje: string }
  | { estado: "listo"; motor: MotorEscenarios; meta: GrafoVigente; desdeCache: boolean; restricciones: RestriccionesMesa; instante: Date };

export interface DependenciasMesa {
  cargarMotor: () => Promise<AlertaCoreModule>;
  cache: CacheGrafo;
  ahora?: () => Date;
}

const MENSAJE_MOTOR = "No se pudo iniciar el motor de ruteo en tu navegador. Probá con un navegador actualizado (necesita WebAssembly).";

function comoError(error: unknown): Extract<CargaMesa, { estado: "error" }> {
  if (error instanceof GrafoNoDisponible) return { estado: "error", motivo: "sin-grafo", mensaje: "Todavía no hay un grafo vial publicado. La Mesa de escenarios necesita la red vial para calcular rutas; cuando se publique, recargá la página." };
  if (error instanceof GrafoInvalido) return { estado: "error", motivo: "invalido", mensaje: error.message };
  if (error instanceof ApiError && error.status === 403) return { estado: "error", motivo: "acceso", mensaje: "Tu rol no tiene acceso al grafo vial." };
  if (error instanceof ApiError) return { estado: "error", motivo: "red", mensaje: `No pudimos descargar el grafo vial: ${error.message}` };
  if (error instanceof Error && error.name === "AlertaError") return { estado: "error", motivo: "invalido", mensaje: `El motor no pudo leer el grafo vial (${(error as Error & { code?: string }).code ?? "error"}). No se carga.` };
  return { estado: "error", motivo: "motor", mensaje: MENSAJE_MOTOR };
}

/**
 * Loads everything the Mesa needs, in parallel: the verified current graph (cached by sha256), the active restrictions
 * and alerta-core in WebAssembly. Without restrictions the Mesa still works on the free network and says so.
 */
export function useMesaEscenarios({ cargarMotor, cache, ahora = () => new Date() }: DependenciasMesa): CargaMesa {
  const [carga, setCarga] = useState<CargaMesa>({ estado: "cargando", paso: "metadatos" });

  useEffect(() => {
    let activo = true;
    let motor: MotorEscenarios | null = null;
    const modulo = cargarMotor();
    modulo.catch(() => { /* reported below, after the graph */ });
    const restricciones: Promise<RestriccionesMesa> = cargarRestriccionesVigentes()
      .then((datos): RestriccionesMesa => ({ estado: "ok", datos }))
      .catch((error: unknown): RestriccionesMesa => ({ estado: "error", mensaje: error instanceof Error && error.message ? error.message : "No se pudieron consultar las restricciones vigentes." }));

    (async () => {
      try {
        const grafo = await cargarGrafoVigente(cache, (paso) => { if (activo) setCarga({ estado: "cargando", paso }); });
        if (!activo) return;
        setCarga({ estado: "cargando", paso: "motor" });
        let mod: AlertaCoreModule;
        try {
          mod = await modulo;
        } catch {
          if (activo) setCarga({ estado: "error", motivo: "motor", mensaje: MENSAJE_MOTOR });
          return;
        }
        if (!activo) return;
        motor = crearMotor(mod, grafo.bytes);
        const r = await restricciones;
        if (!activo) return;
        setCarga({ estado: "listo", motor, meta: grafo.meta, desdeCache: grafo.desdeCache, restricciones: r, instante: ahora() });
      } catch (error) {
        if (activo) setCarga(comoError(error));
      }
    })();

    return () => {
      activo = false;
      motor?.liberar();
    };
    // Load once per mount; the dependencies are stable services.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  return carga;
}
