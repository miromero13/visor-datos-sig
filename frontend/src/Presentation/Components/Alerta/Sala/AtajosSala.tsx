import { useEffect, useRef, type KeyboardEvent, type SyntheticEvent } from "react";
import { sala } from "./salaStyles";

/**
 * Keyboard shortcuts help of the Sala (design 01, T41c; T58): exactly the shortcuts the Sala handles (`useAtajosSala`, the
 * active report card, the inbox tabs and the map). V, R, F, B, P, 1–4 and J / K pause while the timeline replays.
 */

const ATAJOS: Array<{ accion: string; teclas: string[]; separador?: string }> = [
  { accion: "Abrí la paleta de comandos", teclas: ["⌘K", "Ctrl K", "/"], separador: " / " },
  { accion: "Pasá al reporte siguiente / anterior", teclas: ["J", "K"], separador: " / " },
  { accion: "Validá el reporte actual", teclas: ["V"] },
  { accion: "Rechazá el reporte (elegí el motivo)", teclas: ["R"] },
  { accion: "Fusioná con el duplicado sugerido", teclas: ["F"] },
  { accion: "Elegí Bloqueo o Penalización", teclas: ["B", "P"], separador: " / " },
  { accion: "Elegí la vigencia: 2 h, 6 h, 12 h o al resolver", teclas: ["1", "4"], separador: " a " },
  { accion: "Cambiá de pestaña de la bandeja (con el foco en las pestañas)", teclas: ["←", "→"], separador: " / " },
  { accion: "Volvé a en vivo en la línea de tiempo", teclas: ["G"] },
  { accion: "Mostrá u ocultá las capas del mapa", teclas: ["L"] },
  { accion: "Mové el mapa (con el foco en el mapa)", teclas: ["← ↑ → ↓"] },
  { accion: "Acercá, alejá o volvé a Santa Cruz (con el foco en el mapa)", teclas: ["+", "−", "0"], separador: " / " },
  { accion: "Cerrá el detalle o el panel abierto", teclas: ["Esc"] },
  { accion: "Mirá esta ayuda", teclas: ["?"] },
];

const kbd = "rounded border border-[var(--a-borde-fuerte)] bg-[var(--a-hover)] px-1.5 py-0.5 font-mono text-[11px] font-semibold text-[var(--a-tenue)]";

export function AtajosSala({ abierta, onCerrar }: { abierta: boolean; onCerrar: () => void }) {
  const dialogo = useRef<HTMLDialogElement>(null);
  const abridor = useRef<HTMLElement | null>(null);

  useEffect(() => {
    const d = dialogo.current;
    if (!d) return;
    if (abierta && !d.open) {
      abridor.current = document.activeElement instanceof HTMLElement ? document.activeElement : null;
      d.showModal();
    } else if (!abierta && d.open) {
      d.close();
      abridor.current?.focus();
      abridor.current = null;
    }
  }, [abierta]);

  const alCancelar = (e: SyntheticEvent) => { e.preventDefault(); onCerrar(); };
  // Escape is handled here so the Sala's global Escape does not also close the open detail.
  const alPresionar = (e: KeyboardEvent) => { if (e.key === "Escape") { e.preventDefault(); e.stopPropagation(); onCerrar(); } };

  return (
    <dialog ref={dialogo} aria-labelledby="atajos-sala-titulo" onCancel={alCancelar} onKeyDown={alPresionar}
      onClick={(e) => { if (e.target === e.currentTarget) onCerrar(); }}
      className="mt-[90px] w-[560px] max-w-[calc(100vw-32px)] rounded-[14px] border border-[var(--a-borde-fuerte)] bg-[var(--a-panel)] p-[18px] text-[var(--a-texto)] shadow-[var(--a-sombra)] backdrop:bg-[rgba(4,6,9,0.6)]">
      <h2 id="atajos-sala-titulo" className="m-0 mb-1 text-[17px] font-semibold">Atajos de teclado</h2>
      <p className="m-0 mb-3 text-[13px] text-[var(--a-tenue)]">Funcionan cuando el foco no está en un campo de texto; Esc y ⌘K funcionan siempre.</p>
      <ul className="m-0 grid list-none grid-cols-1 gap-x-[18px] gap-y-1.5 p-0 text-[13px] sm:grid-cols-2">
        {ATAJOS.map((a) => (
          <li key={a.accion} className="flex items-center justify-between gap-2 border-b border-[var(--a-borde)] py-1">
            <span>{a.accion}</span>
            <span className="shrink-0">
              {a.teclas.map((t, i) => (
                <span key={t}>{i > 0 && a.separador}<kbd className={kbd}>{t}</kbd></span>
              ))}
            </span>
          </li>
        ))}
      </ul>
      <div className="mt-3.5 flex justify-end">
        <button type="button" className={sala.primary} onClick={onCerrar}>Cerrar</button>
      </div>
    </dialog>
  );
}
