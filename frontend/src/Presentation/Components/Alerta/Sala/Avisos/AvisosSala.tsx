import type { Aviso } from "@/Presentation/Hooks/useAvisosSala";

/**
 * Stacked notices at the bottom center of the Sala (design 01 `.toasts`, T54), from `useAvisosSala`. A polite status
 * region; each notice may carry one action button (the slot for «Deshacer», D2).
 */
export function AvisosSala({ avisos, onAccion }: { avisos: Aviso[]; onAccion: (id: number) => void }) {
  return (
    <div role="status" aria-live="polite"
      className="pointer-events-none fixed bottom-[144px] left-1/2 z-30 flex -translate-x-1/2 flex-col items-center gap-2">
      {avisos.map((aviso) => (
        <div key={aviso.id}
          className="pointer-events-auto flex max-w-[620px] items-center gap-3 rounded-[10px] border border-[var(--a-borde-fuerte)] bg-[var(--a-panel)] py-2.5 pl-3.5 pr-3 text-[13px] text-[var(--a-texto)] shadow-[var(--a-sombra)]">
          <span>{aviso.mensaje}</span>
          {aviso.accion && (
            <button type="button" onClick={() => onAccion(aviso.id)}
              className="rounded-md px-1.5 py-1 font-semibold text-[var(--a-acento)] hover:bg-[var(--a-hover)] focus-visible:outline focus-visible:outline-2 focus-visible:outline-[var(--a-acento)]">
              {aviso.accion.etiqueta}
            </button>
          )}
        </div>
      ))}
    </div>
  );
}
