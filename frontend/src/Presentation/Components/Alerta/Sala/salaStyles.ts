import { ui } from "../temaAlerta";

/**
 * Design 01 (Sala de situación) as Tailwind classes on the theme variables of `estiloTema` (set on the Sala root), so
 * every Sala component follows the light/dark toggle; text never sits on a texture.
 */
export const sala = {
  panel: ui.panel,
  muted: ui.tenue,
  dim: ui.debil,
  control: ui.control,
  primary: ui.primario,
  secondary: ui.secundario,
  danger: ui.peligro,
  label: ui.etiqueta,
  error: ui.error,
  /** Floating chrome over the full-bleed map (design 01 `.glass`); solid panel without blur when transparency is reduced. */
  glass: ui.vidrio,
  borde: "border-[var(--a-borde)]",
  bordeFuerte: "border-[var(--a-borde-fuerte)]",
  hover: ui.hover,
  texto: ui.texto,
  acento: ui.acento,
  /** Selected tab/chip: accent fill with its ink. */
  activo: "bg-[var(--a-acento)] text-[var(--a-tinta-acento)]",
  peligroTexto: "text-[var(--a-tinta-peligro)]",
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
