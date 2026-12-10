import { Crosshair, Minus, Plus } from "lucide-react";
import type { Map as GLMap } from "maplibre-gl";
import { SANTA_CRUZ_CENTER } from "@/Infrastructure/Maps/photon";
import { mesa } from "./mesaStyles";

/** Zoom of the Mesa when it opens and when you go back to Santa Cruz. */
export const ZOOM_MESA = 13;
const BOTON = "grid size-9 place-items-center rounded-lg text-[var(--a-texto)] hover:bg-[var(--a-hover)] disabled:opacity-40";

/** Floating zoom controls of the Mesa (same as the Sala's): they replace MapLibre's built-in ones, hidden on the page. */
export function ControlesMapaMesa({ map, className = "" }: { map: GLMap | null; className?: string }) {
  return (
    <div role="group" aria-label="Controles del mapa" className={`${mesa.glass} flex flex-col gap-1 p-1 ${className}`}>
      <button type="button" aria-label="Acercar" className={BOTON} disabled={!map} onClick={() => map?.zoomIn()}>
        <Plus size={16} aria-hidden="true" />
      </button>
      <button type="button" aria-label="Alejar" className={BOTON} disabled={!map} onClick={() => map?.zoomOut()}>
        <Minus size={16} aria-hidden="true" />
      </button>
      <button
        type="button"
        aria-label="Volver a Santa Cruz"
        className={BOTON}
        disabled={!map}
        onClick={() => map?.easeTo({ center: [SANTA_CRUZ_CENTER.lon, SANTA_CRUZ_CENTER.lat], zoom: ZOOM_MESA })}
      >
        <Crosshair size={16} aria-hidden="true" />
      </button>
    </div>
  );
}
