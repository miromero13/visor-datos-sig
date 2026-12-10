import type { AlertaLluvia } from "@/Application/Services/alertaClima";

/** Levels that mean an active rain alert, and the dot colour of each level (data colours, same in both themes). */
export const ACTIVOS = ["Amarilla", "Naranja", "Roja"];
export const COLOR_NIVEL: Record<string, string> = { Amarilla: "#f5c518", Naranja: "#ff8a3d", Roja: "#ff4d4d" };
export const estaActiva = (alerta: AlertaLluvia | null) => (alerta ? alerta.alertaActiva && ACTIVOS.includes(alerta.nivel) : false);
