import { useEffect, useRef, type RefObject } from "react";
import type { Map as GLMap } from "maplibre-gl";

/** Fraction of the map size an arrow key pans (design 01: 8 %). */
export const PASO_TECLADO_MAPA = 0.08;

type MapaConTeclado = GLMap & { keyboard?: { disable?: () => void } };

/**
 * Keyboard on the focused Sala map (design 01, T58): arrows pan 8 % of the map, + and − zoom, 0 goes back to Santa Cruz.
 * MapLibre's own keyboard handler is turned off so a key does one thing. Modifier combos are left to the browser.
 */
export function useTecladoMapa({ map, contenedor, alCentrar }: { map: GLMap | null; contenedor: RefObject<HTMLElement | null>; alCentrar: () => void }) {
  const centrar = useRef(alCentrar);
  centrar.current = alCentrar;

  useEffect(() => {
    const el = contenedor.current;
    if (!map || !el) return;
    (map as MapaConTeclado).keyboard?.disable?.();
    const alPresionar = (evento: KeyboardEvent) => {
      if (evento.metaKey || evento.ctrlKey || evento.altKey) return;
      const ancho = el.clientWidth || window.innerWidth;
      const alto = el.clientHeight || window.innerHeight;
      const mover = (x: number, y: number) => { if (typeof map.panBy === "function") map.panBy([x, y]); };
      const tecla = evento.key;
      if (tecla === "ArrowLeft") mover(-ancho * PASO_TECLADO_MAPA, 0);
      else if (tecla === "ArrowRight") mover(ancho * PASO_TECLADO_MAPA, 0);
      else if (tecla === "ArrowUp") mover(0, -alto * PASO_TECLADO_MAPA);
      else if (tecla === "ArrowDown") mover(0, alto * PASO_TECLADO_MAPA);
      else if (tecla === "+" || tecla === "=") map.zoomIn();
      else if (tecla === "-" || tecla === "_" || tecla === "−") map.zoomOut();
      else if (tecla === "0") centrar.current();
      else return;
      evento.preventDefault();
      evento.stopPropagation();
    };
    el.addEventListener("keydown", alPresionar);
    return () => el.removeEventListener("keydown", alPresionar);
  }, [map, contenedor]);
}
