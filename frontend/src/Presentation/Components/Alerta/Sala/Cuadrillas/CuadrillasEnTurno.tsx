import { nombreCuadrilla, type OrdenEquipo } from "@/Application/Services/alertaCuadrillas";
import type { CuadrillaEnTurnoAhora } from "@/Presentation/Hooks/useCuadrillasEnTurno";
import { horaLaPaz } from "../Conexion/horaLaPaz";
import { etiquetaCuadrilla } from "./inicialesCuadrilla";
import { sala } from "../salaStyles";

interface CuadrillasEnTurnoProps {
  /** C7 `GET /api/cuadrillas/en-turno` kept live by the hub; null while loading. */
  cuadrillas: CuadrillaEnTurnoAhora[] | null;
  error: string;
  /** Open crew orders (Asignada, Observada) of the Sala. */
  ordenes: OrdenEquipo[] | null;
  onVerCuadrilla: (cuadrilla: CuadrillaEnTurnoAhora) => void;
  onAbrirOrden: (id: string) => void;
  /** Opens every crew order with its filters (former «Órdenes» tab, D3). */
  onVerOrdenes: () => void;
}

const ESTADO_TEXTO = { EnRuta: "En ruta", EnTurno: "En turno", SinConexion: "Sin conexión" } as const;
const ordenesTexto = (n: number) => (n === 0 ? "Sin órdenes abiertas" : n === 1 ? "1 orden abierta" : `${n} órdenes abiertas`);
const colaTexto = (n: number) => (n === 1 ? "1 ejecución en cola" : `${n} ejecuciones en cola`);

/**
 * «Cuadrillas en turno» under the events (design 01 `.crews`, T58; D3: crew orders live here). Real names and states of C7:
 * «En ruta», «En turno» or «Sin conexión · última posición HH:MM · N ejecuciones en cola». A click flies to the crew; each
 * crew lists its open orders, which open the order detail (reassign, cancel). Nothing about the crews is invented.
 */
export function CuadrillasEnTurno({ cuadrillas, error, ordenes, onVerCuadrilla, onAbrirOrden, onVerOrdenes }: CuadrillasEnTurnoProps) {
  const observadas = (ordenes ?? []).filter((o) => o.estado === "Observada").length;
  return (
    <section aria-labelledby="sala-cuadrillas-h" className="border-t border-[var(--a-borde)] px-1.5 pb-2.5 pt-2">
      <h3 id="sala-cuadrillas-h" className="mx-2 mb-1.5 mt-1 text-xs font-semibold text-[var(--a-tenue)]">Cuadrillas en turno</h3>
      {error && <p role="alert" className="m-0 mx-2 text-xs text-[var(--a-tinta-peligro)]">{error}</p>}
      {!error && !cuadrillas && <p role="status" className="m-0 mx-2 text-xs text-[var(--a-tenue)]">Cargando cuadrillas…</p>}
      {cuadrillas && cuadrillas.length === 0 && <p className="m-0 mx-2 text-xs text-[var(--a-tenue)]">Ninguna cuadrilla está compartiendo su ubicación ahora.</p>}
      {cuadrillas?.map((c) => {
        const nombre = nombreCuadrilla(c.nombre);
        const offline = c.estadoAhora === "SinConexion";
        const hora = horaLaPaz(new Date(c.ultimaPosicionEn));
        const propias = (ordenes ?? []).filter((o) => o.cuadrilla?.id === c.idCuenta);
        return (
          <div key={c.idCuenta}>
            <button type="button" data-estado={c.estadoAhora} onClick={() => onVerCuadrilla(c)}
              className="grid w-full grid-cols-[1fr_auto] gap-x-2 gap-y-px rounded-[7px] border-0 bg-transparent px-2 py-[7px] text-left text-[12.5px] text-inherit hover:bg-[var(--a-hover)] focus-visible:outline focus-visible:outline-2 focus-visible:outline-[var(--a-acento)]">
              <span><b className="mr-1 font-mono">{etiquetaCuadrilla(c.codigo, c.nombre)}</b>{nombre}</span>
              <span className={`text-[11.5px] ${offline ? "text-[var(--a-tinta-aviso)]" : "text-[#3fb37f]"}`}>{ESTADO_TEXTO[c.estadoAhora]}</span>
              <small className="col-span-2 text-[11.5px] text-[var(--a-tenue)]">
                {offline ? `última posición ${hora} · ${colaTexto(c.ejecucionesEnCola)}` : `${ordenesTexto(c.ordenesAbiertas)} · posición de las ${hora}`}
              </small>
            </button>
            {propias.length > 0 && (
              <ul aria-label={`Órdenes abiertas de ${nombre}`} className="m-0 mb-1 ml-4 list-none p-0">
                {propias.map((o) => (
                  <li key={o.id}>
                    <button type="button" onClick={() => onAbrirOrden(o.id)}
                      className={`rounded px-1.5 py-0.5 text-left text-[11.5px] hover:bg-[var(--a-hover)] ${o.estado === "Observada" ? "text-[var(--a-tinta-aviso)]" : "text-[var(--a-tenue)]"}`}>
                      {`Orden ${o.incidente?.codigoSeguimiento ?? "preventiva"} · ${o.estado}`}
                    </button>
                  </li>
                ))}
              </ul>
            )}
          </div>
        );
      })}
      <button type="button" className={`${sala.secondary} mx-2 mt-1.5 h-7 text-xs`} onClick={onVerOrdenes}>
        {observadas > 0 ? `Ver todas las órdenes · ${observadas === 1 ? "1 observada" : `${observadas} observadas`}` : "Ver todas las órdenes"}
      </button>
    </section>
  );
}
