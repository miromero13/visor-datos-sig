import { useEffect, useState } from "react";
import { getAlertaLluvia, textoLluvia, textoNivel, type AlertaLluvia } from "@/Application/Services/alertaClima";

const ISLA = "flex h-10 items-center gap-2.5 rounded-full px-3.5 text-[13px]";
/** Amber while the rain alert is active: aviso tint over the theme glass, ink of the theme (readable in light and dark). */
const ISLA_ACTIVA =
  "border border-[var(--a-aviso)]/50 bg-[color-mix(in_srgb,var(--a-aviso)_16%,var(--a-panel))] text-[var(--a-tinta-aviso)] shadow-[var(--a-sombra)]";
const ISLA_NEUTRA =
  "border border-[var(--a-borde)] bg-[var(--a-vidrio)] text-[var(--a-texto)] shadow-[var(--a-sombra)] backdrop-blur-[14px] " +
  "[@media(prefers-reduced-transparency:reduce)]:bg-[var(--a-panel)] [@media(prefers-reduced-transparency:reduce)]:backdrop-blur-none";

/**
 * Rain island of the Sala top bar (design 01, T41a): the public rain state (`GET /api/public/clima/alerta`) as the API
 * gives it, read again when the Sala reloads (`version`). Amber only while the alert is active; no figure is invented.
 * With `onAbrir` (reviewers) it opens the Sala «Lluvia» view. With `onVerPronostico` (T54, design 01 `#island-btn`) it is
 * the «Ver pronóstico» toggle of the hourly forecast popover instead.
 */
export function LluviaIsla({ onAbrir, version, onVerPronostico, pronosticoAbierto = false, idPronostico }: {
  onAbrir?: () => void;
  version: number;
  onVerPronostico?: () => void;
  pronosticoAbierto?: boolean;
  /** Id of the popover element, for `aria-controls`. */
  idPronostico?: string;
}) {
  const [alerta, setAlerta] = useState<AlertaLluvia | null>(null);
  const [error, setError] = useState(false);

  useEffect(() => {
    const controller = new AbortController();
    getAlertaLluvia(controller.signal)
      .then((data) => { setAlerta(data); setError(false); })
      .catch(() => { if (!controller.signal.aborted) setError(true); });
    return () => controller.abort();
  }, [version]);

  if (!alerta && !error) return null;
  const activa = !error && !!alerta?.alertaActiva;
  const lluvia = alerta && !error ? textoLluvia(alerta) : null;
  const contenido = error || !alerta ? (
    <span>Lluvia: sin datos ahora</span>
  ) : (
    <>
      <span className="shrink-0 whitespace-nowrap font-semibold">{textoNivel(alerta.nivel)}</span>
      {lluvia && (
        <span className={`truncate rounded-full border px-2 py-0.5 text-[11px] ${activa ? "border-[var(--a-aviso)]/40 text-[var(--a-tinta-aviso)]" : "border-[var(--a-borde-fuerte)] text-[var(--a-tenue)]"}`}>{lluvia}</span>
      )}
    </>
  );

  return (
    <div data-alerta-activa={String(activa)} className={`${ISLA} max-w-full ${activa ? ISLA_ACTIVA : ISLA_NEUTRA}`}>
      {contenido}
      {onVerPronostico ? (
        <button
          type="button"
          onClick={onVerPronostico}
          aria-expanded={pronosticoAbierto}
          aria-controls={idPronostico}
          className={`h-7 shrink-0 rounded-full px-3 text-[12.5px] font-semibold ${activa ? "bg-[var(--a-aviso)]/20 text-[var(--a-tinta-aviso)] hover:bg-[var(--a-aviso)]/30" : "bg-[var(--a-hover)] text-[var(--a-texto)] hover:bg-[var(--a-hover)]"}`}
        >
          Ver pronóstico
        </button>
      ) : onAbrir && (
        <button
          type="button"
          onClick={onAbrir}
          className={`h-7 shrink-0 rounded-full px-3 text-[12.5px] font-semibold ${activa ? "bg-[var(--a-aviso)]/20 text-[var(--a-tinta-aviso)] hover:bg-[var(--a-aviso)]/30" : "bg-[var(--a-hover)] text-[var(--a-texto)] hover:bg-[var(--a-hover)]"}`}
        >
          Ver lluvia
        </button>
      )}
    </div>
  );
}
