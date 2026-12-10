import { useEffect, useRef, useState } from "react";
import {
  RESULTADO_TEXTO, cancelarOrden, listarCuadrillas, nombreCuadrilla, obtenerOrden, reasignarOrden, type CuadrillaDisponible, type OrdenConEjecuciones,
} from "@/Application/Services/alertaCuadrillas";
import { fechaHora } from "@/Application/Services/alertaRutas";
import { FotoEjecucion } from "./FotoEjecucion";
import { COLOR_ESTADO_ORDEN, textoOpcionCuadrilla } from "./ordenesFormato";
import { sala } from "./salaStyles";

export interface PuntoEjecucion { id: string; lat: number; lon: number }

interface OrdenDetalleProps {
  id: string;
  /** Bumps when the hub says this order changed. */
  cambio: number;
  onHecho: (mensaje: string) => void;
  onAbrirIncidente: (id: string) => void;
  /** GPS points of the executions to draw on the map; null when closed. */
  onEjecuciones?: (puntos: PuntoEjecucion[] | null) => void;
  onVerPunto?: (lat: number, lon: number) => void;
}

/**
 * Detail of a crew order for validators and administrators (T23): state, crew, incident, the executions with result,
 * observation, GPS point and photo, and — while the order is open — reassign and cancel (with confirmation).
 */
