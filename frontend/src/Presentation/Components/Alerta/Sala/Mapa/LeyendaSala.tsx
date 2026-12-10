import type { CapaPanelSala } from "@/Infrastructure/Maps/alertaLayers";
import {
  COLOR_EJECUCION, COLOR_ORDEN_ABIERTA, COLOR_ORDEN_OBSERVADA, COLOR_SALA_ACENTO, COLOR_SALA_BLOQUEO, COLOR_SALA_PENALIZACION, COLOR_SALA_TRAMO_PROPUESTO,
} from "@/Infrastructure/Maps/alertaLayers";
import { COLORES_SIMBOLO } from "@/Infrastructure/Maps/salaSimbolos";

interface LeyendaSalaProps {
  visibles: Partial<Record<CapaPanelSala, boolean>>;
  /** Crews, orders and execution points are for reviewers only. */
  revisa: boolean;
  /** While the timeline replays, reports are the grey ones of that moment. */
  enVivo: boolean;
  conLineaTiempo: boolean;
}

const chip = "flex items-center gap-2";
const marca = (color: string) => <i aria-hidden="true" className="inline-block h-1.5 w-3.5 rounded-sm" style={{ background: color }} />;
const SUSCEPTIBILIDAD: Array<[string, string]> = [["muy baja", "#22c55e"], ["baja", "#84cc16"], ["media", "#eab308"], ["alta", "#f97316"], ["muy alta", "#dc2626"]];
const MINUTOS: Array<[string, string]> = [["≤5", "#16a34a"], ["≤10", "#65a30d"], ["≤15", "#eab308"], ["≤25", "#f97316"], [">25", "#dc2626"]];

/**
 * Legend of the active layers (design 01 `.legend`, T58): one chip per layer that is on, with the real symbols and colours
 * of the Sala map (shapes by type, restrictions, crews, analysis classes). No demo text.
 */
export function LeyendaSala({ visibles, revisa, enVivo, conLineaTiempo }: LeyendaSalaProps) {
  const reportes = visibles.reportes !== false;
  const restricciones = visibles.restricciones !== false;
  const cuadrillas = revisa && visibles.cuadrillas !== false;
  return (
    <ul aria-label="Leyenda del mapa"
      className={
        `pointer-events-none absolute left-[392px] z-[9] m-0 hidden max-w-[680px] list-none flex-wrap gap-1.5 p-0 text-[11.5px] lg:flex ${conLineaTiempo ? "bottom-[140px]" : "bottom-4"} ` +
        "[&>li]:pointer-events-auto [&>li]:rounded-full [&>li]:border [&>li]:border-[var(--a-borde)] [&>li]:bg-[var(--a-vidrio)] [&>li]:px-2.5 [&>li]:py-1 [&>li]:text-[var(--a-texto)]"
      }>
      {reportes && !enVivo && (
        <li className={chip}><span aria-hidden="true" className="size-2.5 rounded-full" style={{ background: COLORES_SIMBOLO.cerrado.relleno }} />Reporte en ese momento</li>
      )}
      {reportes && enVivo && (
        <>
          <li className={chip}><span aria-hidden="true" className="size-2.5 rounded-full border-[1.6px]" style={{ borderColor: COLOR_SALA_ACENTO }} />Pendiente</li>
          <li className={chip}><span aria-hidden="true" className="size-2.5 rounded-full" style={{ background: COLORES_SIMBOLO.validado.relleno }} />Validado</li>
          <li className={chip}><span aria-hidden="true" className="size-2.5 rounded-full" style={{ background: COLORES_SIMBOLO.derivado.relleno }} />Derivado</li>
        </>
      )}
      {reportes && <li className={chip}>○ anegada □ sumidero ◇ canal △ bloqueada</li>}
      {restricciones && (
        <>
          <li className={chip}><span aria-hidden="true" className="h-1 w-4 rounded" style={{ background: COLOR_SALA_BLOQUEO }} />Tramo bloqueado</li>
          <li className={chip}><span aria-hidden="true" className="h-0 w-4 border-t-4 border-dashed" style={{ borderColor: COLOR_SALA_PENALIZACION }} />Tramo penalizado</li>
        </>
      )}
      {enVivo && <li className={chip}><span aria-hidden="true" className="h-0 w-4 border-t-2 border-dashed" style={{ borderColor: COLOR_SALA_TRAMO_PROPUESTO }} />Tramo sugerido o elegido</li>}
      {cuadrillas && enVivo && (
        <>
          <li className={chip}><span aria-hidden="true" className="size-2.5 rounded-full border-[1.8px] border-[#0d1116] bg-[#e7edf3]" />Cuadrilla en turno</li>
          <li className={chip}><span aria-hidden="true" className="size-2.5 rounded-full border-[1.8px] border-dashed border-[#a2afbc] bg-[#0d1116]" />Cuadrilla sin conexión</li>
          <li className={chip}><span aria-hidden="true" className="size-3 rounded-full border-[3px]" style={{ borderColor: COLOR_ORDEN_ABIERTA }} />Orden de cuadrilla abierta</li>
          <li className={chip}><span aria-hidden="true" className="size-3 rounded-full border-[3px]" style={{ borderColor: COLOR_ORDEN_OBSERVADA }} />Orden observada: necesita atención</li>
          <li className={chip}><span aria-hidden="true" className="size-2.5 rounded-full border-2 border-[var(--a-fondo)]" style={{ background: COLOR_EJECUCION }} />Punto GPS de una ejecución</li>
        </>
      )}
      {visibles.susceptibilidad && <li className={chip}>Índice por tramo {SUSCEPTIBILIDAD.map(([t, c]) => <span key={t} className={chip}>{marca(c)}{t}</span>)}</li>}
      {visibles.concentracion && <li className={chip}>Gi* <span className={chip}>{marca("#ef4444")}concentración alta</span><span className={chip}>{marca("#3b82f6")}baja</span></li>}
      {visibles.accesibilidad && <li className={chip}>Minutos a hospital {MINUTOS.map(([t, c]) => <span key={t} className={chip}>{marca(c)}{t}</span>)}</li>}
    </ul>
  );
}
