import { useEffect, useRef } from "react";

/** Handlers of the active report card shortcuts (design 01): V validate, R reject, F merge, B / P restriction, 1–4 duration. */
export interface AtajosBandejaHandlers {
  validar(): void;
  rechazar(): void;
  fusionar(): void;
  restriccion(tipo: "Bloqueo" | "Penalizacion"): void;
  vigencia(indice: 0 | 1 | 2 | 3): void;
}

/** A text field has the focus (a checkbox or a button does not count, as in the artboard). */
function escribiendo(target: EventTarget | null): boolean {
  if (!(target instanceof Element)) return false;
  const campo = target.closest("input, textarea, select");
  if (campo instanceof HTMLInputElement) return !["checkbox", "radio", "button", "range"].includes(campo.type);
  if (campo) return true;
  const editable = target.closest("[contenteditable]");
  return editable !== null && editable.getAttribute("contenteditable") !== "false";
}

/**
 * Card shortcuts, only while `activo` (a reviewer on the «Pendientes» tab with a card open). J / K, L, ?, Esc and ⌘K stay
 * in `useAtajosSala`; the same rules apply: nothing while typing, with a dialog open or with Ctrl, Meta or Alt.
 */
export function useAtajosBandeja(h: AtajosBandejaHandlers, activo: boolean): void {
  const handlers = useRef(h);
  handlers.current = h;

  useEffect(() => {
    if (!activo) return;
    const alPresionar = (e: KeyboardEvent) => {
      if (e.defaultPrevented || e.metaKey || e.ctrlKey || e.altKey) return;
      if (escribiendo(e.target) || document.querySelector("dialog[open]")) return;
      const hs = handlers.current;
      const k = e.key.toLowerCase();
      if (k === "v") { e.preventDefault(); hs.validar(); }
      else if (k === "r") hs.rechazar();
      else if (k === "f") hs.fusionar();
      else if (k === "b") hs.restriccion("Bloqueo");
      else if (k === "p") hs.restriccion("Penalizacion");
      else if (k === "1" || k === "2" || k === "3" || k === "4") hs.vigencia((Number(k) - 1) as 0 | 1 | 2 | 3);
    };
    window.addEventListener("keydown", alPresionar);
    return () => window.removeEventListener("keydown", alPresionar);
  }, [activo]);
}
