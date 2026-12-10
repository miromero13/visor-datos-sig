import type { TooltipTramoVisible } from "./useTooltipTramo";

/** Floating tooltip of the segment under the pointer (design 01 `.tip`, T54), 14 px below-right of the pointer. */
export function TooltipTramo({ tooltip }: { tooltip: TooltipTramoVisible | null }) {
  if (!tooltip) return null;
  const left = typeof window !== "undefined" ? Math.min(window.innerWidth - 300, tooltip.x + 14) : tooltip.x + 14;
  return (
    <div role="tooltip" style={{ left: `${Math.max(0, left)}px`, top: `${tooltip.y + 14}px` }}
      className="pointer-events-none fixed z-40 max-w-[280px] rounded-lg border border-[var(--a-borde-fuerte)] bg-[var(--a-panel)] px-2.5 py-[7px] text-xs text-[var(--a-texto)] shadow-[var(--a-sombra)]">
      <b>{tooltip.titulo}</b>
      {tooltip.detalle && <small className="block text-[var(--a-tenue)]">{tooltip.detalle}</small>}
      {tooltip.restriccion && <small className="block text-[var(--a-tinta-peligro)]">{tooltip.restriccion}</small>}
      {tooltip.pista && <small className="block text-[var(--a-tenue)]">{tooltip.pista}</small>}
    </div>
  );
}
