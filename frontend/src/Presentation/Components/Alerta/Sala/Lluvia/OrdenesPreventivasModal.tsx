import { useEffect, useId, useMemo, useRef, useState } from "react";
import { crearOrdenPreventiva, obtenerPrioridades, type ElementoPriorizado, type PrioridadesLluvia } from "@/Application/Services/alertaClima";
import { ApiError } from "@/Application/Services/alertaEquipo";
import { PRIORIDADES_ORDEN, listarCuadrillas, type CuadrillaDisponible } from "@/Application/Services/alertaCuadrillas";
import { AVISO_SIN_CUADRILLAS, AVISO_SIN_PERMISO_CUADRILLAS, textoOpcionCuadrilla } from "../ordenesFormato";
import { sala } from "../salaStyles";

interface OrdenesPreventivasModalProps {
  abierto: boolean;
  onCerrar: () => void;
  /** Called with the notice text after one or more orders were created. */
  onEnviadas: (mensaje: string) => void;
  /** Account IDs of crews currently offline (`SinConexion`, P8): never proposed by default. */
  idsSinConexion?: string[];
}

type Carga = { estado: "cargando" } | { estado: "listo"; prioridades: PrioridadesLluvia; cuadrillas: CuadrillaDisponible[]; aviso: string } | { estado: "error"; mensaje: string };

const clave = (e: ElementoPriorizado) => `${e.origen}:${e.idElemento}`;
const indice = (valor: number) => valor.toLocaleString("es-BO", { minimumFractionDigits: 2, maximumFractionDigits: 2 });
const prioridadDe = (e: ElementoPriorizado) => ((PRIORIDADES_ORDEN as readonly string[]).includes(e.prioridadSugerida) ? e.prioridadSugerida : "Alta");
const ordenes = (n: number) => (n === 1 ? "1 orden" : `${n} órdenes`);

/**
 * «Órdenes preventivas antes de la lluvia» (design 01 `#prev-dlg`, T54, D3: the former «Lluvia» tab as a modal from the
 * forecast). The prioritized drainage of `GET /api/clima/alerta/prioridades`, a crew per row from
 * `GET /api/cuadrillas/cuentas` (the least busy by default), and one `POST /api/clima/alerta/ordenes-preventivas` per
 * checked row, in order. A failure says exactly how many were created; the created rows leave the list.
 */
