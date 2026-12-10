import { useEffect, useState } from "react";
import { getAlertaLluvia, textoLluvia, textoNivel, type AlertaLluvia } from "@/Application/Services/alertaClima";

const ISLA = "flex h-10 items-center gap-2.5 rounded-full px-3.5 text-[13px]";
const ISLA_ACTIVA = "border border-[rgba(245,176,74,0.45)] bg-[rgba(40,28,10,0.88)] text-[#ffe2b0]";
const ISLA_NEUTRA =
  "border border-white/10 bg-[rgba(15,19,25,0.86)] text-[#e7edf3] shadow-[0_20px_50px_rgba(0,0,0,0.45)] backdrop-blur-[14px] " +
  "[@media(prefers-reduced-transparency:reduce)]:bg-[#11161d] [@media(prefers-reduced-transparency:reduce)]:backdrop-blur-none";

/**
 * Rain island of the Sala top bar (design 01, T41a): the public rain state (`GET /api/public/clima/alerta`) as the API
 * gives it, read again when the Sala reloads (`version`). Amber only while the alert is active; no figure is invented.
 * With `onAbrir` (reviewers) it opens the Sala «Lluvia» view.
 */
export function LluviaIsla({ onAbrir, version }: { onAbrir?: () => void; version: number }) {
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
      <span className="font-semibold">{textoNivel(alerta.nivel)}</span>
      {lluvia && (
        <span className={`truncate rounded-full border px-2 py-0.5 text-[11px] ${activa ? "border-[rgba(245,176,74,0.35)] text-[#f0c98f]" : "border-white/15 text-[#a2afbc]"}`}>{lluvia}</span>
      )}
    </>
  );

  return (
    <div data-alerta-activa={String(activa)} className={`${ISLA} max-w-full ${activa ? ISLA_ACTIVA : ISLA_NEUTRA}`}>
      {contenido}
      {onAbrir && (
        <button
          type="button"
          onClick={onAbrir}
          className={`h-7 shrink-0 rounded-full px-3 text-[12.5px] font-semibold ${activa ? "bg-[rgba(245,176,74,0.18)] text-[#ffe2b0] hover:bg-[rgba(245,176,74,0.3)]" : "bg-white/5 text-[#e7edf3] hover:bg-white/10"}`}
        >
          Ver lluvia
        </button>
      )}
    </div>
  );
}
