import { useCallback, useSyncExternalStore } from "react";
import type { TemaAlerta } from "@/Presentation/Components/Alerta/temaAlerta";

/** Storage key shared by the public map, the Sala, the Mesa and the panel: one choice for every Alerta page. */
export const CLAVE_TEMA = "alerta-crucena.tema";

const oyentes = new Set<() => void>();

function guardado(): TemaAlerta | null {
  try {
    const valor = window.localStorage.getItem(CLAVE_TEMA);
    return valor === "dark" || valor === "light" ? valor : null;
  } catch {
    return null;
  }
}

/** Without a saved choice the system preference decides (`prefers-color-scheme`); dark when it is unknown. */
function delSistema(): TemaAlerta {
  if (typeof window.matchMedia !== "function") return "dark";
  return window.matchMedia("(prefers-color-scheme: light)").matches ? "light" : "dark";
}

function leer(): TemaAlerta {
  return guardado() ?? delSistema();
}

function suscribir(oyente: () => void) {
  oyentes.add(oyente);
  const alGuardar = (evento: StorageEvent) => { if (evento.key === CLAVE_TEMA) oyente(); };
  const consulta = typeof window.matchMedia === "function" ? window.matchMedia("(prefers-color-scheme: light)") : null;
  window.addEventListener("storage", alGuardar);
  consulta?.addEventListener?.("change", oyente);
  return () => {
    oyentes.delete(oyente);
    window.removeEventListener("storage", alGuardar);
    consulta?.removeEventListener?.("change", oyente);
  };
}

/** Sets and remembers the theme; every mounted consumer (and other tabs) updates. */
export function guardarTema(tema: TemaAlerta) {
  try {
    window.localStorage.setItem(CLAVE_TEMA, tema);
  } catch {
    /* private mode: the choice lasts while the page is open */
  }
  oyentes.forEach((oyente) => oyente());
}

/** Current Alerta theme and its setter. */
export function useTemaAlerta() {
  const tema = useSyncExternalStore(suscribir, leer, () => "dark" as TemaAlerta);
  const alternar = useCallback(() => guardarTema(leer() === "dark" ? "light" : "dark"), []);
  return { tema, setTema: guardarTema, alternar };
}
