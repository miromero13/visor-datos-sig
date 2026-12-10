import { useCallback, useEffect, useRef, useState } from "react";
import { obtenerLineaTiempo, type CubetaLineaTiempo, type LineaTiempoSala } from "@/Application/Services/alertaSala";

/**
 * Timeline of the Sala (design 01 `.scrubber`, plan phase 3; S30 C6; T58): 36 bars of 10 min over the last 6 h, the
 * observed rain of Open-Meteo, a scrub from 0 to 360 min and «Repetir 6 h» (3 min every 120 ms; 400 ms with reduced
 * motion). While not live (`enVivo` false) the Sala shows the past and pauses every action.
 */
export const MINUTOS_LINEA_TIEMPO = 360;
export const BARRAS_LINEA_TIEMPO = 36;
export const PASO_REPETIR_MIN = 3;
export const TICK_REPETIR_MS = 120;
export const TICK_REPETIR_REDUCIDO_MS = 400;

export interface BarraLineaTiempo extends CubetaLineaTiempo { pasada: boolean }
/** A point of the observed rain curve: `x` in minutes from the start of the window. */
export interface PuntoLluvia { x: number; mm: number }

/** The last 36 buckets (37 when the window is not aligned), each marked as already shown at minute `minuto`. */
export function barrasLineaTiempo(cubetas: CubetaLineaTiempo[], minuto: number): BarraLineaTiempo[] {
  return cubetas.slice(-BARRAS_LINEA_TIEMPO).map((c, i) => ({ ...c, pasada: i * 10 + 5 <= minuto }));
}

/** Observed hourly rain placed on the window; empty without observations (no curve is invented). */
export function curvaLluvia(datos: Pick<LineaTiempoSala, "desde" | "lluviaObservada">): PuntoLluvia[] {
  const inicio = Date.parse(datos.desde);
  return datos.lluviaObservada
    .map((h) => ({ x: (Date.parse(h.hora) - inicio) / 60_000, mm: h.mm }))
    .filter((p) => Number.isFinite(p.x) && p.x >= 0 && p.x <= MINUTOS_LINEA_TIEMPO)
    .sort((a, b) => a.x - b.x);
}

const antesOIgual = (iso: string | null | undefined, t: number) => !!iso && Date.parse(iso) <= t;
const despues = (iso: string | null | undefined, t: number) => !iso || Date.parse(iso) > t;

/** Incidents already reported and not yet closed at `instante`. */
export function incidentesEn(datos: LineaTiempoSala, instante: Date) {
  const t = instante.getTime();
  return datos.incidentes.filter((i) => antesOIgual(i.reportadoEn, t) && despues(i.cerradoEn, t));
}

/** Restrictions in force at `instante`. */
export function restriccionesEn(datos: LineaTiempoSala, instante: Date) {
  const t = instante.getTime();
  return datos.restricciones.filter((r) => antesOIgual(r.desde, t) && despues(r.hasta, t));
}

const reducidoPorDefecto = () => typeof window !== "undefined" && typeof window.matchMedia === "function" && window.matchMedia("(prefers-reduced-motion: reduce)").matches;

export function useLineaTiempo({ activo, version, movimientoReducido = reducidoPorDefecto }: { activo: boolean; version: number; movimientoReducido?: () => boolean }) {
  const [datos, setDatos] = useState<LineaTiempoSala | null>(null);
  const [error, setError] = useState("");
  const [minuto, setMinuto] = useState(MINUTOS_LINEA_TIEMPO);
  const [reproduciendo, setReproduciendo] = useState(false);
  const enVivo = minuto >= MINUTOS_LINEA_TIEMPO;
  const enVivoRef = useRef(enVivo);
  enVivoRef.current = enVivo;
  const reducido = useRef(movimientoReducido);
  reducido.current = movimientoReducido;

  // Live: read again on every reload of the Sala; while replaying the past stays as it was.
  useEffect(() => {
    if (!activo || !enVivoRef.current) return;
    let vigente = true;
    obtenerLineaTiempo()
      .then((d) => { if (vigente) { setDatos(d); setError(""); } })
      .catch((causa) => { if (vigente) setError(causa instanceof Error && causa.message ? causa.message : "No pudimos cargar la línea de tiempo."); });
    return () => { vigente = false; };
  }, [activo, version]);

  useEffect(() => {
    if (!reproduciendo) return;
    const tick = window.setInterval(() => {
      setMinuto((m) => Math.min(MINUTOS_LINEA_TIEMPO, m + PASO_REPETIR_MIN));
    }, reducido.current() ? TICK_REPETIR_REDUCIDO_MS : TICK_REPETIR_MS);
    return () => window.clearInterval(tick);
  }, [reproduciendo]);

  useEffect(() => { if (reproduciendo && minuto >= MINUTOS_LINEA_TIEMPO) setReproduciendo(false); }, [reproduciendo, minuto]);

  const alternarRepetir = useCallback(() => {
    if (reproduciendo) { setReproduciendo(false); return; }
    setMinuto((m) => (m >= MINUTOS_LINEA_TIEMPO ? 0 : m));
    setReproduciendo(true);
  }, [reproduciendo]);

  const irA = useCallback((valor: number) => {
    setReproduciendo(false);
    setMinuto(Math.max(0, Math.min(MINUTOS_LINEA_TIEMPO, Math.round(valor))));
  }, []);

  const volverEnVivo = useCallback(() => { setReproduciendo(false); setMinuto(MINUTOS_LINEA_TIEMPO); }, []);

  const instante = datos ? new Date(Date.parse(datos.desde) + minuto * 60_000) : null;
  return { datos, error, minuto, enVivo, reproduciendo, instante, alternarRepetir, irA, volverEnVivo };
}
