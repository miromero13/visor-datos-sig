import { useEffect, useState } from "react";
import { CloudRain } from "lucide-react";
import { getAlertaLluvia, textoLluvia, textoNivel, textoUmbral, type AlertaLluvia } from "@/Application/Services/alertaClima";
import { fechaHora } from "@/Application/Services/alertaRutas";

const ACTIVOS = ["Amarilla", "Naranja", "Roja"];
const COLOR_NIVEL: Record<string, string> = { Amarilla: "#f5c518", Naranja: "#ff8a3d", Roja: "#ff4d4d" };

/**
 * Public rain alert of `/` and `/feria` (T34, E9.4, D8): level, observed and forecast rain, the calibrated threshold with
 * its source, Open-Meteo as source with the forecast date (Santa Cruz time) and its attribution. `SinUmbralCalibrado`
 * and `SinDatos` are shown as the API gives them; nothing is computed or invented here.
 */
export function AlertaLluviaAviso({ oscuro = false }: { oscuro?: boolean }) {
  const [alerta, setAlerta] = useState<AlertaLluvia | null>(null);
  const [error, setError] = useState("");

  useEffect(() => {
    const controller = new AbortController();
    getAlertaLluvia(controller.signal)
      .then((data) => { setAlerta(data); setError(""); })
      .catch((cause) => { if (!controller.signal.aborted) setError(cause instanceof Error ? cause.message : "No pudimos cargar la alerta de lluvia."); });
    return () => controller.abort();
  }, []);

  const activa = alerta ? alerta.alertaActiva && ACTIVOS.includes(alerta.nivel) : false;
  const muted = oscuro ? "text-[#b2c0ce]" : "text-slate-600";
  const fondo = oscuro ? "bg-[#12273b]" : activa ? "border border-amber-300 bg-amber-50" : "border border-slate-200 bg-slate-50";
  const lluvia = alerta ? textoLluvia(alerta) : null;
  const umbral = alerta ? textoUmbral(alerta) : null;
  const fecha = alerta ? fechaHora(alerta.fechaPronostico) : null;

  return (
    <section aria-labelledby="alerta-lluvia-titulo" className={`grid gap-1.5 rounded-xl p-3 text-sm ${fondo}`}>
      <h2 id="alerta-lluvia-titulo" className="m-0 flex items-center gap-2 text-base font-semibold">
        <CloudRain size={17} aria-hidden="true" /> Alerta de lluvia
      </h2>
      {!alerta && !error && <p role="status" className={`m-0 ${muted}`}>Cargando alerta de lluvia…</p>}
      {error && <p role="alert" className={`m-0 ${oscuro ? "text-[#ffb3b3]" : "text-red-700"}`}>{error}</p>}
      {alerta && (
        <>
          <p className="m-0 flex items-center gap-2 font-semibold">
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
            <p className={`m-0 text-xs font-medium ${oscuro ? "text-[#ffd166]" : "text-amber-800"}`}>Los datos de Open-Meteo pueden estar desactualizados.</p>
          )}
          <p className={`m-0 text-xs ${muted}`}>Aplica solo a anegamientos (Agua y drenaje). {alerta.atribucion}</p>
        </>
      )}
    </section>
  );
}
