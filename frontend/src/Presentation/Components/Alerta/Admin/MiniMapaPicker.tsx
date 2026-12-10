import { useRef } from "react";
import { useBaseMap } from "@/Presentation/Hooks/useBaseMap";
import { SANTA_CRUZ_CENTER } from "@/Infrastructure/Maps/photon";
import { sala } from "../Sala/salaStyles";

export function MiniMapaPicker({ lat, lon, onElegir }: { lat: number; lon: number; onElegir: (lat: number, lon: number) => void }) {
  const ref = useRef<HTMLDivElement>(null);
  const cb = useRef(onElegir);
  cb.current = onElegir;
  useBaseMap(ref, {
    center: [Number.isFinite(lon) ? lon : SANTA_CRUZ_CENTER.lon, Number.isFinite(lat) ? lat : SANTA_CRUZ_CENTER.lat],
    zoom: 14,
    theme: "dark",
    onClick: (pt) => cb.current(Number(pt.lat.toFixed(6)), Number(pt.lon.toFixed(6))),
  });
  return (
    <div className="grid gap-1">
      <p className={`m-0 text-xs ${sala.muted}`}>Tocá el mapa para fijar la ubicación exacta del punto.</p>
      <div ref={ref} className="h-[220px] w-full overflow-hidden rounded-lg border border-white/15" aria-label="Mapa para ubicar el servicio" />
    </div>
  );
}