export function OrdenDetalle({ id, cambio, onHecho, onAbrirIncidente, onEjecuciones, onVerPunto }: OrdenDetalleProps) {
  const [orden, setOrden] = useState<OrdenConEjecuciones | null>(null);
  const [error, setError] = useState("");
  const [recarga, setRecarga] = useState(0);
  const [cuadrillas, setCuadrillas] = useState<CuadrillaDisponible[] | null>(null);
  const [nueva, setNueva] = useState("");
  const [motivo, setMotivo] = useState("");
  const [confirmando, setConfirmando] = useState(false);
  const [pending, setPending] = useState(false);
  const [accionError, setAccionError] = useState("");

  useEffect(() => {
    let activo = true;
    setError("");
    obtenerOrden(id)
      .then((result) => { if (activo) setOrden(result); })
      .catch((cause) => { if (activo) setError(cause instanceof Error ? cause.message : "No pudimos cargar la orden."); });
    return () => { activo = false; };
  }, [id, cambio, recarga]);

  useEffect(() => {
    setNueva("");
    setMotivo("");
    setConfirmando(false);
    setAccionError("");
  }, [id]);

  const abierta = orden?.id === id && (orden.estado === "Asignada" || orden.estado === "Observada");
  useEffect(() => {
    if (!abierta || cuadrillas) return;
    let activo = true;
    listarCuadrillas().then((items) => { if (activo) setCuadrillas(items); }).catch(() => { if (activo) setCuadrillas([]); });
    return () => { activo = false; };
  }, [abierta, cuadrillas]);

  const ejecucionesRef = useRef(onEjecuciones);
  ejecucionesRef.current = onEjecuciones;
  const ejecuciones = orden?.id === id ? orden.ejecuciones : null;
  useEffect(() => {
    ejecucionesRef.current?.(ejecuciones
      ? ejecuciones.flatMap((e) => (e.lat != null && e.lon != null ? [{ id: e.id, lat: e.lat, lon: e.lon }] : []))
      : null);
  }, [ejecuciones]);
  useEffect(() => () => ejecucionesRef.current?.(null), []);

  async function accion(ejecutar: () => Promise<unknown>, mensaje: string) {
    setPending(true);
    setAccionError("");
    try {
      await ejecutar();
      setConfirmando(false);
      setMotivo("");
      setNueva("");
      setCuadrillas(null);
      setRecarga((value) => value + 1);
      onHecho(mensaje);
    } catch (cause) {
      setAccionError(cause instanceof Error ? cause.message : "No pudimos completar la acción.");
    } finally {
      setPending(false);
    }
  }

  if (error) return <p role="alert" className={sala.error}>{error}</p>;
  if (!orden || orden.id !== id) return <p role="status" className={`m-0 text-sm ${sala.muted}`}>Cargando orden…</p>;
  const codigo = orden.incidente?.codigoSeguimiento;
  const de = codigo ? `Orden de ${codigo}` : "Orden preventiva";
  const actual = orden.cuadrilla?.id;
  const otras = (cuadrillas ?? []).filter((c) => c.idCuenta !== actual);
  const seccion = "grid gap-2 border-t border-[var(--a-borde)] pt-3";

  return (
    <article aria-label={codigo ? `Orden de cuadrilla de ${codigo}` : "Orden de cuadrilla preventiva"} className="grid gap-3 text-sm">
      <header className="grid gap-1">
        <h2 className="m-0 text-lg font-semibold">Orden de cuadrilla</h2>
        <p className={`m-0 flex flex-wrap items-center gap-2 ${sala.muted}`}>
          <span className="rounded px-1.5 text-xs font-medium text-[#0a0d11]" style={{ background: COLOR_ESTADO_ORDEN[orden.estado] ?? "#8794a1" }}>{orden.estado}</span>
          <span>{orden.tipo}</span>
          <span>prioridad {orden.prioridad}</span>
        </p>
        <p className="m-0">{orden.cuadrilla ? nombreCuadrilla(orden.cuadrilla.nombre) : "Sin cuadrilla (cuenta eliminada)"}</p>
        <p className={`m-0 ${sala.dim}`}>Asignada el {fechaHora(orden.fechaAsignacion)}{orden.fechaCierre ? ` · cerrada el ${fechaHora(orden.fechaCierre)}` : ""}</p>
      </header>

      {orden.estado === "Observada" && (
        <p className="m-0 rounded-lg border border-[#ff8a3d] bg-[#ff8a3d]/10 p-2.5 text-[var(--a-texto)]">
          La cuadrilla no pudo resolverla{orden.ultimoResultado ? ` (último resultado: ${RESULTADO_TEXTO[orden.ultimoResultado] ?? orden.ultimoResultado})` : ""}. Puede volver a ejecutarla; si no, reasignala o cancelala.
        </p>
      )}
      {orden.indicaciones && <p className="m-0 whitespace-pre-wrap rounded-lg bg-[var(--a-control)] p-2.5">{orden.indicaciones}</p>}
      {orden.incidente && (
        <button type="button" className={sala.secondary} onClick={() => onAbrirIncidente(orden.incidente!.id)}>
          Abrir incidente {orden.incidente.codigoSeguimiento} ({orden.incidente.tipo ?? "incidente"}, {orden.incidente.estado})
        </button>
      )}

      <section className={seccion} aria-label="Ejecuciones de la orden">
        <h3 className={sala.label}>Ejecuciones</h3>
        {orden.ejecuciones.length === 0 ? <p className={`m-0 ${sala.muted}`}>Todavía no tiene ejecuciones.</p> : (
          <ul aria-label="Ejecuciones" className="m-0 grid list-none gap-2 p-0">
            {orden.ejecuciones.map((e) => (
              <li key={e.id} className="grid gap-1.5 rounded-lg bg-[var(--a-control)] p-2.5">
                <span className="font-medium">{RESULTADO_TEXTO[e.resultado] ?? e.resultado}</span>
                <span className={sala.dim}>En el teléfono: {fechaHora(e.fechaDispositivo)} · recibida: {fechaHora(e.fechaRecepcion)}</span>
                {e.observacion && <span className="whitespace-pre-wrap">{e.observacion}</span>}
                {e.lat != null && e.lon != null
                  ? <button type="button" className={`${sala.secondary} justify-self-start`} onClick={() => onVerPunto?.(e.lat!, e.lon!)}>Ver en el mapa</button>
                  : <span className={sala.dim}>Sin ubicación GPS</span>}
                <FotoEjecucion ejecucion={e} />
              </li>
            ))}
          </ul>
        )}
      </section>

      {abierta && (
        <>
          <section className={seccion} aria-label="Reasignar la orden">
            <h3 className={sala.label}>Reasignar</h3>
            {cuadrillas === null ? <p role="status" className={`m-0 ${sala.muted}`}>Cargando cuadrillas…</p> : (
              <>
                <label className="grid gap-1">
                  <span className="text-xs">Reasignar a</span>
                  <select className={sala.control} value={nueva} onChange={(event) => setNueva(event.target.value)}>
                    <option value="">Elegí otra cuadrilla</option>
                    {otras.map((c) => <option key={c.idCuenta} value={c.idCuenta}>{textoOpcionCuadrilla(c)}</option>)}
                  </select>
                </label>
                {otras.length === 0 && <p className={`m-0 text-xs ${sala.muted}`}>No hay otra cuenta activa con rol Cuadrilla.</p>}
                <button type="button" className={sala.secondary} disabled={pending || !nueva}
                  onClick={() => void accion(() => reasignarOrden(orden.id, nueva), `${de} reasignada a ${nombreCuadrilla(otras.find((c) => c.idCuenta === nueva)?.nombre)}.`)}>
                  Reasignar
                </button>
              </>
            )}
          </section>
          <section className={seccion} aria-label="Cancelar la orden">
            <h3 className={sala.label}>Cancelar</h3>
            <label className="grid gap-1">
              <span className="text-xs">Motivo de la cancelación (opcional, queda en la auditoría)</span>
              <input className={sala.control} value={motivo} maxLength={500} onChange={(event) => setMotivo(event.target.value)} />
            </label>
            {confirmando ? (
              <div className="grid gap-2 rounded-lg border border-[var(--a-peligro)]/60 p-2.5">
                <p className="m-0">¿Cancelás la orden? La cuadrilla deja de verla y el incidente queda libre para otra orden.</p>
                <div className="flex flex-wrap gap-2">
                  <button type="button" className={sala.danger} disabled={pending} onClick={() => void accion(() => cancelarOrden(orden.id, motivo.trim() || undefined), `${de} cancelada.`)}>Sí, cancelar la orden</button>
                  <button type="button" className={sala.secondary} disabled={pending} onClick={() => setConfirmando(false)}>No, volver</button>
                </div>
              </div>
            ) : <button type="button" className={sala.danger} onClick={() => setConfirmando(true)}>Cancelar orden</button>}
          </section>
        </>
      )}
      {accionError && <p role="alert" className={sala.error}>{accionError}</p>}
    </article>
  );
}
