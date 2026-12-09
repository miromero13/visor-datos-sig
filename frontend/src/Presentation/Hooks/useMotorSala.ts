import { useCallback, useEffect, useRef, useState } from "react";
import { ApiError } from "@/Application/Services/alertaEquipo";
import { GrafoInvalido, GrafoNoDisponible, cargarGrafoVigente, type CacheGrafo } from "@/Application/Services/alertaGrafo";
import { crearMotor, type AlertaCoreModule, type MotorEscenarios } from "@/Infrastructure/Engine/motorEscenarios";

export interface DependenciasMotorSala {
  cargarMotor: () => Promise<AlertaCoreModule>;
  cache: CacheGrafo;
}
export type EstadoMotorSala =
  | { estado: "inactivo" }
  | { estado: "cargando" }
  | { estado: "listo"; motor: MotorEscenarios }
  | { estado: "error"; mensaje: string };

function mensajeError(error: unknown): string {
  if (error instanceof GrafoNoDisponible) return "Todavía no hay un grafo vial publicado: no se pueden elegir tramos en el mapa.";
  if (error instanceof GrafoInvalido) return error.message;
  if (error instanceof ApiError) return `No pudimos descargar el grafo vial: ${error.message}`;
  return "No se pudo iniciar el motor de ruteo en tu navegador para elegir tramos. Probá con un navegador actualizado (necesita WebAssembly) o escribí los IDs.";
}

/**
 * alerta-core in WebAssembly for the Sala de situación, loaded only when someone picks segments on the map (re-mapping a
 * restriction): the same verified, cached graph as the Mesa de escenarios, used here just to snap a tap to its segment.
 */
export function useMotorSala(dependencias: DependenciasMotorSala) {
  const [estado, setEstado] = useState<EstadoMotorSala>({ estado: "inactivo" });
  const motorRef = useRef<MotorEscenarios | null>(null);
  const cargandoRef = useRef(false);
  const montado = useRef(true);
  const deps = useRef(dependencias);

  useEffect(() => {
    montado.current = true;
    return () => {
      montado.current = false;
      motorRef.current?.liberar();
      motorRef.current = null;
    };
  }, []);

  const cargar = useCallback(async () => {
    if (motorRef.current || cargandoRef.current) return;
    cargandoRef.current = true;
    setEstado({ estado: "cargando" });
    try {
      const modulo = deps.current.cargarMotor();
      modulo.catch(() => { /* reported after the graph */ });
      const grafo = await cargarGrafoVigente(deps.current.cache);
      const motor = crearMotor(await modulo, grafo.bytes);
      if (!montado.current) { motor.liberar(); return; }
      motorRef.current = motor;
      setEstado({ estado: "listo", motor });
    } catch (error) {
      if (montado.current) setEstado({ estado: "error", mensaje: mensajeError(error) });
    } finally {
      cargandoRef.current = false;
    }
  }, []);

  return { estado, cargar };
}
