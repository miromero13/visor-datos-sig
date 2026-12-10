import { useEffect, useId, useMemo, useRef, useState, type KeyboardEvent, type SyntheticEvent } from "react";
import type { IncidenteEquipo } from "@/Application/Services/alertaEquipo";
import { nombreCuadrilla, type OrdenEquipo } from "@/Application/Services/alertaCuadrillas";
import { ADDRESS_SEARCH_MIN_LENGTH, searchAddresses, type AddressResult } from "@/Infrastructure/Maps/photon";

/** «Buscar o ejecutar…» command palette of the Sala (design 01, T41c). Only real data: the Sala's actions, loaded incidents and orders, and Photon places. */

export interface AccionPaleta { id: string; etiqueta: string; atajo?: string; ejecutar: () => void }

/** Pause after the last keystroke before asking Photon. */
export const PALETA_DEBOUNCE_MS = 250;
const MAX_POR_GRUPO = 8;

interface Resultado { clave: string; etiqueta: string; detalle?: string; atajo?: string; ejecutar: () => void }
interface Grupo { nombre: string; items: Resultado[] }
type Lugares = { estado: "inactivo" | "buscando" } | { estado: "listo"; items: AddressResult[] } | { estado: "error" };

const normalizar = (texto: string) => texto.normalize("NFD").replace(/[\u0300-\u036f]/g, "").toLowerCase();
const coincide = (tokens: string[], ...campos: Array<string | null | undefined>) => {
  const pajar = normalizar(campos.filter(Boolean).join(" "));
  return tokens.every((t) => pajar.includes(t));
};

