import { useCallback, useEffect, useRef, useState } from "react";
import type { OpcionesAviso } from "./useAvisosSala";

/**
 * Delayed send of the Sala (D2 «Envío demorado 8 s», T58): Validar, Rechazar and Fusionar are not sent at once. A notice
 * with «Deshacer» stays 8 s (`useAvisosSala`); the request leaves when the notice expires, is closed or pushed out, when
 * the Sala unmounts, or at once with `keepalive` when the page is hidden or closed (`pagehide`, `visibilitychange`). The
 * report stays hidden from the inbox meanwhile; «Deshacer» cancels it and shows it again. The registry lives with the
 * Sala, so a pending send survives moving between reports.
 */
export type AccionDemorada = "validar" | "rechazar" | "fusionar";
export interface EnvioDemorado {
  idIncidente: string;
  codigo: string;
  accion: AccionDemorada;
  /** Notice shown with «Deshacer». */
  aviso: string;
  /** Announcement once the API confirmed. */
  hecho: string;
  enviar: (opciones: { keepalive: boolean }) => Promise<unknown>;
}

interface OpcionesEnvioDemorado {
  avisar: (mensaje: string, opciones?: OpcionesAviso) => number;
  cerrar: (id: number) => void;
  alHecho: (envio: EnvioDemorado) => void;
  alFallar: (envio: EnvioDemorado, mensaje: string) => void;
  alDeshacer: (envio: EnvioDemorado) => void;
}

interface Registro { envio: EnvioDemorado; idAviso: number | null }

export const ETIQUETA_DESHACER = "Deshacer";

export function useEnvioDemorado({ avisar, cerrar, alHecho, alFallar, alDeshacer }: OpcionesEnvioDemorado) {
  /** Waiting behind their notice. */
  const esperando = useRef(new Map<string, Registro>());
  /** Hidden from the inbox: waiting or in flight. */
  const [ocultos, setOcultos] = useState<string[]>([]);
  const callbacks = useRef({ alHecho, alFallar, alDeshacer, cerrar });
  callbacks.current = { alHecho, alFallar, alDeshacer, cerrar };

  const mostrar = (id: string) => setOcultos((previos) => previos.filter((o) => o !== id));

  const enviar = useCallback((id: string, keepalive: boolean) => {
    const registro = esperando.current.get(id);
    if (!registro) return;
    esperando.current.delete(id);
    const { envio } = registro;
    let pedido: Promise<unknown>;
    try {
      pedido = envio.enviar({ keepalive });
    } catch (causa) {
      pedido = Promise.reject(causa);
    }
    pedido
      .then(() => { mostrar(id); callbacks.current.alHecho(envio); })
      .catch((causa: unknown) => {
        mostrar(id);
        callbacks.current.alFallar(envio, causa instanceof Error && causa.message ? causa.message : "Volvé a intentar en un momento.");
      });
  }, []);

  const deshacer = useCallback((id: string) => {
    const registro = esperando.current.get(id);
    if (!registro) return;
    esperando.current.delete(id);
    mostrar(id);
    callbacks.current.alDeshacer(registro.envio);
  }, []);

  const programar = useCallback((envio: EnvioDemorado) => {
    const id = envio.idIncidente;
    if (esperando.current.has(id)) return;
    const registro: Registro = { envio, idAviso: null };
    esperando.current.set(id, registro);
    setOcultos((previos) => (previos.includes(id) ? previos : [...previos, id]));
    registro.idAviso = avisar(envio.aviso, {
      accion: { etiqueta: ETIQUETA_DESHACER, ejecutar: () => deshacer(id) },
      alVencer: () => enviar(id, false),
    });
  }, [avisar, deshacer, enviar]);

  /** Sends every waiting action now (with keepalive when the page is going away) and closes their notices. */
  const enviarTodos = useCallback((keepalive: boolean) => {
    for (const [id, registro] of [...esperando.current]) {
      enviar(id, keepalive);
      if (registro.idAviso !== null) callbacks.current.cerrar(registro.idAviso);
    }
  }, [enviar]);

  useEffect(() => {
    const alOcultar = () => { if (document.visibilityState === "hidden") enviarTodos(true); };
    const alSalir = () => enviarTodos(true);
    document.addEventListener("visibilitychange", alOcultar);
    window.addEventListener("pagehide", alSalir);
    return () => {
      document.removeEventListener("visibilitychange", alOcultar);
      window.removeEventListener("pagehide", alSalir);
    };
  }, [enviarTodos]);

  return { ocultos, programar, enviarTodos };
}
