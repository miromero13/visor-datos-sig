import { useEffect, useId, useRef, useState } from "react";
import { barrasPronostico, getPronosticoLluvia, type PronosticoLluvia as Pronostico } from "@/Application/Services/alertaClima";
import { horaLaPaz } from "../Conexion/horaLaPaz";
import { sala } from "../salaStyles";

interface PronosticoLluviaProps {
  onCerrar: () => void;
  /** Opens «Órdenes preventivas» (Validador, Administrador); without it the button is not offered. */
  onRevisarOrdenes?: () => void;
  /** Changes when the Sala reloads (for example `AlertaLluviaActualizada`). */
  version?: number;
  /** Opens the prioritized list with its per-element orders in the Sala (D3: the former «Lluvia» tab). */
  onVerLista?: () => void;
}

type Estado = { estado: "cargando" } | { estado: "listo"; datos: Pronostico } | { estado: "error"; mensaje: string };
const mmTexto = (valor: number) => valor.toLocaleString("es-BO", { maximumFractionDigits: 1 });

/**
 * «Ver pronóstico» popover of the rain island (design 01 `.island-pop`, T54): one bar per hour of C4
 * (`GET /api/public/clima/pronostico`), observed hours dimmed, bars at or over the calibrated hourly threshold in amber
 * with its dashed line; without a calibrated threshold it says so and draws none.
 */
export function PronosticoLluvia({ onCerrar, onRevisarOrdenes, version = 0, onVerLista }: PronosticoLluviaProps) {
  const titulo = useId();
  const [estado, setEstado] = useState<Estado>({ estado: "cargando" });
  const [intento, setIntento] = useState(0);
  const cerrar = useRef(onCerrar);
  cerrar.current = onCerrar;

  useEffect(() => {
    const control = new AbortController();
    setEstado({ estado: "cargando" });
    getPronosticoLluvia(control.signal)
      .then((datos) => setEstado({ estado: "listo", datos }))
      .catch((error) => { if (!control.signal.aborted) setEstado({ estado: "error", mensaje: error instanceof Error ? error.message : "No pudimos cargar el pronóstico de lluvia." }); });
    return () => control.abort();
  }, [version, intento]);

  useEffect(() => {
    const alPresionar = (e: KeyboardEvent) => { if (e.key === "Escape") cerrar.current(); };
    document.addEventListener("keydown", alPresionar);
    return () => document.removeEventListener("keydown", alPresionar);
  }, []);

  const datos = estado.estado === "listo" ? estado.datos : null;
  const grafico = datos ? barrasPronostico(datos) : null;

  return (
    <section aria-labelledby={titulo} className={`${sala.glass} w-[460px] max-w-[calc(100vw-32px)] p-4 text-[var(--a-texto)]`}>
      <h2 id={titulo} className="m-0 mb-0.5 text-[15px] font-semibold">Pronóstico horario de lluvia</h2>
      {estado.estado === "cargando" && <p role="status" className={`m-0 text-[12.5px] ${sala.muted}`}>Cargando pronóstico…</p>}
      {estado.estado === "error" && (
        <div role="alert" className="mt-2 grid gap-2 rounded-lg border border-[var(--a-peligro)]/45 p-2.5 text-[12.5px] text-[var(--a-tinta-peligro)]">
          <p className="m-0">{estado.mensaje}</p>
          <button type="button" className={`${sala.secondary} justify-self-start`} onClick={() => setIntento((n) => n + 1)}>Reintentar</button>
        </div>
      )}
      {datos && grafico && (
        <>
          <p className={`m-0 mb-3 text-[12.5px] ${sala.muted}`}>
            {`Fuente ${datos.fuente} · actualizado a las ${horaLaPaz(new Date(datos.generadoEn))} · `}
            {datos.umbralMmHora === null ? "umbral sin calibrar" : `umbral ${mmTexto(datos.umbralMmHora)} mm/h`}
          </p>
          {grafico.barras.length === 0 ? (
            <p className={`m-0 text-[12.5px] ${sala.muted}`}>Todavía no hay lluvia horaria registrada de Open-Meteo.</p>
          ) : (
            <>
              <div aria-label="Precipitación por hora" className="relative flex h-24 items-end gap-1.5 border-b border-[var(--a-borde-fuerte)] pb-1">
                {grafico.barras.map((b) => (
                  <div key={b.hora} data-testid="barra-lluvia" data-sobre-umbral={String(b.sobreUmbral)} data-observada={String(b.observada)} title={b.texto}
                    style={{ height: `${b.altura}%` }}
                    className={`relative flex-1 rounded-t-[3px] ${b.sobreUmbral ? "bg-[#f5b04a]" : "bg-[#3c6f8c]"} ${b.observada ? "opacity-60" : ""}`}>
                    <span className="sr-only">{`${b.etiqueta}:00, ${mmTexto(b.mm)} milímetros ${b.observada ? "observados" : "previstos"}`}</span>
                  </div>
                ))}
                {grafico.umbralPorcentaje !== null && (
                  <div aria-hidden="true" className="absolute inset-x-0 border-t border-dashed border-[#ffd08a]" style={{ bottom: `${grafico.umbralPorcentaje}%` }}>
                    <span className="absolute -top-[17px] right-0 text-[10.5px] text-[#ffd08a]">{`umbral ${mmTexto(datos.umbralMmHora!)} mm/h`}</span>
                  </div>
                )}
              </div>
              <div aria-hidden="true" className="mt-1 flex gap-1.5 font-mono text-[11px] text-[var(--a-debil)]">
                {grafico.barras.map((b) => <span key={b.hora} className="flex-1 text-center">{b.etiqueta}</span>)}
              </div>
              <p className={`m-0 mt-1.5 text-[11.5px] ${sala.dim}`}>Barras tenues: lluvia observada; el resto, pronóstico.</p>
            </>
          )}
        </>
      )}
      {onRevisarOrdenes && (
        <>
          <p className={`my-3 text-[12.5px] ${sala.muted}`}>Con la alerta activa, el sistema prioriza sumideros y canales cerca de tramos con índice de susceptibilidad alto.</p>
          <div className="flex flex-wrap gap-2">
            <button type="button" className={sala.primary} onClick={onRevisarOrdenes}>Revisar órdenes preventivas</button>
            {onVerLista && <button type="button" className={sala.secondary} onClick={onVerLista}>Ver la lista priorizada</button>}
          </div>
        </>
      )}
    </section>
  );
}
