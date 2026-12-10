import { useRef, type KeyboardEvent } from "react";
import { bandeja } from "./Bandeja/bandejaEstilos";

export type PestanaBandeja = "pendientes" | "validados" | "duplicados";
export interface PestanaConContador { id: PestanaBandeja; etiqueta: string; n: number | null }

interface BandejaPestanasProps {
  pestanas: PestanaConContador[];
  activa: PestanaBandeja;
  onCambiar: (pestana: PestanaBandeja) => void;
  /** Id of the tab panel the tabs control. */
  panel: string;
}

/** Tabs of the «Bandeja de reportes» with their counters (design 01 `.tabs`); ← → move between them and keep the focus. */
export function BandejaPestanas({ pestanas, activa, onCambiar, panel }: BandejaPestanasProps) {
  const botones = useRef<Array<HTMLButtonElement | null>>([]);
  const alPresionar = (evento: KeyboardEvent<HTMLDivElement>) => {
    const tecla = evento.key;
    if (tecla !== "ArrowLeft" && tecla !== "ArrowRight") return;
    evento.preventDefault();
    const actual = Math.max(0, pestanas.findIndex((p) => p.id === activa));
    const siguiente = (actual + (tecla === "ArrowRight" ? 1 : -1) + pestanas.length) % pestanas.length;
    onCambiar(pestanas[siguiente].id);
    botones.current[siguiente]?.focus();
  };
  return (
    <div role="tablist" aria-label="Estado de los reportes" className={bandeja.pestanas} onKeyDown={alPresionar}>
      {pestanas.map((p, i) => (
        <button
          key={p.id}
          ref={(el) => { botones.current[i] = el; }}
          type="button"
          role="tab"
          id={`bandeja-pestana-${p.id}`}
          aria-selected={p.id === activa}
          aria-controls={panel}
          tabIndex={p.id === activa ? 0 : -1}
          className={bandeja.pestana}
          onClick={() => onCambiar(p.id)}
        >
          {p.etiqueta}
          {p.n !== null && <span className={bandeja.contador}>{p.n}</span>}
        </button>
      ))}
    </div>
  );
}
