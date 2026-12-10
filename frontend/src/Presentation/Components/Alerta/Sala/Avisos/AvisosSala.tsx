import type { Aviso } from "@/Presentation/Hooks/useAvisosSala";

/**
 * Stacked notices at the bottom center of the Sala (design 01 `.toasts`, T54), from `useAvisosSala`. A polite status
 * region; each notice may carry one action button (the slot for «Deshacer», D2). With `onCerrar`, a notice with an action
 * can be closed at once («Cerrar aviso»): a delayed send then leaves without waiting the 8 s (T58).
 */
export function AvisosSala({ avisos, onAccion, onCerrar }: { avisos: Aviso[]; onAccion: (id: number) => void; onCerrar?: (id: number) => void }) {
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
          {aviso.accion && onCerrar && (
            <button type="button" aria-label="Cerrar aviso" onClick={() => onCerrar(aviso.id)}
              className="grid size-7 place-items-center rounded-md text-[var(--a-tenue)] hover:bg-[var(--a-hover)] hover:text-[var(--a-texto)] focus-visible:outline focus-visible:outline-2 focus-visible:outline-[var(--a-acento)]">
              <span aria-hidden="true" className="text-base leading-none">×</span>
            </button>
          )}
        </div>
      ))}
    </div>
  );
}
