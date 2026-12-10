/** Dark palette of design 01 (Sala de situación) as Tailwind classes; text never sits on a texture. */
export const sala = {
  panel: "rounded-xl border border-white/10 bg-[#11161d]",
  muted: "text-[#a2afbc]",
  dim: "text-[#8794a1]",
  control: "h-9 w-full rounded-lg border border-white/15 bg-[#18202a] px-2 text-sm text-[#e7edf3] focus:border-[#5fd4e6] focus:outline-none",
  primary: "inline-flex h-9 items-center justify-center gap-2 rounded-lg bg-[#5fd4e6] px-4 text-sm font-semibold text-[#06222a] hover:bg-[#8be3f0] disabled:opacity-50",
  secondary: "inline-flex h-9 items-center justify-center gap-2 rounded-lg border border-white/15 bg-transparent px-3 text-sm font-medium text-[#e7edf3] hover:bg-white/5 disabled:opacity-50",
  danger: "inline-flex h-9 items-center justify-center gap-2 rounded-lg border border-[#ff6b6b]/60 bg-transparent px-3 text-sm font-medium text-[#ffb3b3] hover:bg-[#ff6b6b]/10 disabled:opacity-50",
  label: "text-xs font-semibold uppercase tracking-wide text-[#8e9cab]",
  error: "m-0 text-sm text-[#ffb3b3]",
  /** Floating chrome over the full-bleed map (design 01 `.glass`); solid `#11161d` without blur when transparency is reduced. */
  glass:
    "rounded-xl border border-white/10 bg-[rgba(15,19,25,0.86)] shadow-[inset_0_1px_0_rgba(255,255,255,0.05),0_20px_50px_rgba(0,0,0,0.45)] backdrop-blur-[14px] backdrop-saturate-[1.4] " +
    "[@media(prefers-reduced-transparency:reduce)]:bg-[#11161d] [@media(prefers-reduced-transparency:reduce)]:backdrop-blur-none [@media(prefers-reduced-transparency:reduce)]:backdrop-saturate-100",
};

export const COLOR_ESTADO: Record<string, string> = {
  Pendiente: "#f5b04a",
  Validado: "#5fd4e6",
  Derivado: "#b28dff",
  Resuelto: "#62d69e",
  Expirado: "#8794a1",
  Rechazado: "#8794a1",
  Fusionado: "#8794a1",
};
