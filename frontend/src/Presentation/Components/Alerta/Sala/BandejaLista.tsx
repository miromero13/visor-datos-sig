import { Camera } from "lucide-react";
import type { IncidenteEquipo } from "@/Application/Services/alertaEquipo";
import { fechaHora } from "@/Application/Services/alertaRutas";
import { COLOR_ESTADO, sala } from "./salaStyles";

interface BandejaListaProps {
  items: IncidenteEquipo[];
  seleccionado: string | null;
  nuevos: string[];
  onSeleccionar: (id: string) => void;
}

/** Inbox items, newest first; the ones that arrived live are marked "Nuevo". */
export function BandejaLista({ items, seleccionado, nuevos, onSeleccionar }: BandejaListaProps) {
  return (
    <ul aria-label="Bandeja de incidentes" className="m-0 grid list-none gap-1.5 p-0">
      {items.map((item) => (
        <li key={item.id}>
          <button
            type="button"
            aria-current={item.id === seleccionado ? "true" : undefined}
            onClick={() => onSeleccionar(item.id)}
            className="grid w-full gap-0.5 rounded-lg border border-[var(--a-borde)] bg-[var(--a-control)] p-2.5 text-left text-sm hover:border-[var(--a-tenue)] aria-[current=true]:border-[var(--a-acento)]"
          >
            <span className="flex items-center justify-between gap-2">
              <span className="font-semibold">{item.tipo ?? "Incidente"}</span>
              <span className="flex items-center gap-1.5 text-xs">
                {nuevos.includes(item.id) && <span className="rounded bg-[var(--a-acento)] px-1.5 font-semibold text-[var(--a-tinta-acento)]">Nuevo</span>}
                <span className="rounded px-1.5 font-medium text-[#0a0d11]" style={{ background: COLOR_ESTADO[item.estado] ?? "#8794a1" }}>{item.estado}</span>
              </span>
            </span>
            <span className={`flex items-center gap-2 text-xs ${sala.muted}`}>
              <span className="font-mono">{item.codigoSeguimiento}</span>
              <span>{fechaHora(item.fechaReporte)}</span>
              {item.tieneFoto && <Camera size={12} aria-label="Con foto" />}
            </span>
          </button>
        </li>
      ))}
    </ul>
  );
}
