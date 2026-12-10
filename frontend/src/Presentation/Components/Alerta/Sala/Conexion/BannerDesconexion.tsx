import { useEffect, useState } from "react";
import type { EstadoHub } from "@/Infrastructure/Realtime/operacionHub";
import { horaLaPaz } from "./horaLaPaz";
import { sala } from "../salaStyles";

interface BannerDesconexionProps {
  estado: EstadoHub;
  ultimoDato: Date | null;
  reintentando: boolean;
  onReintentar: () => void;
}

const hace = (desde: Date, ahora: Date) => {
  const minutos = Math.floor((ahora.getTime() - desde.getTime()) / 60_000);
  return minutos < 1 ? "hace menos de 1 min" : `hace ${minutos} min`;
};

/**
 * Banner while the Sala has no real-time connection (design 01 `.banner`, T54): since when the data may be stale and
 * «Reintentar ahora». Hidden while connected and during the very first connection (nothing shown yet can be stale).
 */
export function BannerDesconexion({ estado, ultimoDato, reintentando, onReintentar }: BannerDesconexionProps) {
  const visible = estado === "desconectado" || (estado === "reconectando" && ultimoDato !== null);
  const [ahora, setAhora] = useState(() => new Date());

  useEffect(() => {
    if (!visible) return;
    setAhora(new Date());
    const reloj = window.setInterval(() => setAhora(new Date()), 30_000);
    return () => window.clearInterval(reloj);
  }, [visible]);

  if (!visible) return null;
  const texto = ultimoDato
    ? `Sin conexión en tiempo real desde las ${horaLaPaz(ultimoDato)}. Lo que ves puede estar desactualizado (última actualización ${hace(ultimoDato, ahora)}). Validar se habilita al reconectar.`
    : "Sin conexión en tiempo real. Lo que ves puede estar desactualizado. Validar se habilita al reconectar.";

  return (
    <div role="alert" className="flex items-center gap-3 rounded-[10px] border border-[var(--a-aviso)]/50 bg-[color-mix(in_srgb,var(--a-aviso)_14%,var(--a-panel))] px-3.5 py-2.5 text-[13px] text-[var(--a-tinta-aviso)]">
      <p className="m-0 flex-1">{texto}</p>
      <button type="button" className={sala.secondary} onClick={onReintentar} disabled={reintentando} aria-busy={reintentando || undefined}>
        {reintentando ? "Reconectando…" : "Reintentar ahora"}
      </button>
    </div>
  );
}
