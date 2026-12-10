import { useEffect, useRef } from "react";
import type { GrupoCapaSala } from "@/Infrastructure/Maps/alertaLayers";
import { sala } from "./salaStyles";

/** «Capas» popover of the Sala (design 01, T41c): one switch per map layer group. The parent positions it. */

const CAPAS: Record<GrupoCapaSala, { etiqueta: string; descripcion: string }> = {
  incidentes: { etiqueta: "Incidentes", descripcion: "Reportes por estado: pendiente, validado o derivado" },
  restricciones: { etiqueta: "Restricciones de ruteo", descripcion: "Tramos bloqueados (línea continua) y penalizados (punteada)" },
  ordenes: { etiqueta: "Órdenes de cuadrilla", descripcion: "Anillo en el incidente de cada orden asignada u observada" },
  ejecuciones: { etiqueta: "Puntos GPS de ejecuciones", descripcion: "Dónde registró la cuadrilla cada ejecución de la orden abierta" },
};

export function CapasSala({ abierta, onCerrar, visibles, onCambiar, grupos }: {
  abierta: boolean;
  onCerrar: () => void;
  visibles: Record<GrupoCapaSala, boolean>;
  onCambiar: (grupo: GrupoCapaSala, visible: boolean) => void;
  grupos: GrupoCapaSala[];
}) {
  const panel = useRef<HTMLDivElement>(null);
  const cerrar = useRef(onCerrar);
  cerrar.current = onCerrar;

  useEffect(() => {
    if (!abierta) return;
    const alPresionar = (e: KeyboardEvent) => { if (e.key === "Escape") cerrar.current(); };
    const alTocar = (e: PointerEvent) => { if (panel.current && e.target instanceof Node && !panel.current.contains(e.target)) cerrar.current(); };
    document.addEventListener("keydown", alPresionar);
    document.addEventListener("pointerdown", alTocar);
    return () => {
      document.removeEventListener("keydown", alPresionar);
      document.removeEventListener("pointerdown", alTocar);
    };
  }, [abierta]);

  if (!abierta) return null;
  return (
    <div ref={panel} role="dialog" aria-label="Capas del mapa"
      className={`${sala.glass} w-[340px] p-3 text-[var(--a-texto)]`}>
      <h2 className="mx-1 mb-2 mt-0.5 text-[13px] font-semibold text-[var(--a-tenue)]">Capas del mapa</h2>
      <div className="flex flex-col">
        {grupos.map((grupo) => {
          const visible = visibles[grupo];
          return (
            <button key={grupo} type="button" aria-pressed={visible} onClick={() => onCambiar(grupo, !visible)}
              className="flex items-start gap-2.5 rounded-lg p-2 text-left text-[13px] hover:bg-[var(--a-hover)] focus-visible:outline focus-visible:outline-2 focus-visible:outline-[var(--a-acento)]">
              <i aria-hidden="true" className={`mt-0.5 inline-flex h-4 w-7 shrink-0 items-center rounded-full border p-0.5 transition-colors ${visible ? "border-[var(--a-acento)] bg-[var(--a-acento)]/30" : "border-[var(--a-borde-fuerte)] bg-[var(--a-hover)]"}`}>
                <b className={`block h-2.5 w-2.5 rounded-full transition-transform ${visible ? "translate-x-3 bg-[var(--a-acento)]" : "bg-[var(--a-debil)]"}`} />
              </i>
              <div className="flex-1"><span>{CAPAS[grupo].etiqueta}</span><small className="block text-[11.5px] text-[var(--a-tenue)]">{CAPAS[grupo].descripcion}</small></div>
            </button>
          );
        })}
      </div>
    </div>
  );
}