export function OrdenesPreventivasModal({ abierto, onCerrar, onEnviadas, idsSinConexion }: OrdenesPreventivasModalProps) {
  const dialogo = useRef<HTMLDialogElement>(null);
  const titulo = useId();
  const [carga, setCarga] = useState<Carga>({ estado: "cargando" });
  const [marcados, setMarcados] = useState<Set<string>>(new Set());
  const [cuadrillaPor, setCuadrillaPor] = useState<Record<string, string>>({});
  const [creados, setCreados] = useState<Set<string>>(new Set());
  const [enviando, setEnviando] = useState(false);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    const d = dialogo.current;
    if (!d) return;
    if (abierto && !d.open) d.showModal();
    else if (!abierto && d.open) d.close();
  }, [abierto]);

  useEffect(() => {
    if (!abierto) return;
    let activo = true;
    setCarga({ estado: "cargando" });
    setMarcados(new Set());
    setCreados(new Set());
    setCuadrillaPor({});
    setError(null);
    const cuadrillas = listarCuadrillas()
      .then((items) => ({ items, aviso: items.length ? "" : AVISO_SIN_CUADRILLAS }))
      .catch((causa) => ({ items: [] as CuadrillaDisponible[], aviso: causa instanceof ApiError && causa.status === 403 ? AVISO_SIN_PERMISO_CUADRILLAS : causa instanceof Error ? causa.message : "No pudimos cargar las cuadrillas." }));
    Promise.all([obtenerPrioridades(), cuadrillas])
      .then(([prioridades, c]) => { if (activo) setCarga({ estado: "listo", prioridades, cuadrillas: c.items, aviso: c.aviso }); })
      .catch((causa) => { if (activo) setCarga({ estado: "error", mensaje: causa instanceof Error ? causa.message : "No pudimos cargar la lista priorizada." }); });
    return () => { activo = false; };
  }, [abierto]);

  const listo = carga.estado === "listo" ? carga : null;
  const sinConexion = useMemo(() => new Set(idsSinConexion ?? []), [idsSinConexion]);
  const enLinea = listo?.cuadrillas.filter((c) => !sinConexion.has(c.idCuenta)) ?? [];
  const menosOcupada = enLinea.reduce<CuadrillaDisponible | null>((a, c) => (!a || c.ordenesAbiertas < a.ordenesAbiertas ? c : a), null)?.idCuenta ?? "";
  const todasSinConexion = Boolean(listo && listo.cuadrillas.length > 0 && enLinea.length === 0);
  const filas = (listo?.prioridades.items ?? []).filter((e) => !creados.has(clave(e)));
  const cuadrillaDe = (e: ElementoPriorizado) => cuadrillaPor[clave(e)] ?? menosOcupada;
  const seleccion = filas.filter((e) => marcados.has(clave(e)) && cuadrillaDe(e));

  async function enviar() {
    if (!seleccion.length) return;
    setEnviando(true);
    setError(null);
    const hechos: string[] = [];
    try {
      for (const e of seleccion) {
        await crearOrdenPreventiva({ idCuenta: cuadrillaDe(e), prioridad: prioridadDe(e), idElemento: e.idElemento, tipoElemento: e.tipo, nombreElemento: e.nombre });
        hechos.push(clave(e));
      }
      onEnviadas(`${seleccion.length === 1 ? "1 orden preventiva enviada" : `${seleccion.length} órdenes preventivas enviadas`} a las cuadrillas.`);
      onCerrar();
    } catch (causa) {
      const detalle = causa instanceof Error ? causa.message : "";
      if (!hechos.length) {
        setError(`No se enviaron las órdenes. Ninguna orden se creó; reintentar es seguro.${detalle ? ` ${detalle}` : ""}`);
      } else {
        setCreados((previos) => new Set([...previos, ...hechos]));
        setError(`Se ${hechos.length === 1 ? "creó" : "crearon"} ${hechos.length} de ${ordenes(seleccion.length)}. La siguiente falló: ${detalle || "error desconocido."} Reintentá con las que quedan.`);
        onEnviadas(`${hechos.length === 1 ? "1 orden preventiva enviada" : `${hechos.length} órdenes preventivas enviadas`} a las cuadrillas.`);
      }
    } finally {
      setEnviando(false);
    }
  }

  const alternar = (k: string, marcado: boolean) => setMarcados((previos) => {
    const siguiente = new Set(previos);
    if (marcado) siguiente.add(k); else siguiente.delete(k);
    return siguiente;
  });

  return (
    <dialog ref={dialogo} aria-labelledby={titulo} onCancel={(e) => { e.preventDefault(); onCerrar(); }}
      className="m-auto w-[640px] max-w-[calc(100vw-32px)] rounded-[14px] border border-[var(--a-borde-fuerte)] bg-[var(--a-panel)] p-5 text-[var(--a-texto)] shadow-[var(--a-sombra)] backdrop:bg-[rgba(4,6,9,0.6)]">
      <h2 id={titulo} className="m-0 mb-1 text-[17px] font-semibold">Órdenes preventivas antes de la lluvia</h2>
      <p className={`m-0 mb-3 text-[13px] ${sala.muted}`}>Sumideros y canales cerca de tramos con índice de susceptibilidad alto. El índice orienta la prioridad; no es una predicción de inundación.</p>
      {carga.estado === "cargando" && <p role="status" className={`m-0 text-sm ${sala.muted}`}>Cargando la lista priorizada…</p>}
      {carga.estado === "error" && <p role="alert" className={sala.error}>{carga.mensaje}</p>}
      {listo && !listo.prioridades.items.length && <p className="m-0 text-sm">{listo.prioridades.mensaje}</p>}
      {listo && listo.aviso && listo.prioridades.items.length > 0 && <p role="status" className={`m-0 text-sm ${sala.muted}`}>{listo.aviso}</p>}
      {todasSinConexion && listo && listo.prioridades.items.length > 0 && (
        <p role="status" className={`m-0 text-sm ${sala.muted}`}>Las cuadrillas disponibles están sin conexión: elegí una manualmente o esperá a que reconecten.</p>
      )}
      {listo && filas.length > 0 && (
        <div>
          {filas.map((e) => {
            const k = clave(e);
            const id = `${titulo}-${k}`;
            return (
              <div key={k} className={`grid grid-cols-[auto_1fr_170px] items-center gap-2.5 border-t ${sala.borde} px-1.5 py-2.5 text-[13px]`}>
                <input id={id} type="checkbox" className="accent-[var(--a-acento)]" checked={marcados.has(k)} onChange={(ev) => alternar(k, ev.target.checked)} />
                <label htmlFor={id}>
                  {e.nombre}
                  <small className="block text-[11.5px] text-[var(--a-tenue)]">
                    {`${e.tipo} · índice ${indice(e.susceptibilidadIndice)} (${e.susceptibilidadClase.toLowerCase()}) · a ${Math.round(e.distanciaM)} m del tramo ${e.idTramoCercano} · prioridad ${prioridadDe(e).toLowerCase()}`}
                  </small>
                </label>
                <select aria-label={`Cuadrilla para ${e.nombre}`} className={`${sala.control} h-8 text-[12.5px]`} value={cuadrillaDe(e)}
                  disabled={!listo.cuadrillas.length} onChange={(ev) => setCuadrillaPor((previo) => ({ ...previo, [k]: ev.target.value }))}>
                  {!listo.cuadrillas.length && <option value="">Sin cuadrillas</option>}
                  {todasSinConexion && <option value="">Elegir cuadrilla…</option>}
                  {listo.cuadrillas.map((c) => (
                    <option key={c.idCuenta} value={c.idCuenta}>
                      {sinConexion.has(c.idCuenta) ? `${textoOpcionCuadrilla(c)} · sin conexión` : textoOpcionCuadrilla(c)}
                    </option>
                  ))}
                </select>
              </div>
            );
          })}
        </div>
      )}
      {error && (
        <div role="alert" className="mt-3 rounded-lg border border-[var(--a-peligro)]/45 bg-[var(--a-peligro)]/10 p-2.5 text-[12.5px] text-[var(--a-tinta-peligro)]">
          <p className="m-0">{error}</p>
        </div>
      )}
      <div className="mt-4 flex justify-end gap-2">
        <button type="button" className={sala.secondary} onClick={onCerrar}>Cancelar</button>
        <button type="button" className={sala.primary} disabled={!seleccion.length || enviando} aria-busy={enviando || undefined} onClick={() => void enviar()}>
          {enviando ? "Enviando…" : seleccion.length ? `Enviar ${ordenes(seleccion.length)}` : "Elegí al menos una"}
        </button>
      </div>
    </dialog>
  );
}
