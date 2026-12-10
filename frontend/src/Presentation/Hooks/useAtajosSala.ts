import { useEffect, useRef } from "react";

/**
 * Handlers of the Sala keyboard shortcuts (T41c; T58). `vista` receives 1–4 (the Sala leaves them to the active report
 * card's duration); `enVivo` is G (back to live on the timeline).
 */
export interface AtajosSalaHandlers {
  siguiente(): void;
  anterior(): void;
  cerrar(): void;
  vista(n: 1 | 2 | 3 | 4): void;
  capas(): void;
  ayuda(): void;
  paleta(): void;
  enVivo?(): void;
}

function escribiendo(target: EventTarget | null): boolean {
  if (!(target instanceof Element)) return false;
  if (target.closest("input, textarea, select")) return true;
  const editable = target.closest("[contenteditable]");
  return editable !== null && editable.getAttribute("contenteditable") !== "false";
}

const hayDialogoAbierto = () => document.querySelector("dialog[open]") !== null;

/**
 * Global shortcuts of the Sala: J/K next/previous, Escape close, 1–4 view, L layers, ? help, ⌘K/Ctrl+K and / palette,
 * G live.
 * While typing in a field or with a dialog open only Escape and ⌘K/Ctrl+K work; other Ctrl/Meta/Alt combos are ignored.
 */
export function useAtajosSala(h: AtajosSalaHandlers, activo = true): void {
  const handlers = useRef(h);
  handlers.current = h;

  useEffect(() => {
    if (!activo) return;
    const alPresionar = (e: KeyboardEvent) => {
      const hs = handlers.current;
      if ((e.metaKey || e.ctrlKey) && !e.altKey && e.key.toLowerCase() === "k") {
        e.preventDefault();
        hs.paleta();
        return;
      }
      if (e.metaKey || e.ctrlKey || e.altKey) return;
      if (e.key === "Escape") {
        hs.cerrar();
        return;
      }
      if (escribiendo(e.target) || hayDialogoAbierto()) return;
      const k = e.key.toLowerCase();
      if (k === "j") hs.siguiente();
      else if (k === "k") hs.anterior();
      else if (k === "l") hs.capas();
      else if (k === "g") hs.enVivo?.();
      else if (k === "/") { e.preventDefault(); hs.paleta(); }
      else if (e.key === "?") hs.ayuda();
      else if (e.key === "1" || e.key === "2" || e.key === "3" || e.key === "4") hs.vista(Number(e.key) as 1 | 2 | 3 | 4);
    };
    window.addEventListener("keydown", alPresionar);
    return () => window.removeEventListener("keydown", alPresionar);
  }, [activo]);
}
