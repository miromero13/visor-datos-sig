import { CloudRain } from "lucide-react";
import { textoLluvia, textoNivel, textoUmbral } from "@/Application/Services/alertaClima";
import { fechaHora } from "@/Application/Services/alertaRutas";
import type { EstadoAlertaLluvia } from "@/Presentation/Hooks/useAlertaLluvia";
import { COLOR_NIVEL, estaActiva } from "./nivelLluvia";

/**
 * Public rain alert of `/` (T34, E9.4, D8): level, observed and forecast rain, the calibrated threshold with
 * its source, Open-Meteo as source with the forecast date (Santa Cruz time) and its attribution. `SinUmbralCalibrado`
 * and `SinDatos` are shown as the API gives them; nothing is computed or invented here. `estado` comes from
 * `useAlertaLluvia`, shared with `AlertaLluviaCompacta` so the page reads the alert once.
 */
export function AlertaLluviaAviso({ estado: { alerta, error } }: { estado: EstadoAlertaLluvia }) {
  const activa = estaActiva(alerta);
  const muted = "text-[var(--a-tenue)]";
  const fondo = activa ? "border border-[var(--a-aviso)] bg-[var(--a-panel)]" : "border border-[var(--a-borde)] bg-[var(--a-panel)]";
  const lluvia = alerta ? textoLluvia(alerta) : null;
  const umbral = alerta ? textoUmbral(alerta) : null;
  const fecha = alerta ? fechaHora(alerta.fechaPronostico) : null;

  return (
    <section aria-labelledby="alerta-lluvia-titulo" className={`grid gap-1.5 rounded-xl p-3 text-sm text-[var(--a-texto)] ${fondo}`}>
      <h2 id="alerta-lluvia-titulo" className="m-0 flex items-center gap-2 text-base font-semibold">
        <CloudRain size={17} aria-hidden="true" /> Alerta de lluvia
      </h2>
      {!alerta && !error && <p role="status" className={`m-0 ${muted}`}>Cargando alerta de lluvia…</p>}
      {error && <p role="alert" className="m-0 text-[var(--a-tinta-peligro)]">{error}</p>}
      {alerta && (
        <>
          <p className={`m-0 flex items-center gap-2 font-semibold ${activa ? "text-[var(--a-tinta-aviso)]" : ""}`}>
            {COLOR_NIVEL[alerta.nivel] && <span aria-hidden="true" className="size-2.5 rounded-full" style={{ background: COLOR_NIVEL[alerta.nivel] }} />}
            <span>{textoNivel(alerta.nivel)}</span>
          </p>
          <p className="m-0">{alerta.mensaje}</p>
          {lluvia && <p className={`m-0 ${muted}`}>{lluvia}</p>}
          {umbral && <p className={`m-0 ${muted}`}>{umbral}</p>}
          <p className={`m-0 text-xs ${muted}`}>
            {fecha ? `Fuente: ${alerta.fuente} · pronóstico del ${fecha} (hora de Santa Cruz)` : `Fuente: ${alerta.fuente}`}
          </p>
          {alerta.desactualizado && alerta.nivel !== "SinDatos" && (
            <p className="m-0 text-xs font-medium text-[var(--a-tinta-aviso)]">Los datos de Open-Meteo pueden estar desactualizados.</p>
          )}
          <p className={`m-0 text-xs ${muted}`}>Aplica solo a anegamientos (Agua y drenaje). {alerta.atribucion}</p>
        </>
      )}
    </section>
  );
}
