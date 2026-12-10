import { Crosshair, Minus, Plus } from "lucide-react";
import type { Map as GLMap } from "maplibre-gl";
import { SANTA_CRUZ_CENTER } from "@/Infrastructure/Maps/photon";
import { sala } from "./salaStyles";

const BOTON = "grid size-9 place-items-center rounded-lg text-[var(--a-texto)] hover:bg-[var(--a-hover)] disabled:opacity-40";

/** Floating zoom controls of the Sala (design 01): they replace MapLibre's built-in ones, hidden there. */
export function ControlesMapa({ map, className = "" }: { map: GLMap | null; className?: string }) {
  return (
    <div role="group" aria-label="Controles del mapa" className={`${sala.glass} flex flex-col gap-1 p-1 ${className}`}>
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
        onClick={() => map?.easeTo({ center: [SANTA_CRUZ_CENTER.lon, SANTA_CRUZ_CENTER.lat], zoom: 12 })}
      >
        <Crosshair size={16} aria-hidden="true" />
      </button>
    </div>
  );
}
