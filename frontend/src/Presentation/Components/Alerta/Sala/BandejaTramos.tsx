import { useEffect, useId, useState, type KeyboardEvent, type RefObject } from "react";
import { ApiError, TRAMOS_BUSQUEDA_MINIMO, buscarTramos, type TramoBuscado } from "@/Application/Services/alertaEquipo";
import type { EstadoMotorSala } from "@/Presentation/Hooks/useMotorSala";
import { bandeja } from "./Bandeja/bandejaEstilos";
import { detalleTramo, type OpcionTramo } from "./Bandeja/bandejaFormato";

/** Wait after the last keystroke before asking `GET /api/tramos/buscar`. */
export const BUSQUEDA_TRAMOS_ESPERA_MS = 250;

interface BandejaTramosProps {
  opciones: OpcionTramo[];
  marcados: number[];
  onAlternar: (idTramo: number) => void;
  onAgregar: (tramo: TramoBuscado) => void;
  /** The report, to order the search results by distance. */
  punto: { lat: number; lon: number };
  error: boolean;
  campoRef: RefObject<HTMLInputElement | null>;
  eligiendo: boolean;
  onEligiendo: (eligiendo: boolean) => void;
  motor: EstadoMotorSala;
  avisoMapa: string;
}

type Busqueda = { estado: "inactiva" } | { estado: "lista"; tramos: TramoBuscado[] } | { estado: "error"; mensaje: string };

/**
 * «Tramos afectados» of the active card (design 01 `.segopts`): suggested, picked on the map and found by name (C2) as
 * checkboxes, plus the «Agregar tramo» combobox (↑ ↓ move, Enter adds, Esc closes; 2 characters minimum, 8 results).
 */
