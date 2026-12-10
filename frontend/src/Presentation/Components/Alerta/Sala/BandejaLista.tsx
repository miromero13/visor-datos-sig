import { Camera } from "lucide-react";
import { textoLugar, type IncidenteEquipo } from "@/Application/Services/alertaEquipo";
import { bandeja } from "./Bandeja/bandejaEstilos";
import { hace } from "./Bandeja/bandejaFormato";

interface BandejaListaProps {
  items: IncidenteEquipo[];
  total: number;
  /** The report on the active card (or the open one): highlighted with `aria-current`. */
  actual: string | null;
  nuevos: string[];
  ahora: Date;
  onSeleccionar: (id: string) => void;
}

/** «En cola · N pendientes» (design 01 `.queue`): the inbox page in order, the current one highlighted, live arrivals marked «Nuevo». */
export function BandejaLista({ items, total, actual, nuevos, ahora, onSeleccionar }: BandejaListaProps) {
  return (
    <div className={bandeja.cola}>
      <h3 className={bandeja.colaTitulo}>En cola · {total === 1 ? "1 pendiente" : `${total} pendientes`}</h3>
      <ul aria-label="Bandeja de incidentes" className="m-0 list-none p-0">
        {items.map((item) => (
          <li key={item.id}>
            <button type="button" aria-current={item.id === actual ? "true" : undefined} onClick={() => onSeleccionar(item.id)} className={bandeja.colaFila}>
              <span className="font-mono text-xs font-bold text-[var(--a-acento)]">{item.codigoSeguimiento}</span>
              {nuevos.includes(item.id) && <span className="rounded bg-[var(--a-acento)] px-1.5 text-[11px] font-semibold text-[var(--a-tinta-acento)]">Nuevo</span>}
              <span className="flex-1 truncate text-[var(--a-tenue)]">
                {(() => {
                  const lugar = textoLugar(item.calle, item.barrio);
                  return lugar ? `${item.tipo ?? "Incidente"} · ${lugar}` : (item.tipo ?? "Incidente");
                })()}
              </span>
              {item.tieneFoto && <Camera size={12} aria-label="Con foto" className="shrink-0 text-[var(--a-debil)]" />}
              <span className="shrink-0 text-[11.5px] text-[var(--a-debil)]">{hace(item.fechaReporte, ahora).replace(/^hace /, "")}</span>
            </button>
          </li>
        ))}
      </ul>
    </div>
  );
}
