import { useState } from "react";
import { sala } from "./salaStyles";
import type { EventoSala, GrupoEvento } from "@/Presentation/Hooks/useSala";
import type { EstadoConexion } from "@/Infrastructure/Realtime/operacionHub";

/** Chips of the feed, in the order of design 01 plus «Lluvia». */
const FILTROS: Array<{ valor: GrupoEvento | null; texto: string }> = [
  { valor: null, texto: "Todos" },
  { valor: "reportes", texto: "Reportes" },
  { valor: "restricciones", texto: "Restricciones" },
  { valor: "cuadrillas", texto: "Cuadrillas" },
  { valor: "lluvia", texto: "Lluvia" },
];
/** Marker of each group, from the Sala tokens (estado Pendiente, bloqueo, orden abierta, primary). */
const COLOR_GRUPO: Record<GrupoEvento, string> = { reportes: "#f5b04a", restricciones: "#ff6b6b", cuadrillas: "#62d69e", lluvia: "#5fd4e6" };

const hora = new Intl.DateTimeFormat("es-BO", { timeZone: "America/La_Paz", hour: "2-digit", minute: "2-digit", hourCycle: "h23" });
const formatoHora = (at: string) => hora.format(new Date(at));
const chip = "h-7 rounded-full border px-2 text-xs";

/**
 * «Eventos en vivo» of the Sala de situación (T41b): the hub events, newest first. With `conHistorial` (reviewers, T58) the
 * feed starts with the persisted events of the last 6 h (C5); otherwise with the events of this session. Pausing freezes the
 * list and counts what arrives until it is resumed.
 */
export function EventosEnVivo({ eventos, conexion, onAbrirIncidente, onAbrirOrden, conHistorial = false, errorHistorial = "" }: {
  eventos: EventoSala[];
  conexion: EstadoConexion;
  onAbrirIncidente: (id: string) => void;
  onAbrirOrden?: (id: string) => void;
  conHistorial?: boolean;
  errorHistorial?: string;
}) {
  const [filtro, setFiltro] = useState<GrupoEvento | null>(null);
  const [congelados, setCongelados] = useState<EventoSala[] | null>(null);
  const pausado = congelados !== null;
  const visibles = congelados ?? eventos;
  const ultimo = congelados?.[0]?.id;
  const indice = ultimo ? eventos.findIndex((e) => e.id === ultimo) : -1;
  // Entries newer than the frozen head; when it was empty or the cap already dropped it, everything is new.
  const pendientes = !pausado ? 0 : indice >= 0 ? indice : eventos.length;
  const lista = filtro ? visibles.filter((e) => e.grupo === filtro) : visibles;

  const abrir = (evento: EventoSala) => {
    if (evento.idOrden && onAbrirOrden) return () => onAbrirOrden(evento.idOrden!);
    if (evento.idIncidente) return () => onAbrirIncidente(evento.idIncidente!);
    return null;
  };

  return (
    <section aria-labelledby="sala-eventos-h" className="flex min-h-0 flex-1 flex-col text-[var(--a-texto)]">
      <div className="flex items-center justify-between gap-2 px-3.5 pb-2 pt-3">
        <h2 id="sala-eventos-h" className={`m-0 text-[13px] font-semibold tracking-wide ${sala.muted}`}>Eventos en vivo</h2>
        <button
          type="button"
          aria-pressed={pausado}
          className={`${sala.secondary} h-7 text-xs`}
          onClick={() => setCongelados(pausado ? null : eventos)}
        >
          {pausado ? "Reanudar flujo" : "Pausar flujo"}
        </button>
      </div>
      <div role="group" aria-label="Filtrar eventos" className="flex flex-wrap gap-1 border-b border-[var(--a-borde)] px-2.5 pb-2.5">
        {FILTROS.map((f) => (
          <button
            key={f.texto}
            type="button"
            aria-pressed={filtro === f.valor}
            className={`${chip} ${filtro === f.valor ? "border-[var(--a-tenue)] bg-[var(--a-hover)] text-[var(--a-texto)]" : `border-[var(--a-borde-fuerte)] bg-transparent ${sala.muted}`}`}
            onClick={() => setFiltro(f.valor)}
          >
            {f.texto}
          </button>
        ))}
      </div>
      {errorHistorial && <p role="alert" className="m-0 px-3.5 py-1.5 text-xs text-[var(--a-tinta-peligro)]">{errorHistorial}</p>}
      <p role="status" className={`m-0 px-3.5 text-xs ${pausado ? "py-1.5" : ""} text-[var(--a-tinta-aviso)]`}>
        {pausado ? `${pendientes} ${pendientes === 1 ? "evento nuevo" : "eventos nuevos"} en pausa` : ""}
      </p>
      <div className="min-h-0 flex-1 overflow-auto">
        <ol aria-label="Eventos en vivo" className="m-0 list-none p-1.5">
          {lista.map((evento) => {
            const accion = abrir(evento);
            const contenido = (
              <>
                <time dateTime={evento.at} className={`pt-px font-mono text-xs ${sala.dim}`}>{formatoHora(evento.at)}</time>
                <b className="flex items-center gap-1.5 text-[13px] font-semibold">
                  <i aria-hidden="true" className="inline-block size-2 flex-none" style={{ background: COLOR_GRUPO[evento.grupo] }} />
                  <span data-titulo>{evento.titulo}</span>
                </b>
                {evento.detalle && <span className={`col-start-2 text-xs ${sala.muted}`}>{evento.detalle}</span>}
              </>
            );
            const clase = "grid w-full grid-cols-[44px_1fr] gap-x-2 rounded-lg p-2 text-left";
            return (
              <li key={evento.id}>
                {accion ? (
                  <button type="button" className={`${clase} border-0 bg-transparent text-inherit hover:bg-[var(--a-hover)] focus-visible:outline focus-visible:outline-2 focus-visible:outline-[var(--a-acento)]`} onClick={accion}>
                    {contenido}
                  </button>
                ) : (
                  <div className={clase}>{contenido}</div>
                )}
              </li>
            );
          })}
        </ol>
        {visibles.length === 0 ? (
          <div className="px-3.5 py-3 text-sm">
            <p className={`m-0 ${sala.muted}`}>{conHistorial ? "Sin eventos en las últimas 6 horas. Los nuevos aparecen acá en el momento." : "Todavía no llegaron eventos en esta sesión. Aparecen acá en el momento."}</p>
            {conexion === "desconectado" && <p className="m-0 mt-2 text-[var(--a-tinta-peligro)]">Sin conexión en vivo: los eventos se retoman al reconectar.</p>}
          </div>
        ) : (
          lista.length === 0 && <p className={`m-0 px-3.5 py-3 text-sm ${sala.muted}`}>{conHistorial ? "Sin eventos de este tipo en las últimas 6 horas." : "Sin eventos de este tipo en esta sesión."}</p>
        )}
      </div>
    </section>
  );
}