export function PaletaComandos({ abierta, onCerrar, incidentes, ordenes, acciones, onAbrirIncidente, onAbrirOrden, onIrA }: {
  abierta: boolean;
  onCerrar: () => void;
  incidentes: IncidenteEquipo[];
  ordenes: OrdenEquipo[] | null;
  acciones: AccionPaleta[];
  onAbrirIncidente: (id: string) => void;
  onAbrirOrden: (id: string) => void;
  onIrA: (lugar: { lat: number; lon: number; etiqueta: string }) => void;
}) {
  const dialogo = useRef<HTMLDialogElement>(null);
  const entrada = useRef<HTMLInputElement>(null);
  const abridor = useRef<HTMLElement | null>(null);
  const prefijo = useId();
  const [consulta, setConsulta] = useState("");
  const [activo, setActivo] = useState(0);
  const [lugares, setLugares] = useState<Lugares>({ estado: "inactivo" });

  useEffect(() => {
    const d = dialogo.current;
    if (!d) return;
    if (abierta && !d.open) {
      abridor.current = document.activeElement instanceof HTMLElement ? document.activeElement : null;
      setConsulta("");
      setActivo(0);
      setLugares({ estado: "inactivo" });
      d.showModal();
      entrada.current?.focus();
    } else if (!abierta && d.open) {
      d.close();
      abridor.current?.focus();
      abridor.current = null;
    }
  }, [abierta]);

  const texto = consulta.trim();
  useEffect(() => {
    if (!abierta || texto.length < ADDRESS_SEARCH_MIN_LENGTH) {
      setLugares({ estado: "inactivo" });
      return;
    }
    const control = new AbortController();
    setLugares({ estado: "buscando" });
    const espera = window.setTimeout(() => {
      searchAddresses(texto, control.signal)
        .then((items) => { if (!control.signal.aborted) setLugares({ estado: "listo", items }); })
        .catch(() => { if (!control.signal.aborted) setLugares({ estado: "error" }); });
    }, PALETA_DEBOUNCE_MS);
    return () => { window.clearTimeout(espera); control.abort(); };
  }, [abierta, texto]);

  const grupos = useMemo<Grupo[]>(() => {
    const tokens = normalizar(texto).split(/\s+/).filter(Boolean);
    const deAcciones = acciones
      .filter((a) => coincide(tokens, a.etiqueta))
      .map((a): Resultado => ({ clave: `accion-${a.id}`, etiqueta: a.etiqueta, atajo: a.atajo, ejecutar: a.ejecutar }));
    if (!tokens.length) return deAcciones.length ? [{ nombre: "Acciones", items: deAcciones }] : [];
    const deIncidentes = incidentes
      .filter((i) => coincide(tokens, i.codigoSeguimiento, i.tipo, i.categoria, i.descripcion))
      .slice(0, MAX_POR_GRUPO)
      .map((i): Resultado => ({ clave: `incidente-${i.id}`, etiqueta: `${i.codigoSeguimiento} · ${i.tipo ?? "Sin tipo"}`, detalle: i.estado, ejecutar: () => onAbrirIncidente(i.id) }));
    const deOrdenes = (ordenes ?? [])
      .filter((o) => coincide(tokens, o.incidente?.codigoSeguimiento, o.cuadrilla ? nombreCuadrilla(o.cuadrilla.nombre) : null, o.tipo))
      .slice(0, MAX_POR_GRUPO)
      .map((o): Resultado => ({
        clave: `orden-${o.id}`,
        etiqueta: `Orden ${o.incidente?.codigoSeguimiento ?? "sin incidente"} · ${o.cuadrilla ? nombreCuadrilla(o.cuadrilla.nombre) : "Sin cuadrilla"}`,
        detalle: o.estado,
        ejecutar: () => onAbrirOrden(o.id),
      }));
    const deLugares = lugares.estado === "listo"
      ? lugares.items.map((l): Resultado => ({ clave: `lugar-${l.id}`, etiqueta: l.label, ejecutar: () => onIrA({ lat: l.lat, lon: l.lon, etiqueta: l.label }) }))
      : [];
    return [
      { nombre: "Acciones", items: deAcciones },
      { nombre: "Incidentes", items: deIncidentes },
      { nombre: "Órdenes", items: deOrdenes },
      { nombre: "Lugares", items: deLugares },
    ].filter((g) => g.items.length > 0);
  }, [texto, acciones, incidentes, ordenes, lugares, onAbrirIncidente, onAbrirOrden, onIrA]);

  const planos = grupos.flatMap((g) => g.items);
  const indiceActivo = planos.length ? Math.min(activo, planos.length - 1) : -1;
  const idOpcion = (i: number) => `${prefijo}-opcion-${i}`;

  const ejecutar = (r: Resultado | undefined) => {
    if (!r) return;
    r.ejecutar();
    onCerrar();
  };
  const cerrar = (e: SyntheticEvent) => { e.preventDefault(); e.stopPropagation(); onCerrar(); };
  const alPresionar = (e: KeyboardEvent<HTMLInputElement>) => {
    if (e.key === "ArrowDown") { e.preventDefault(); setActivo(Math.min(planos.length - 1, indiceActivo + 1)); }
    else if (e.key === "ArrowUp") { e.preventDefault(); setActivo(Math.max(0, indiceActivo - 1)); }
    else if (e.key === "Enter") { e.preventDefault(); ejecutar(planos[indiceActivo]); }
    else if (e.key === "Escape") cerrar(e);
  };

  let posicion = 0;
  return (
    <dialog ref={dialogo} aria-label="Paleta de comandos" onCancel={cerrar}
      onClick={(e) => { if (e.target === e.currentTarget) onCerrar(); }}
      className="mt-[110px] w-[620px] max-w-[calc(100vw-32px)] overflow-hidden rounded-[14px] border border-[var(--a-borde-fuerte)] bg-[var(--a-panel)] p-0 text-[var(--a-texto)] shadow-[var(--a-sombra)] backdrop:bg-[rgba(4,6,9,0.6)]">
      <div className="flex items-center gap-2.5 border-b border-[var(--a-borde)] px-4">
        <label htmlFor={`${prefijo}-q`} className="whitespace-nowrap text-xs text-[var(--a-tenue)]">Buscar o ejecutar</label>
        <input ref={entrada} id={`${prefijo}-q`} type="text" role="combobox" aria-expanded="true" aria-controls={`${prefijo}-lista`} aria-autocomplete="list"
          aria-activedescendant={indiceActivo >= 0 ? idOpcion(indiceActivo) : undefined} autoComplete="off"
          placeholder="Código AC-…, tipo, cuadrilla, calle o acción"
          value={consulta} onChange={(e) => { setConsulta(e.target.value); setActivo(0); }} onKeyDown={alPresionar}
          className="h-[54px] flex-1 border-0 bg-transparent text-base text-[var(--a-texto)] outline-none placeholder:text-[var(--a-debil)]" />
      </div>
      <div id={`${prefijo}-lista`} role="listbox" aria-label="Resultados" className="max-h-[420px] overflow-auto p-1.5">
        {grupos.map((g) => (
          <div key={g.nombre} role="group" aria-label={g.nombre}>
            <div role="presentation" className="px-2.5 pb-1 pt-2.5 text-[11.5px] text-[var(--a-debil)]">{g.nombre}</div>
            {g.items.map((r) => {
              const i = posicion++;
              return (
                <div key={r.clave} id={idOpcion(i)} role="option" aria-selected={i === indiceActivo}
                  onMouseMove={() => { if (i !== indiceActivo) setActivo(i); }} onClick={() => ejecutar(r)}
                  className={`flex cursor-pointer items-center gap-2.5 rounded-lg px-2.5 py-2 text-[13.5px] ${i === indiceActivo ? "bg-[var(--a-acento)]/15 shadow-[inset_2px_0_0_var(--a-acento)]" : ""}`}>
                  <span>{r.etiqueta}</span>
                  {(r.detalle || r.atajo) && (
                    <small className="ml-auto text-right text-xs text-[var(--a-tenue)]">
                      {r.detalle}
                      {r.atajo && <kbd className="ml-1 rounded border border-[var(--a-borde-fuerte)] bg-[var(--a-hover)] px-1.5 py-0.5 font-mono text-[11px] font-semibold">{r.atajo}</kbd>}
                    </small>
                  )}
                </div>
              );
            })}
          </div>
        ))}
        {!planos.length && lugares.estado !== "buscando" && texto && (
          <p className="m-0 px-4 py-5 text-[13px] text-[var(--a-tenue)]">Sin resultados para «{texto}». Probá con un código (AC-…), un tipo, una cuadrilla o una calle.</p>
        )}
      </div>
      <div className="flex justify-between border-t border-[var(--a-borde)] px-3.5 py-2 text-[11.5px] text-[var(--a-debil)]">
        <span role="status">
          {lugares.estado === "buscando" ? "Buscando lugares…" : lugares.estado === "error" ? "No pudimos buscar lugares ahora." : `${planos.length} resultado${planos.length === 1 ? "" : "s"}`}
        </span>
        <span>↑ ↓ moverse · Enter ejecutar · Esc cerrar</span>
      </div>
    </dialog>
  );
}
