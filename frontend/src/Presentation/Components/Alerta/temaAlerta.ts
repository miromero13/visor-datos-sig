import type { CSSProperties } from "react";
import type { MapTheme } from "@/Infrastructure/Maps/mapServer";

/** Light or dark interface of every Alerta Cruceña surface (public map, Sala, Mesa, panel). */
export type TemaAlerta = "dark" | "light";

/**
 * Colour tokens as CSS custom properties. The root of each Alerta page sets them with `estiloTema(tema)` and every
 * class below reads them, so one toggle restyles the whole page. Dark is design 01 (Sala de situación,
 * `design/system.md`); light keeps the same structure on white glass with an accent dark enough for 4.5:1 on white.
 */
const VARIABLES: Record<TemaAlerta, Record<string, string>> = {
  dark: {
    "--a-fondo": "#0a0d11",
    "--a-panel": "#11161d",
    "--a-vidrio": "rgba(15,19,25,0.86)",
    "--a-control": "#18202a",
    "--a-borde": "rgba(255,255,255,0.10)",
    "--a-borde-fuerte": "rgba(255,255,255,0.15)",
    "--a-texto": "#e7edf3",
    "--a-tenue": "#a2afbc",
    "--a-debil": "#8794a1",
    "--a-etiqueta": "#8e9cab",
    "--a-acento": "#5fd4e6",
    "--a-acento-hover": "#8be3f0",
    "--a-tinta-acento": "#06222a",
    "--a-peligro": "#ff6b6b",
    "--a-tinta-peligro": "#ffb3b3",
    "--a-aviso": "#f5b04a",
    "--a-tinta-aviso": "#ffe2b0",
    "--a-hover": "rgba(255,255,255,0.05)",
    "--a-sombra": "inset 0 1px 0 rgba(255,255,255,0.05), 0 20px 50px rgba(0,0,0,0.45)",
  },
  light: {
    "--a-fondo": "#eef2f6",
    "--a-panel": "#ffffff",
    "--a-vidrio": "rgba(255,255,255,0.90)",
    "--a-control": "#ffffff",
    "--a-borde": "rgba(15,23,42,0.10)",
    "--a-borde-fuerte": "rgba(15,23,42,0.20)",
    "--a-texto": "#0f172a",
    "--a-tenue": "#475569",
    "--a-debil": "#64748b",
    "--a-etiqueta": "#64748b",
    "--a-acento": "#0e7490",
    "--a-acento-hover": "#155e75",
    "--a-tinta-acento": "#ffffff",
    "--a-peligro": "#dc2626",
    "--a-tinta-peligro": "#b91c1c",
    "--a-aviso": "#b45309",
    "--a-tinta-aviso": "#78350f",
    "--a-hover": "rgba(15,23,42,0.05)",
    "--a-sombra": "inset 0 1px 0 rgba(255,255,255,0.6), 0 16px 40px rgba(15,23,42,0.18)",
  },
};

/** Inline style for the page root: the CSS variables of `tema` plus the matching `color-scheme` for native controls. */
export function estiloTema(tema: TemaAlerta): CSSProperties {
  return { ...VARIABLES[tema], colorScheme: tema } as CSSProperties;
}

/** Map server style for the interface theme: `dark.json` or `bright.json`, both self-hosted. */
export const estiloMapaDe = (tema: TemaAlerta): MapTheme => (tema === "dark" ? "dark" : "bright");

/** Theme-aware Tailwind classes shared by the Alerta surfaces (they need `estiloTema` on an ancestor). */
export const ui = {
  pagina: "bg-[var(--a-fondo)] text-[var(--a-texto)]",
  panel: "rounded-xl border border-[var(--a-borde)] bg-[var(--a-panel)]",
  /** Floating chrome over the full-bleed map; solid panel without blur when transparency is reduced. */
  vidrio:
    "rounded-xl border border-[var(--a-borde)] bg-[var(--a-vidrio)] shadow-[var(--a-sombra)] backdrop-blur-[14px] backdrop-saturate-[1.4] " +
    "[@media(prefers-reduced-transparency:reduce)]:bg-[var(--a-panel)] [@media(prefers-reduced-transparency:reduce)]:backdrop-blur-none [@media(prefers-reduced-transparency:reduce)]:backdrop-saturate-100",
  texto: "text-[var(--a-texto)]",
  tenue: "text-[var(--a-tenue)]",
  debil: "text-[var(--a-debil)]",
  acento: "text-[var(--a-acento)]",
  etiqueta: "text-xs font-semibold uppercase tracking-wide text-[var(--a-etiqueta)]",
  control:
    "h-9 w-full rounded-lg border border-[var(--a-borde-fuerte)] bg-[var(--a-control)] px-2 text-sm text-[var(--a-texto)] focus:border-[var(--a-acento)] focus:outline-none",
  primario:
    "inline-flex h-9 items-center justify-center gap-2 rounded-lg bg-[var(--a-acento)] px-4 text-sm font-semibold text-[var(--a-tinta-acento)] hover:bg-[var(--a-acento-hover)] disabled:opacity-50",
  secundario:
    "inline-flex h-9 items-center justify-center gap-2 rounded-lg border border-[var(--a-borde-fuerte)] bg-transparent px-3 text-sm font-medium text-[var(--a-texto)] hover:bg-[var(--a-hover)] disabled:opacity-50",
  peligro:
    "inline-flex h-9 items-center justify-center gap-2 rounded-lg border border-[var(--a-peligro)] bg-transparent px-3 text-sm font-medium text-[var(--a-tinta-peligro)] hover:bg-[var(--a-hover)] disabled:opacity-50",
  error: "m-0 text-sm text-[var(--a-tinta-peligro)]",
  borde: "border-[var(--a-borde)]",
  hover: "hover:bg-[var(--a-hover)]",
};
