import { ui } from "@/Presentation/Components/Alerta/temaAlerta";

/**
 * Interface classes of the Mesa de escenarios (design 02 on the floating Sala language). They read the Alerta theme
 * tokens (`--a-*`, set by `estiloTema` on the page root), so light and dark share one set of classes. Data colours
 * (hexagon classes, segment and route lines) live in the map layers, not here.
 */
export const mesa = {
  page: ui.pagina,
  /** Floating glass chrome over the full-bleed map. */
  glass: ui.vidrio,
  panel: "rounded-[10px] border border-[var(--a-borde)] bg-[var(--a-panel)] p-3",
  /** Row or card inside a panel. */
  item: "rounded-lg border border-[var(--a-borde)] bg-[var(--a-control)]",
  muted: ui.tenue,
  dim: ui.debil,
  label: ui.etiqueta,
  control: ui.control,
  primary: ui.primario,
  secondary: ui.secundario,
  link: "text-[var(--a-acento)] underline hover:text-[var(--a-acento-hover)]",
  tool: "inline-flex h-10 w-full items-center justify-start gap-2 rounded-lg border px-3 text-sm font-medium",
  toolOn: "border-[var(--a-acento)] bg-[var(--a-acento)] text-[var(--a-tinta-acento)]",
  toolOff: "border-[var(--a-borde-fuerte)] bg-transparent text-[var(--a-texto)] hover:bg-[var(--a-hover)]",
  tab: "rounded-md border px-2 py-1 text-xs font-medium",
  tabOn: "border-[var(--a-acento)] bg-[var(--a-acento)] text-[var(--a-tinta-acento)]",
  tabOff: "border-[var(--a-borde-fuerte)] bg-transparent text-[var(--a-texto)] hover:bg-[var(--a-hover)]",
  ok: "m-0 text-xs font-medium text-[var(--a-acento)]",
  error: ui.error,
  warn: "m-0 rounded-lg border border-[var(--a-aviso)] bg-[var(--a-hover)] p-2 text-sm text-[var(--a-tinta-aviso)]",
};
