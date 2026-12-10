import { ExternalLink } from "lucide-react";
import { COLOR_CATEGORIA, COLOR_SIN_CATEGORIA, enlaceOficial, type IncidentePublico } from "@/Application/Services/alertaPublic";
import { fechaHora } from "@/Application/Services/alertaRutas";

interface PublicIncidentListProps {
  items: IncidentePublico[];
  nombresCategoria: Record<string, string>;
  seleccionado: string | null;
  onSeleccionar: (id: string) => void;
}

/** Validated and derived incidents of the visible area; a derived one says "Derivado a <entidad>" with its official link (V23). */
export function PublicIncidentList({ items, nombresCategoria, seleccionado, onSeleccionar }: PublicIncidentListProps) {
  const muted = "text-[var(--a-tenue)]";
  return (
    <ul aria-label="Incidentes en el área visible" className="m-0 grid list-none gap-2 p-0">
      {items.map((item) => {
        const enlace = enlaceOficial(item.derivadoA?.canalOficialUrl);
        const activo = item.id === seleccionado;
        return (
          <li
            key={item.id}
            aria-current={activo ? "true" : undefined}
            className={`rounded-xl border border-[var(--a-borde)] bg-[var(--a-panel)] p-3 text-[var(--a-texto)] ${activo ? "ring-2 ring-[var(--a-acento)]" : ""}`}
          >
            <button type="button" className="flex w-full items-start gap-2 rounded-lg text-left hover:bg-[var(--a-hover)]" onClick={() => onSeleccionar(item.id)}>
              <span aria-hidden="true" className="mt-1.5 size-2.5 shrink-0 rounded-full" style={{ background: COLOR_CATEGORIA[item.categoria ?? ""] ?? COLOR_SIN_CATEGORIA }} />
              <span className="grid gap-0.5">
                <span className="font-semibold">{item.tipo ?? "Incidente"}</span>
                <span className={`text-xs ${muted}`}>
                  {nombresCategoria[item.categoria ?? ""] ?? item.categoria ?? "Sin categoría"} · {item.vigenteHasta ? `Vigente hasta ${fechaHora(item.vigenteHasta)}` : "Hasta que se resuelva"}
                </span>
              </span>
            </button>
            {item.derivadoA && (
              <p className="m-0 mt-2 grid gap-1 pl-[18px] text-sm">
                <span className="font-medium">{item.derivadoA.etiqueta}</span>
                {enlace && (
                  <a href={enlace} target="_blank" rel="noopener noreferrer" className="inline-flex items-center gap-1 text-[var(--a-acento)] underline">
                    {item.derivadoA.canalOficialTexto || "Canal oficial"} <ExternalLink size={13} aria-hidden="true" />
                  </a>
                )}
                {!item.derivadoA.verificado && <span className={`text-xs ${muted}`}>Canal todavía sin verificar con una fuente oficial.</span>}
              </p>
            )}
          </li>
        );
      })}
    </ul>
  );
}
