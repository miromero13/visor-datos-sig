import { ExternalLink } from "lucide-react";
import { COLOR_CATEGORIA, COLOR_SIN_CATEGORIA, enlaceOficial, type IncidentePublico } from "@/Application/Services/alertaPublic";
import { fechaHora } from "@/Application/Services/alertaRutas";

interface PublicIncidentListProps {
  items: IncidentePublico[];
  nombresCategoria: Record<string, string>;
  seleccionado: string | null;
  onSeleccionar: (id: string) => void;
  oscuro?: boolean;
}

/** Validated and derived incidents of the visible area; a derived one says "Derivado a <entidad>" with its official link (V23). */
export function PublicIncidentList({ items, nombresCategoria, seleccionado, onSeleccionar, oscuro = false }: PublicIncidentListProps) {
  const muted = oscuro ? "text-[#b2c0ce]" : "text-slate-500";
  return (
    <ul aria-label="Incidentes en el área visible" className="m-0 grid list-none gap-2 p-0">
      {items.map((item) => {
        const enlace = enlaceOficial(item.derivadoA?.canalOficialUrl);
        const activo = item.id === seleccionado;
        return (
          <li
            key={item.id}
            aria-current={activo ? "true" : undefined}
            className={`rounded-xl border p-3 ${oscuro ? "border-white/10 bg-[#12273b]" : "border-slate-200 bg-white"} ${activo ? (oscuro ? "ring-2 ring-[#ffd166]" : "ring-2 ring-blue-600") : ""}`}
          >
            <button type="button" className="flex w-full items-start gap-2 text-left" onClick={() => onSeleccionar(item.id)}>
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
                  <a href={enlace} target="_blank" rel="noopener noreferrer" className={`inline-flex items-center gap-1 underline ${oscuro ? "text-[#7cc4ff]" : "text-blue-700"}`}>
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
