import type { LineaTiempoSala as DatosLineaTiempo } from "@/Application/Services/alertaSala";
import { MINUTOS_LINEA_TIEMPO, barrasLineaTiempo, curvaLluvia } from "@/Presentation/Hooks/useLineaTiempo";
import { horaLaPaz } from "../Conexion/horaLaPaz";
import { sala } from "../salaStyles";

interface LineaTiempoSalaProps {
  datos: DatosLineaTiempo | null;
  error: string;
  minuto: number;
  enVivo: boolean;
  reproduciendo: boolean;
  onRepetir: () => void;
  onIrA: (minuto: number) => void;
  onEnVivo: () => void;
}

const ALTO = 44;
const kbd = "rounded border border-[var(--a-borde-fuerte)] bg-[var(--a-hover)] px-1.5 font-mono text-[11px] font-semibold";

/**
 * Bottom timeline of the Sala (design 01 `.scrubber`, plan phase 3; S30 C6; T58): reports per 10 min of the last 6 h, the
 * rain observed by Open-Meteo (dashed; hidden when there is none), the scrub, «Repetir 6 h» and «En vivo G». While not
 * live it says «Reproduciendo HH:MM · acciones en pausa».
 */
export function LineaTiempoSala({ datos, error, minuto, enVivo, reproduciendo, onRepetir, onIrA, onEnVivo }: LineaTiempoSalaProps) {
  const barras = datos ? barrasLineaTiempo(datos.cubetas, minuto) : [];
  const maximo = Math.max(4, ...barras.map((b) => b.reportes));
  const total = barras.reduce((suma, b) => suma + b.reportes, 0);
  const curva = datos ? curvaLluvia(datos) : [];
  const maxLluvia = Math.max(1, ...curva.map((p) => p.mm));
  const inicio = datos ? Date.parse(datos.desde) : 0;
  const hora = (min: number) => horaLaPaz(new Date(inicio + min * 60_000));
  const momento = datos ? hora(minuto) : "";
  const marcas = datos ? [0, 120, 240, MINUTOS_LINEA_TIEMPO].map(hora).join(" · ") : "";

  return (
    <section aria-label="Línea de tiempo de las últimas 6 horas"
      className={`${sala.glass} grid h-full grid-cols-[auto_1fr] grid-rows-[auto_1fr_auto] gap-x-3 gap-y-1 px-3.5 pb-2 pt-2.5`}>
      <div className="row-span-2 flex items-center gap-1.5">
        <button type="button" className={`${sala.secondary} h-[34px]`} disabled={!datos} onClick={onRepetir}>
          {reproduciendo ? <><span aria-hidden="true">❚❚ </span>Pausar</> : <><span aria-hidden="true">▶ </span>Repetir 6 h</>}
        </button>
        <button type="button" className={`${sala.primary} h-[34px] gap-1.5`} disabled={enVivo} onClick={onEnVivo}>
          En vivo <kbd className={kbd}>G</kbd>
        </button>
      </div>
      <div className="flex justify-between gap-3 whitespace-nowrap text-xs text-[var(--a-tenue)]">
        <span role="status">
          {error ? <span className="text-[var(--a-tinta-peligro)]">{error}</span>
            : !datos ? "Cargando la línea de tiempo…"
              : enVivo ? <><b className="font-semibold text-[var(--a-texto)]">En vivo</b> · reportes cada 10 min</>
                : <><b className="font-semibold text-[var(--a-tinta-aviso)]">{`Reproduciendo ${momento}`}</b> · acciones en pausa</>}
        </span>
        {datos && <span>{curva.length ? `${total} reportes · punteada: lluvia observada (Open-Meteo)` : `${total} reportes`}</span>}
      </div>
      <div className="relative h-11">
        <svg viewBox={`0 0 ${MINUTOS_LINEA_TIEMPO} ${ALTO}`} preserveAspectRatio="none" aria-hidden="true" className="absolute inset-0 h-full w-full">
          {barras.map((b, i) => {
            const alto = (b.reportes / maximo) * 38;
            return (
              <rect key={b.inicio} data-barra="" data-pasada={String(b.pasada)} x={i * 10 + 1} y={ALTO - alto} width={8} height={alto} rx={1.5}
                style={{ fill: b.pasada ? "color-mix(in srgb, var(--a-acento) 60%, var(--a-panel))" : "var(--a-borde-fuerte)" }} />
            );
          })}
          {curva.length > 0 && (
            <path data-curva-lluvia="" d={`M${curva.map((p) => `${p.x} ${40 - (p.mm / maxLluvia) * 34}`).join("L")}`}
              fill="none" stroke="#9fc7ff" strokeWidth={1.2} strokeDasharray="3 2" vectorEffect="non-scaling-stroke" />
          )}
        </svg>
        <input type="range" min={0} max={MINUTOS_LINEA_TIEMPO} step={1} value={minuto} disabled={!datos}
          aria-label="Momento a mostrar en el mapa" aria-valuetext={enVivo ? "En vivo" : `Reproduciendo ${momento}`}
          onChange={(e) => onIrA(Number(e.target.value))}
          className="peer absolute inset-0 m-0 h-full w-full cursor-ew-resize opacity-0" />
        <div aria-hidden="true" style={{ left: `calc(${(minuto / MINUTOS_LINEA_TIEMPO) * 100}% - 1px)` }}
          className="pointer-events-none absolute -bottom-0.5 -top-0.5 w-0.5 bg-[var(--a-acento)] after:absolute after:-left-[5px] after:-top-1 after:size-3 after:rounded-full after:border-2 after:border-[var(--a-fondo)] after:bg-[var(--a-acento)] after:content-[''] peer-focus-visible:after:shadow-[0_0_0_3px_var(--a-texto)]" />
      </div>
      <div className="col-span-2 flex justify-between gap-3 text-[11px] text-[var(--a-debil)]">
        <span className="font-mono">{marcas}</span>
        <span className="text-[var(--a-tenue)]">Datos: © OpenStreetMap contributors · reportes de Alerta Cruceña · lluvia: Open-Meteo</span>
      </div>
    </section>
  );
}
