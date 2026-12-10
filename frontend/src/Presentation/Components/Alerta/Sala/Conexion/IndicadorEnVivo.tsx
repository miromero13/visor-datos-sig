import { useEffect, useState } from "react";
import type { EstadoHub } from "@/Infrastructure/Realtime/operacionHub";
import { horaLaPaz } from "./horaLaPaz";

/**
 * Top bar live indicator (design 01 `.live`, T54): «En vivo · HH:MM:SS» with a ticking America/La_Paz clock while the hub
 * is connected; «Desconectado · datos de HH:MM» (amber dot) when it is not. No time is shown before the first connection.
 */
export function IndicadorEnVivo({ estado, ultimoDato }: { estado: EstadoHub; ultimoDato: Date | null }) {
  const [ahora, setAhora] = useState(() => new Date());
  const conectado = estado === "conectado";

  useEffect(() => {
    if (!conectado) return;
    setAhora(new Date());
    const reloj = window.setInterval(() => setAhora(new Date()), 1000);
    return () => window.clearInterval(reloj);
  }, [conectado]);

  const texto = conectado
    ? <>En vivo · <span className="font-mono tabular-nums">{horaLaPaz(ahora, true)}</span></>
    : ultimoDato
      ? <>Desconectado · datos de <span className="font-mono tabular-nums">{horaLaPaz(ultimoDato)}</span></>
      : estado === "reconectando" ? "Conectando…" : "Desconectado";

  return (
    <div role="status" data-estado={estado} className="flex items-center gap-2 text-xs text-[var(--a-tenue)]">
      <i aria-hidden="true" className={`size-2 rounded-full ${conectado ? "bg-[#62d69e] shadow-[0_0_0_3px_rgba(98,214,158,.18)]" : "bg-[var(--a-aviso)] shadow-[0_0_0_3px_rgba(245,176,74,.2)]"}`} />
      <span>{texto}</span>
    </div>
  );
}
