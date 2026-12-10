import { useRef } from "react";
import { useBaseMap } from "@/Presentation/Hooks/useBaseMap";
import { useTemaAlerta } from "@/Presentation/Hooks/useTemaAlerta";
import { SANTA_CRUZ_CENTER } from "@/Infrastructure/Maps/photon";
import { LIMITES_BOLIVIA, ZOOM_MINIMO_BOLIVIA } from "@/Infrastructure/Maps/mapServer";
import { estiloMapaDe, ui } from "@/Presentation/Components/Alerta/temaAlerta";

/** Small map of the services admin to pick a point; the map style follows the light/dark theme and stays in Bolivia. */
export function MiniMapaPicker({ lat, lon, onElegir }: { lat: number; lon: number; onElegir: (lat: number, lon: number) => void }) {
  const ref = useRef<HTMLDivElement>(null);
  const cb = useRef(onElegir);
  cb.current = onElegir;
  const { tema } = useTemaAlerta();
  useBaseMap(ref, {
    center: [Number.isFinite(lon) ? lon : SANTA_CRUZ_CENTER.lon, Number.isFinite(lat) ? lat : SANTA_CRUZ_CENTER.lat],
    zoom: 14,
    theme: estiloMapaDe(tema),
    maxBounds: LIMITES_BOLIVIA,
    minZoom: ZOOM_MINIMO_BOLIVIA,
    onClick: (pt) => cb.current(Number(pt.lat.toFixed(6)), Number(pt.lon.toFixed(6))),
  });
  return (
    <div className="grid gap-1">
      <p className={`m-0 text-xs ${ui.tenue}`}>Tocá el mapa para fijar la ubicación exacta del punto.</p>
      <div ref={ref} className="h-[220px] w-full overflow-hidden rounded-lg border border-[var(--a-borde-fuerte)]" aria-label="Mapa para ubicar el servicio" />
    </div>
  );
}
