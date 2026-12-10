import { useCallback, useSyncExternalStore } from "react";
import { monitorOperacion, type InstantaneaConexion, type MonitorConexion } from "@/Infrastructure/Realtime/operacionHub";

export interface ConexionHub extends InstantaneaConexion {
  /** «Reintentar ahora»: restarts the Sala's hub connection (and reloads what is shown once connected). */
  reintentar: () => Promise<void>;
}

/**
 * State of the team hub connection for the Sala chrome (T54, S29 phase 1 item 9): «conectado», «reconectando» or
 * «desconectado», plus the last time data was known live. Reads the monitor `conectarOperacion` feeds; it never opens a
 * connection of its own.
 */
export function useConexionHub(monitor: MonitorConexion = monitorOperacion): ConexionHub {
  const instantanea = useSyncExternalStore(monitor.suscribir, monitor.obtener, monitor.obtener);
  const reintentar = useCallback(() => monitor.reintentar(), [monitor]);
  return { ...instantanea, reintentar };
}
