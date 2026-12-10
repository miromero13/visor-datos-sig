/**
 * Classes of the «Bandeja de reportes» copied from design 01 (`.tab`, `.card`, `.segopt`, `.choice`, `.qrow`, `.vrow`,
 * `.empty`, `.skel`…) on the theme variables of `estiloTema`, so light and dark keep working.
 */
export const bandeja = {
  pestanas: "flex gap-1 border-b border-[var(--a-borde)] px-2.5 pb-2.5",
  pestana:
    "flex h-8 flex-1 items-center justify-center gap-1.5 rounded-[7px] border border-transparent bg-transparent text-[12.5px] text-[var(--a-tenue)] " +
    "hover:text-[var(--a-texto)] aria-selected:border-[var(--a-borde-fuerte)] aria-selected:bg-[var(--a-hover)] aria-selected:text-[var(--a-texto)] [&[aria-selected=true]>span]:bg-[var(--a-acento)] [&[aria-selected=true]>span]:text-[var(--a-tinta-acento)]",
  contador: "rounded-full bg-[var(--a-hover)] px-1.5 py-px font-mono text-[11px] font-semibold",
  tarjeta: "p-3.5 text-sm",
  codigo: "font-mono text-[13px] font-bold text-[var(--a-acento)]",
  tipo: "font-semibold",
  hace: "ml-auto text-xs text-[var(--a-debil)]",
  donde: "mb-2 mt-1 text-[13px] text-[var(--a-texto)]",
  nota: "mb-2.5 mt-0 border-l-2 border-[var(--a-borde-fuerte)] pl-2.5 text-[13px] text-[var(--a-tenue)]",
  evidencia: "mb-2.5 flex items-center gap-2.5 text-xs text-[var(--a-tenue)]",
  duplicado:
    "mb-3 flex items-center gap-2.5 rounded-lg border border-[var(--a-aviso)]/30 bg-[var(--a-aviso)]/10 px-2.5 py-2 text-[12.5px]",
  rotulo: "mb-1.5 mt-2.5 flex items-center justify-between text-xs text-[var(--a-tenue)]",
  opcion:
    "flex cursor-pointer items-start gap-2 rounded-[7px] border border-[var(--a-borde)] px-2 py-[7px] text-[12.5px] hover:border-[var(--a-borde-fuerte)] [&_input]:mt-0.5 [&_input]:accent-[var(--a-acento)]",
  opcionDetalle: "block text-[var(--a-debil)]",
  pastilla: "ml-1 rounded-full border px-1.5 py-px text-[10.5px]",
  pastillaNivel: {
    alta: "border-[#ff8f6b]/50 text-[#ff8f6b]",
    media: "border-[#c9a25a]/50 text-[#c9a25a]",
    baja: "border-[var(--a-borde-fuerte)] text-[var(--a-tenue)]",
  } as Record<string, string>,
  campo:
    "h-8 w-full rounded-[7px] border border-[var(--a-borde-fuerte)] bg-[var(--a-control)] px-2.5 text-[12.5px] text-[var(--a-texto)] placeholder:text-[var(--a-debil)] focus:border-[var(--a-acento)] focus:outline-none",
  sugerencias: "m-0 mt-1 max-h-[140px] list-none overflow-auto rounded-[7px] border border-[var(--a-borde-fuerte)] bg-[var(--a-panel)] p-0",
  sugerencia: "flex cursor-pointer items-center justify-between px-2.5 py-1.5 text-[12.5px] hover:bg-[var(--a-acento)]/15 aria-selected:bg-[var(--a-acento)]/15",
  errorCampo: "mt-1.5 text-xs text-[var(--a-tinta-peligro)]",
  mensajeCampo: "mt-1 text-[11.5px] text-[var(--a-debil)]",
  separador: "my-3 h-px bg-[var(--a-borde)]",
  fila: "flex gap-1.5",
  filaVigencia: "grid grid-cols-[1fr_1fr_1fr_1.9fr] gap-1.5",
  eleccion:
    "flex h-[34px] flex-1 items-center justify-center gap-1.5 rounded-[7px] border border-[var(--a-borde-fuerte)] bg-transparent px-1.5 text-[12.5px] text-[var(--a-tenue)] " +
    "hover:bg-[var(--a-hover)] disabled:cursor-not-allowed disabled:opacity-45 aria-pressed:border-[var(--a-texto)] aria-pressed:bg-[var(--a-hover)] aria-pressed:text-[var(--a-texto)]",
  eleccionBloqueo: "aria-pressed:!border-[var(--a-peligro)] aria-pressed:!bg-[var(--a-peligro)]/10 aria-pressed:!text-[var(--a-tinta-peligro)]",
  eleccionPenal: "aria-pressed:!border-[var(--a-aviso)] aria-pressed:!bg-[var(--a-aviso)]/10 aria-pressed:!text-[var(--a-tinta-aviso)]",
  hasta: "text-xs text-[var(--a-tenue)]",
  decidir: "mt-3.5 flex gap-1.5 [&>button]:flex-1 [&>button]:justify-center",
  boton:
    "inline-flex h-9 items-center gap-2 whitespace-nowrap rounded-lg border border-[var(--a-borde-fuerte)] bg-[var(--a-hover)] px-3 text-[13px] text-[var(--a-texto)] hover:bg-[var(--a-borde)] active:translate-y-px aria-busy:cursor-progress aria-busy:opacity-70",
  botonPrimario:
    "inline-flex h-9 items-center gap-2 whitespace-nowrap rounded-lg border border-transparent bg-[var(--a-acento)] px-3 text-[13px] font-semibold text-[var(--a-tinta-acento)] hover:bg-[var(--a-acento-hover)] active:translate-y-px aria-busy:cursor-progress aria-busy:opacity-70",
  botonPeligro:
    "inline-flex h-9 items-center gap-2 whitespace-nowrap rounded-lg border border-[var(--a-peligro)]/40 bg-[var(--a-hover)] px-3 text-[13px] text-[var(--a-tinta-peligro)] hover:bg-[var(--a-borde)] active:translate-y-px",
  tecla: "rounded border border-[var(--a-borde-fuerte)] bg-[var(--a-hover)] px-1 py-0.5 font-mono text-[10px] font-semibold leading-none text-[var(--a-tenue)]",
  teclaPrimaria: "rounded border border-[var(--a-tinta-acento)]/30 px-1 py-0.5 font-mono text-[10px] font-semibold leading-none text-[var(--a-tinta-acento)]",
  errorEnLinea: "mt-3 rounded-lg border border-[var(--a-peligro)]/45 bg-[var(--a-peligro)]/10 p-2.5 text-[12.5px] text-[var(--a-tinta-peligro)] [&_p]:m-0 [&_p]:mb-2",
  motivos: "mt-2.5 flex flex-wrap gap-1.5 rounded-lg border border-[var(--a-borde-fuerte)] p-2.5",
  cola: "border-t border-[var(--a-borde)] px-1.5 pb-2.5 pt-2",
  colaTitulo: "mx-2 mb-1.5 mt-1 text-xs font-semibold text-[var(--a-tenue)]",
  colaFila:
    "flex w-full items-center gap-2.5 rounded-[7px] border-0 bg-transparent px-2 py-[7px] text-left text-[12.5px] hover:bg-[var(--a-hover)] aria-[current=true]:bg-[var(--a-acento)]/15",
  filaValidada: "grid grid-cols-[1fr_auto] gap-x-2.5 gap-y-0.5 border-b border-[var(--a-borde)] px-3.5 py-2.5 text-[12.5px]",
  meta: "text-xs text-[var(--a-tenue)]",
  etiqueta: "ml-1.5 rounded-full px-[7px] py-px text-[10.5px] font-semibold",
  etiquetaBloqueo: "bg-[var(--a-peligro)]/15 text-[var(--a-tinta-peligro)]",
  etiquetaPenal: "bg-[var(--a-aviso)]/15 text-[var(--a-tinta-aviso)]",
  vacio: "px-5 py-7 text-left [&_h3]:m-0 [&_h3]:mb-1.5 [&_h3]:text-[15px] [&_h3]:font-semibold [&_p]:m-0 [&_p]:mb-3.5 [&_p]:text-[13px] [&_p]:text-[var(--a-tenue)]",
  esqueleto:
    "mx-3.5 my-2 h-3.5 rounded-md bg-[linear-gradient(90deg,var(--a-control)_0,var(--a-hover)_50%,var(--a-control)_100%)] bg-[length:200%_100%] motion-safe:animate-pulse",
};
