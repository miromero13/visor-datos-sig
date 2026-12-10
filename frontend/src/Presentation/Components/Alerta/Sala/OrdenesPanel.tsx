import { useEffect, useState } from "react";
import {
  ESTADOS_ORDEN, ORDENES_PAGE_SIZE, listarCuadrillas, listarOrdenes, nombreCuadrilla, rangoFechas, type CuadrillaDisponible, type PaginaOrdenes,
} from "@/Application/Services/alertaCuadrillas";
import { fechaHora } from "@/Application/Services/alertaRutas";
import { COLOR_ESTADO_ORDEN } from "./ordenesFormato";
import { sala } from "./salaStyles";

interface OrdenesPanelProps {
  /** Bumps when the Sala reloads (hub event, an action): the page is fetched again with the same filters. */
  version: number;
  seleccionada: string | null;
  onSeleccionar: (id: string) => void;
}

/**
 * «Órdenes» of the Sala (T23): crew orders with filters by state (several), crew and assignment dates, paged by
 * `GET /api/cuadrillas/ordenes`. An observed order is marked as needing attention.
 */
export function OrdenesPanel({ version, seleccionada, onSeleccionar }: OrdenesPanelProps) {
  const [estados, setEstados] = useState<string[]>(["Asignada", "Observada"]);
  const [cuenta, setCuenta] = useState("");
  const [desde, setDesde] = useState("");
  const [hasta, setHasta] = useState("");
  const [page, setPage] = useState(1);
  const [pagina, setPagina] = useState<PaginaOrdenes | null>(null);
  const [error, setError] = useState("");
  const [cuadrillas, setCuadrillas] = useState<CuadrillaDisponible[]>([]);

  useEffect(() => {
    let activo = true;
    listarCuadrillas().then((items) => { if (activo) setCuadrillas(items); }).catch(() => { /* the crew filter keeps «Todas» */ });
    return () => { activo = false; };
  }, []);

  useEffect(() => {
    let activo = true;
    listarOrdenes({ estados, cuenta: cuenta || null, ...rangoFechas(desde, hasta), page, pageSize: ORDENES_PAGE_SIZE })
      .then((result) => { if (activo) { setPagina(result); setError(""); } })
      .catch((cause) => { if (activo) setError(cause instanceof Error ? cause.message : "No pudimos cargar las órdenes."); });
    return () => { activo = false; };
  }, [estados, cuenta, desde, hasta, page, version]);

  const filtrar = (cambio: () => void) => { cambio(); setPage(1); };
  const alternar = (estado: string) =>
    filtrar(() => setEstados((previous) => ESTADOS_ORDEN.filter((e) => (e === estado ? !previous.includes(e) : previous.includes(e)))));

  const items = pagina?.items ?? [];
  const paginas = pagina ? Math.max(1, Math.ceil(pagina.total / pagina.pageSize)) : 1;

  return (
    <div className="grid content-start gap-3">
      <div className={`${sala.panel} grid gap-2 p-3`}>
        <fieldset className="m-0 flex flex-wrap gap-x-3 gap-y-1 border-0 p-0" aria-label="Estado de la orden">
          <legend className={`${sala.label} mb-1`}>Estado de la orden</legend>
          {ESTADOS_ORDEN.map((estado) => (
            <label key={estado} className="inline-flex items-center gap-1.5 text-sm">
              <input type="checkbox" checked={estados.includes(estado)} onChange={() => alternar(estado)} />
              {estado}
            </label>
          ))}
        </fieldset>
        <label className="grid gap-1">
          <span className="text-xs">Cuadrilla</span>
          <select className={sala.control} value={cuenta} onChange={(event) => filtrar(() => setCuenta(event.target.value))}>
            <option value="">Todas las cuadrillas</option>
            {cuadrillas.map((c) => <option key={c.idCuenta} value={c.idCuenta}>{nombreCuadrilla(c.nombre)}</option>)}
          </select>
        </label>
        <div className="grid grid-cols-2 gap-2">
          <label className="grid gap-1">
            <span className="text-xs">Desde</span>
            <input type="date" className={sala.control} value={desde} onChange={(event) => filtrar(() => setDesde(event.target.value))} />
          </label>
          <label className="grid gap-1">
            <span className="text-xs">Hasta</span>
            <input type="date" className={sala.control} value={hasta} onChange={(event) => filtrar(() => setHasta(event.target.value))} />
          </label>
        </div>
        <p className={`m-0 text-xs ${sala.dim}`}>Las fechas filtran la asignación, en hora de Santa Cruz.</p>
      </div>

      {error && <p role="alert" className={sala.error}>{error}</p>}
      {!pagina && !error && <p role="status" className={`m-0 text-sm ${sala.muted}`}>Cargando órdenes…</p>}
      {pagina && items.length === 0 && <p className={`m-0 text-sm ${sala.muted}`}>No hay órdenes con estos filtros.</p>}
      <ul aria-label="Órdenes de cuadrilla" className="m-0 grid list-none gap-2 p-0">
        {items.map((orden) => {
          const observada = orden.estado === "Observada";
          return (
            <li key={orden.id}>
              <button
                type="button"
                aria-pressed={orden.id === seleccionada}
                onClick={() => onSeleccionar(orden.id)}
                className={`grid w-full gap-1 rounded-lg border p-2.5 text-left text-sm ${observada ? "border-[#ff8a3d] bg-[#ff8a3d]/10" : "border-[var(--a-borde)] bg-[var(--a-panel)]"} ${orden.id === seleccionada ? "ring-2 ring-[var(--a-acento)]" : ""}`}
              >
                <span className="flex flex-wrap items-center gap-2">
                  <span className="rounded px-1.5 text-xs font-medium text-[#0a0d11]" style={{ background: COLOR_ESTADO_ORDEN[orden.estado] ?? "#8794a1" }}>{orden.estado}</span>
                  {observada && <span className="text-xs font-semibold text-[var(--a-tinta-aviso)]">Necesita atención</span>}
                  <span className="font-mono">{orden.incidente?.codigoSeguimiento ?? "Orden preventiva"}</span>
                </span>
                <span>{orden.incidente?.tipo ?? orden.tipo} · prioridad {orden.prioridad}</span>
                <span className={sala.muted}>{orden.cuadrilla ? nombreCuadrilla(orden.cuadrilla.nombre) : "Sin cuadrilla (cuenta eliminada)"} · asignada el {fechaHora(orden.fechaAsignacion)}</span>
              </button>
            </li>
          );
        })}
      </ul>
      {pagina && pagina.total > 0 && (
        <div className="flex flex-wrap items-center justify-between gap-2 text-xs">
          <span className={sala.muted}>Página {pagina.page} de {paginas} · {pagina.total === 1 ? "1 orden" : `${pagina.total} órdenes`}</span>
          <span className="flex gap-2">
            <button type="button" className={sala.secondary} disabled={page <= 1} onClick={() => setPage((p) => Math.max(1, p - 1))}>Anterior</button>
            <button type="button" className={sala.secondary} disabled={page >= paginas} onClick={() => setPage((p) => p + 1)}>Siguiente</button>
          </span>
        </div>
      )}
    </div>
  );
}
