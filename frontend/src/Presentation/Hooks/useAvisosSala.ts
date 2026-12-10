import { useCallback, useEffect, useRef, useState } from "react";

/** Stacked notices of the Sala (design 01 `toast()`, T54): at most 3; 8 s with an action, 4.2 s without. */
export const MAX_AVISOS = 3;
export const DURACION_CON_ACCION_MS = 8000;
export const DURACION_SIN_ACCION_MS = 4200;

export interface AccionAviso { etiqueta: string; ejecutar: () => void }
export interface Aviso { id: number; mensaje: string; accion?: AccionAviso }
export interface OpcionesAviso {
  /** Button of the notice (for example «Deshacer», D2). */
  accion?: AccionAviso;
  /**
   * Called once when the notice goes away without its action: it expired, was pushed out by a newer one, was closed, or
   * the Sala unmounted. A delayed send (D2) sends here.
   */
  alVencer?: () => void;
}

interface Registro { aviso: Aviso; alVencer?: () => void; temporizador: ReturnType<typeof setTimeout> }

export function useAvisosSala() {
  const [avisos, setAvisos] = useState<Aviso[]>([]);
  const registros = useRef<Registro[]>([]);
  const siguiente = useRef(1);

  const publicar = () => setAvisos(registros.current.map((r) => r.aviso));

  /** Removes a notice; `vencido` calls its `alVencer`. */
  const quitar = useCallback((id: number, vencido: boolean) => {
    const registro = registros.current.find((r) => r.aviso.id === id);
    if (!registro) return null;
    clearTimeout(registro.temporizador);
    registros.current = registros.current.filter((r) => r !== registro);
    publicar();
    if (vencido) registro.alVencer?.();
    return registro;
  }, []);

  const avisar = useCallback((mensaje: string, opciones: OpcionesAviso = {}) => {
    const id = siguiente.current++;
    const aviso: Aviso = opciones.accion ? { id, mensaje, accion: opciones.accion } : { id, mensaje };
    const temporizador = setTimeout(() => quitar(id, true), opciones.accion ? DURACION_CON_ACCION_MS : DURACION_SIN_ACCION_MS);
    registros.current = [...registros.current, { aviso, alVencer: opciones.alVencer, temporizador }];
    const sobrantes = registros.current.slice(0, Math.max(0, registros.current.length - MAX_AVISOS));
    if (sobrantes.length) sobrantes.forEach((r) => quitar(r.aviso.id, true));
    else publicar();
    return id;
  }, [quitar]);

  const cerrar = useCallback((id: number) => { quitar(id, true); }, [quitar]);

  /** Runs the notice's action once and removes it (its `alVencer` is not called). */
  const ejecutarAccion = useCallback((id: number) => {
    quitar(id, false)?.aviso.accion?.ejecutar();
  }, [quitar]);

  useEffect(() => () => {
    const pendientes = registros.current;
    registros.current = [];
    pendientes.forEach((r) => { clearTimeout(r.temporizador); r.alVencer?.(); });
  }, []);

  return { avisos, avisar, cerrar, ejecutarAccion };
}
