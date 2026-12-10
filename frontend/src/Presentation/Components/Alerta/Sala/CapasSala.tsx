import { useEffect, useRef } from "react";
import type { GrupoCapaSala } from "@/Infrastructure/Maps/alertaLayers";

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
      className="w-[340px] rounded-xl border border-white/10 bg-[rgba(15,19,25,0.86)] p-3 text-[#e7edf3] shadow-[0_20px_50px_rgba(0,0,0,0.45)] backdrop-blur-md">
      <h2 className="mx-1 mb-2 mt-0.5 text-[13px] font-semibold text-[#a2afbc]">Capas del mapa</h2>
      <div className="flex flex-col">
        {grupos.map((grupo) => {
          const visible = visibles[grupo];
          return (
            <button key={grupo} type="button" aria-pressed={visible} onClick={() => onCambiar(grupo, !visible)}
              className="flex items-start gap-2.5 rounded-lg p-2 text-left text-[13px] hover:bg-white/5 focus-visible:outline focus-visible:outline-2 focus-visible:outline-[#5fd4e6]">
              <i aria-hidden="true" className={`mt-0.5 inline-flex h-4 w-7 shrink-0 items-center rounded-full border p-0.5 transition-colors ${visible ? "border-[#5fd4e6] bg-[#5fd4e6]/30" : "border-white/20 bg-white/5"}`}>
                <b className={`block h-2.5 w-2.5 rounded-full transition-transform ${visible ? "translate-x-3 bg-[#5fd4e6]" : "bg-[#8794a1]"}`} />
              </i>
              <div className="flex-1"><span>{CAPAS[grupo].etiqueta}</span><small className="block text-[11.5px] text-[#a2afbc]">{CAPAS[grupo].descripcion}</small></div>
            </button>
          );
        })}
      </div>
    </div>
  );
}
