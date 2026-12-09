import { HubConnectionBuilder, LogLevel } from "@microsoft/signalr";
import { apiUrl } from "@/Application/Services/auth";

/**
 * Team real-time hub `/hubs/operacion` (plan Etapa 5, PT-20). The web authenticates with the Alerta Cruceña session
 * cookie (`alerta-crucena.access`), which the hub accepts on negotiate and on the WebSocket; the web never holds the
 * token in script. Clients only listen.
 */
export const EVENTOS_OPERACION = [
  "IncidenteReportado", "IncidenteEstadoCambiado", "IncidenteValidado", "RestriccionActivada", "RestriccionLevantada",
  // Crew orders (T23), sent to Validador and Administrador only: an order created, cancelled or reassigned, and an execution.
  "OrdenCuadrillaActualizada", "EjecucionCuadrillaRegistrada",
  // Rain alert level change (T26), sent to the team: the Sala's «Lluvia» tab reloads its priorities (T34).
  "AlertaLluviaActualizada",
] as const;
export type EventoOperacion = (typeof EVENTOS_OPERACION)[number];
export type EstadoConexion = "conectando" | "en-vivo" | "reconectando" | "desconectado";

export interface OperacionHandlers {
  onEvento(nombre: EventoOperacion, payload: unknown): void;
  onEstado(estado: EstadoConexion): void;
  /** After a reconnection events may have been missed: reload what is shown. */
  onReconectado(): void;
}

export interface ConexionOperacion { detener(): Promise<void>; reintentar(): Promise<void> }

async function renovarSesion(): Promise<boolean> {
  try {
    const response = await fetch(apiUrl("/api/auth/alerta/refresh"), { method: "POST", credentials: "include" });
    return response.ok;
  } catch {
    return false;
  }
}

export function conectarOperacion(handlers: OperacionHandlers): ConexionOperacion {
  const connection = new HubConnectionBuilder()
    .withUrl(apiUrl("/hubs/operacion"), { withCredentials: true })
    .withAutomaticReconnect()
    .configureLogging(LogLevel.Warning)
    .build();
  let detenida = false;
  for (const nombre of EVENTOS_OPERACION) connection.on(nombre, (payload: unknown) => handlers.onEvento(nombre, payload));
  connection.onreconnecting(() => handlers.onEstado("reconectando"));
  connection.onreconnected(() => { handlers.onEstado("en-vivo"); handlers.onReconectado(); });
  connection.onclose(() => { if (!detenida) handlers.onEstado("desconectado"); });

  async function iniciar() {
    handlers.onEstado("conectando");
    try {
      await connection.start();
    } catch {
      // The access cookie lasts minutes: renew it once and try again before giving up.
      if (detenida || !(await renovarSesion())) { if (!detenida) handlers.onEstado("desconectado"); return; }
      try {
        await connection.start();
      } catch {
        if (!detenida) handlers.onEstado("desconectado");
        return;
      }
    }
    if (detenida) { await connection.stop(); return; }
    handlers.onEstado("en-vivo");
  }

  void iniciar();
  return {
    async detener() { detenida = true; await connection.stop(); },
    async reintentar() { await iniciar(); handlers.onReconectado(); },
  };
}
