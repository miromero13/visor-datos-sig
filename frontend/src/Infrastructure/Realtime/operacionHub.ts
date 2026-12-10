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
  // Crew GPS during the shift (C7, D1), sent to Validador and Administrador only: a position, and the end of a shift.
  "PosicionCuadrillaActualizada", "TurnoCuadrillaTerminado",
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

/** Connection state the Sala shows (design 01 `.live`, banner; T54): «En vivo» or «Desconectado · datos de HH:MM». */
export type EstadoHub = "conectado" | "reconectando" | "desconectado";
export interface InstantaneaConexion {
  estado: EstadoHub;
  /** Last moment the Sala data was known live (connected, or an event received); null before the first connection. */
  ultimoDato: Date | null;
  /** A manual «Reintentar ahora» is in progress. */
  reintentando: boolean;
}

export const estadoHub = (estado: EstadoConexion): EstadoHub =>
  estado === "en-vivo" ? "conectado" : estado === "desconectado" ? "desconectado" : "reconectando";

/**
 * Observable connection state of the team hub (T54, S29 phase 1 item 9). `conectarOperacion` feeds it; the Sala chrome
 * reads it with `useConexionHub` (snapshots are stable between changes, as `useSyncExternalStore` needs).
 */
export class MonitorConexion {
  private instantanea: InstantaneaConexion = { estado: "reconectando", ultimoDato: null, reintentando: false };
  private readonly oyentes = new Set<() => void>();
  private reintento: (() => Promise<void>) | null = null;

  constructor(private readonly ahora: () => Date = () => new Date()) {}

  obtener = (): InstantaneaConexion => this.instantanea;

  suscribir = (oyente: () => void): (() => void) => {
    this.oyentes.add(oyente);
    return () => { this.oyentes.delete(oyente); };
  };

  alEstado(estado: EstadoConexion) {
    const nuevo = estadoHub(estado);
    const anterior = this.instantanea.estado;
    if (nuevo === anterior) return;
    // Entering or leaving «conectado» both stamp the data time: data is live up to that moment.
    const ultimoDato = nuevo === "conectado" || anterior === "conectado" ? this.ahora() : this.instantanea.ultimoDato;
    this.cambiar({ estado: nuevo, ultimoDato });
  }

  /** A hub event arrived: the data is fresh now (only while connected). */
  alDato() {
    if (this.instantanea.estado === "conectado") this.cambiar({ ultimoDato: this.ahora() });
  }

  /** The connection that answers «Reintentar ahora»; returns the function that unregisters it. */
  registrarReintento(reintento: () => Promise<void>): () => void {
    this.reintento = reintento;
    return () => { if (this.reintento === reintento) this.reintento = null; };
  }

  async reintentar(): Promise<void> {
    const reintento = this.reintento;
    if (!reintento || this.instantanea.reintentando) return;
    this.cambiar({ reintentando: true });
    try {
      await reintento();
    } catch {
      // The state handlers already report the failure («desconectado»).
    } finally {
      this.cambiar({ reintentando: false });
    }
  }

  private cambiar(parcial: Partial<InstantaneaConexion>) {
    this.instantanea = { ...this.instantanea, ...parcial };
    this.oyentes.forEach((oyente) => oyente());
  }
}

/** The monitor of the Sala's hub connection, fed by `conectarOperacion` unless another one is given. */
export const monitorOperacion = new MonitorConexion();

async function renovarSesion(): Promise<boolean> {
  try {
    const response = await fetch(apiUrl("/api/auth/alerta/refresh"), { method: "POST", credentials: "include" });
    return response.ok;
  } catch {
    return false;
  }
}

export function conectarOperacion(entrada: OperacionHandlers, opciones: { monitor?: MonitorConexion } = {}): ConexionOperacion {
  const monitor = opciones.monitor ?? monitorOperacion;
  const handlers: OperacionHandlers = {
    onEvento(nombre, payload) { monitor.alDato(); entrada.onEvento(nombre, payload); },
    onEstado(estado) { monitor.alEstado(estado); entrada.onEstado(estado); },
    onReconectado() { entrada.onReconectado(); },
  };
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
  const reintentar = async () => { await iniciar(); handlers.onReconectado(); };
  const quitarReintento = monitor.registrarReintento(reintentar);
  return {
    async detener() { detenida = true; quitarReintento(); await connection.stop(); },
    reintentar,
  };
}