export function BandejaTramos({ opciones, marcados, onAlternar, onAgregar, punto, error, campoRef, eligiendo, onEligiendo, motor, avisoMapa }: BandejaTramosProps) {
  const base = useId();
  const [texto, setTexto] = useState("");
  const [busqueda, setBusqueda] = useState<Busqueda>({ estado: "inactiva" });
  const [activa, setActiva] = useState(-1);

  useEffect(() => {
    const q = texto.trim();
    if (q.length < TRAMOS_BUSQUEDA_MINIMO) { setBusqueda({ estado: "inactiva" }); return; }
    const controller = new AbortController();
    const timer = window.setTimeout(() => {
      buscarTramos({ q, lat: punto.lat, lon: punto.lon }, controller.signal)
        .then((tramos) => { if (!controller.signal.aborted) { setBusqueda({ estado: "lista", tramos }); setActiva(-1); } })
        .catch((cause) => {
          if (controller.signal.aborted) return;
          setBusqueda({
            estado: "error",
            mensaje: cause instanceof ApiError && cause.status === 503
              ? "La red vial todavía no está publicada: no se pueden buscar tramos."
              : cause instanceof Error && cause.message ? cause.message : "No pudimos buscar tramos.",
          });
        });
    }, BUSQUEDA_TRAMOS_ESPERA_MS);
    return () => { window.clearTimeout(timer); controller.abort(); };
  }, [texto, punto.lat, punto.lon]);

  const resultados = busqueda.estado === "lista" ? busqueda.tramos : [];
  const abierta = resultados.length > 0;
  const cerrar = () => { setBusqueda({ estado: "inactiva" }); setActiva(-1); };
  const agregar = (tramo: TramoBuscado) => {
    onAgregar(tramo);
    setTexto("");
    cerrar();
  };
  const alPresionar = (evento: KeyboardEvent<HTMLInputElement>) => {
    const tecla = evento.key;
    if (tecla === "ArrowDown" && abierta) { evento.preventDefault(); setActiva((i) => Math.min(resultados.length - 1, i + 1)); }
    else if (tecla === "ArrowUp" && abierta) { evento.preventDefault(); setActiva((i) => Math.max(0, i - 1)); }
    else if (tecla === "Enter" && abierta && resultados[activa]) { evento.preventDefault(); agregar(resultados[activa]); }
    else if (tecla === "Escape" && abierta) { evento.preventDefault(); evento.stopPropagation(); cerrar(); }
  };

  return (
    <>
      <div className={bandeja.rotulo} id={`${base}-rotulo`}>
        <span>Tramos afectados</span>
        <button type="button" aria-pressed={eligiendo} onClick={() => onEligiendo(!eligiendo)} className="border-0 bg-transparent p-0 text-xs text-[var(--a-tenue)] underline hover:text-[var(--a-texto)]">
          {eligiendo ? "Terminar de elegir" : "Elegir en el mapa"}
        </button>
      </div>
      {opciones.length > 0 && (
        <div role="group" aria-labelledby={`${base}-rotulo`} className="flex flex-col gap-1">
          {opciones.map((o) => (
            <label key={o.idTramo} className={bandeja.opcion}>
              <input
                type="checkbox"
                checked={marcados.includes(o.idTramo)}
                onChange={() => onAlternar(o.idTramo)}
                aria-labelledby={`${base}-t${o.idTramo}`}
                aria-describedby={`${base}-d${o.idTramo}`}
              />
              <span className="flex-1">
                <span id={`${base}-t${o.idTramo}`}>{o.nombre ?? `Tramo ${o.idTramo}`}</span>
                <small id={`${base}-d${o.idTramo}`} className={bandeja.opcionDetalle}>
                  {detalleTramo(o)}
                  {o.nivel && <>{" "}<span className={`${bandeja.pastilla} ${bandeja.pastillaNivel[o.nivel] ?? bandeja.pastillaNivel.baja}`}>{o.nivel}</span></>}
                </small>
              </span>
            </label>
          ))}
        </div>
      )}
      {eligiendo && motor.estado === "cargando" && <p role="status" className={bandeja.mensajeCampo}>Cargando la red vial para elegir tramos…</p>}
      {eligiendo && motor.estado === "error" && <p role="alert" className={bandeja.errorCampo}>{motor.mensaje}</p>}
      {eligiendo && motor.estado === "listo" && <p className={bandeja.mensajeCampo}>Tocá el mapa para sumar o quitar tramos.</p>}
      {eligiendo && avisoMapa && <p role="status" className={bandeja.mensajeCampo}>{avisoMapa}</p>}
      <div className="mt-1.5 flex gap-1.5">
        <input
          ref={campoRef}
          type="text"
          role="combobox"
          aria-label="Agregar tramo por nombre"
          aria-expanded={abierta}
          aria-controls={`${base}-lista`}
          aria-autocomplete="list"
          aria-activedescendant={abierta && activa >= 0 ? `${base}-op${activa}` : undefined}
          autoComplete="off"
          placeholder="Agregar tramo: p. ej. Cuarto Anillo"
          className={bandeja.campo}
          value={texto}
          onChange={(evento) => setTexto(evento.target.value)}
          onKeyDown={alPresionar}
        />
      </div>
      {abierta && (
        <ul id={`${base}-lista`} role="listbox" aria-label="Tramos encontrados" className={bandeja.sugerencias}>
          {resultados.map((t, i) => (
            <li
              key={t.idTramo}
              id={`${base}-op${i}`}
              role="option"
              aria-selected={i === activa}
              className={bandeja.sugerencia}
              onMouseDown={(evento) => evento.preventDefault()}
              onClick={() => agregar(t)}
            >
              <span>{t.nombre}</span>
              <small className="ml-2 whitespace-nowrap text-[var(--a-tenue)]">{Math.round(t.longitudM)} m</small>
            </li>
          ))}
        </ul>
      )}
      {busqueda.estado === "lista" && resultados.length === 0 && <p role="status" className={bandeja.mensajeCampo}>No encontramos tramos con ese nombre.</p>}
      {busqueda.estado === "error" && <p role="alert" className={bandeja.errorCampo}>{busqueda.mensaje}</p>}
      {texto.trim().length > 0 && texto.trim().length < TRAMOS_BUSQUEDA_MINIMO && <p className={bandeja.mensajeCampo}>Escribí al menos 2 letras del nombre de la calle.</p>}
      {error && <p role="alert" className={bandeja.errorCampo}>Asociá al menos un tramo antes de validar.</p>}
    </>
  );
}
