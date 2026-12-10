import { useEffect, useRef } from "react";
import type { CapaPanelSala, GrupoCapaSala } from "@/Infrastructure/Maps/alertaLayers";
import { FILAS_CAPAS_SALA, filasSentinel, type CapaSentinel, type FuenteSentinel } from "./Mapa/capasSala";
import type { TipoServicioCatalogoApi } from "@/Application/Services/alertaAnalisis";
import { sala } from "./salaStyles";

/**
 * «Capas» popover of the Sala (design 01, T41c): one switch per map layer group plus critical service categories.
 * With `panel` (T54, S29 item 11) it shows the artboard rows instead: reports, restrictions, crews, services,
 * susceptibility, Gi* and accessibility, plus Sentinel rows only for a configured source.
 */
export interface PanelCapasSala {
  visibles: Partial<Record<CapaPanelSala, boolean>>;
  onCambiar: (capa: CapaPanelSala, visible: boolean) => void;
  /** Published Sentinel scenes (none until plan phase 7): a row appears only for a source given here. */
  sentinel?: Partial<Record<CapaSentinel, FuenteSentinel>>;
  /** Loading or error note under a row (analysis layers load on demand). */
  estados?: Partial<Record<CapaPanelSala, { cargando?: boolean; error?: string; nota?: string | null }>>;
  /** Opens the full analysis (scenarios, computations and sources) in the Sala (D3: the former «Análisis» tab). */
  onAbrirAnalisis?: () => void;
}

const CAPAS: Record<GrupoCapaSala, { etiqueta: string; descripcion: string }> = {
  incidentes: { etiqueta: "Incidentes", descripcion: "Reportes por estado: pendiente, validado o derivado" },
  restricciones: { etiqueta: "Restricciones de ruteo", descripcion: "Tramos bloqueados (línea continua) y penalizados (punteada)" },
  ordenes: { etiqueta: "Órdenes de cuadrilla", descripcion: "Anillo en el incidente de cada orden asignada u observada" },
  ejecuciones: { etiqueta: "Puntos GPS de ejecuciones", descripcion: "Dónde registró la cuadrilla cada ejecución de la orden abierta" },
};

export function CapasSala({
  abierta,
  onCerrar,
  visibles,
  onCambiar,
  grupos,
  tiposServicio,
  serviciosVisibles,
  onCambiarServicio,
  onCambiarTodosServicios,
  panel,
}: {
  abierta: boolean;
  onCerrar: () => void;
  visibles?: Record<GrupoCapaSala, boolean>;
  onCambiar?: (grupo: GrupoCapaSala, visible: boolean) => void;
  grupos?: GrupoCapaSala[];
  panel?: PanelCapasSala;
  tiposServicio?: TipoServicioCatalogoApi[];
  serviciosVisibles?: Record<string, boolean>;
  onCambiarServicio?: (codigo: string, visible: boolean) => void;
  onCambiarTodosServicios?: (visible: boolean) => void;
}) {
  const contenedor = useRef<HTMLDivElement>(null);
  const cerrar = useRef(onCerrar);
  cerrar.current = onCerrar;

  useEffect(() => {
    if (!abierta) return;
    const alPresionar = (e: KeyboardEvent) => { if (e.key === "Escape") cerrar.current(); };
    const alTocar = (e: PointerEvent) => { if (contenedor.current && e.target instanceof Node && !contenedor.current.contains(e.target)) cerrar.current(); };
    document.addEventListener("keydown", alPresionar);
    document.addEventListener("pointerdown", alTocar);
    return () => {
      document.removeEventListener("keydown", alPresionar);
      document.removeEventListener("pointerdown", alTocar);
    };
  }, [abierta]);

  if (!abierta) return null;
  const conServicios = Boolean(tiposServicio?.length && serviciosVisibles && onCambiarServicio);

  return (
    <div ref={contenedor} role="dialog" aria-label="Capas del mapa"
      className={`${sala.glass} max-h-[75dvh] w-[340px] overflow-y-auto p-3 text-[var(--a-texto)]`}>
      <h2 className="mx-1 mb-2 mt-0.5 text-[13px] font-semibold text-[var(--a-tenue)]">Capas del mapa</h2>
      {panel && (
        <div className="flex flex-col">
          {[...FILAS_CAPAS_SALA, filasSentinel(panel.sentinel)].filter((bloque) => bloque.length > 0).map((bloque, i) => (
            <div key={bloque[0].capa} className={i > 0 ? `mx-1 mt-1.5 border-t ${sala.borde} pt-1.5` : ""}>
              {bloque.map((fila) => {
                const estado = panel.estados?.[fila.capa];
                return (
                  <label key={fila.capa} className="flex cursor-pointer items-start gap-2.5 rounded-lg p-2 text-[13px] hover:bg-[var(--a-hover)]">
                    <input type="checkbox" className="mt-[3px] accent-[var(--a-acento)]" checked={Boolean(panel.visibles[fila.capa])}
                      onChange={(e) => panel.onCambiar(fila.capa, e.target.checked)} />
                    <span>
                      <span>{fila.etiqueta}</span>
                      <small className="block text-[11.5px] text-[var(--a-tenue)]">{fila.descripcion}</small>
                      {estado?.cargando && <small className="block text-[11.5px] text-[var(--a-debil)]">Cargando…</small>}
                      {estado?.error && <small className="block text-[11.5px] text-[var(--a-tinta-peligro)]">{estado.error}</small>}
                      {estado?.nota && !estado.error && <small className="block text-[11.5px] text-[var(--a-debil)]">{estado.nota}</small>}
                    </span>
                  </label>
                );
              })}
            </div>
          ))}
          {panel.onAbrirAnalisis && (
            <div className={`mx-1 mt-1.5 border-t ${sala.borde} pt-2`}>
              <button type="button" className={`${sala.secondary} h-8 w-full text-xs`} onClick={panel.onAbrirAnalisis}>Abrir el análisis detallado: escenarios, cálculos y fuentes</button>
            </div>
          )}
        </div>
      )}
      <div className="flex flex-col">
        {!panel && visibles && onCambiar && (grupos ?? []).map((grupo) => {
          const visible = visibles[grupo];
          return (
            <button key={grupo} type="button" aria-pressed={visible} onClick={() => onCambiar(grupo, !visible)}
              className="flex items-start gap-2.5 rounded-lg p-2 text-left text-[13px] hover:bg-[var(--a-hover)] focus-visible:outline focus-visible:outline-2 focus-visible:outline-[var(--a-acento)]">
              <i aria-hidden="true" className={`mt-0.5 inline-flex h-4 w-7 shrink-0 items-center rounded-full border p-0.5 transition-colors ${visible ? "border-[var(--a-acento)] bg-[var(--a-acento)]/30" : "border-[var(--a-borde-fuerte)] bg-[var(--a-hover)]"}`}>
                <b className={`block h-2.5 w-2.5 rounded-full transition-transform ${visible ? "translate-x-3 bg-[var(--a-acento)]" : "bg-[var(--a-debil)]"}`} />
              </i>
              <div className="flex-1"><span>{CAPAS[grupo].etiqueta}</span><small className="block text-[11.5px] text-[var(--a-tenue)]">{CAPAS[grupo].descripcion}</small></div>
            </button>
          );
        })}
      </div>

      {conServicios && tiposServicio && serviciosVisibles && onCambiarServicio && (
        <div className={`mt-2 border-t ${sala.borde} pt-2.5`}>
          <div className="mx-1 mb-1.5 flex items-center justify-between gap-2">
            <h3 className="m-0 text-[12px] font-semibold uppercase tracking-wide text-[var(--a-tenue)]">Servicios e infraestructura</h3>
            {onCambiarTodosServicios && (
              <div className="flex gap-2 text-[11px]">
                <button type="button" className="text-[var(--a-acento)] hover:underline" onClick={() => onCambiarTodosServicios(true)}>Todos</button>
                <button type="button" className="text-[var(--a-tenue)] hover:underline" onClick={() => onCambiarTodosServicios(false)}>Ninguno</button>
              </div>
            )}
          </div>
          <div className="flex flex-col">
            {tiposServicio.map((t) => {
              const visible = Boolean(serviciosVisibles[t.codigo]);
              return (
                <button key={t.codigo} type="button" aria-pressed={visible} onClick={() => onCambiarServicio(t.codigo, !visible)}
                  className="flex items-center gap-2.5 rounded-lg px-2 py-1.5 text-left text-[12.5px] hover:bg-[var(--a-hover)] focus-visible:outline focus-visible:outline-2 focus-visible:outline-[var(--a-acento)]">
                  <i aria-hidden="true" className={`inline-flex h-4 w-7 shrink-0 items-center rounded-full border p-0.5 transition-colors ${visible ? "border-[var(--a-acento)] bg-[var(--a-acento)]/30" : "border-[var(--a-borde-fuerte)] bg-[var(--a-hover)]"}`}>
                    <b className={`block h-2.5 w-2.5 rounded-full transition-transform ${visible ? "translate-x-3 bg-[var(--a-acento)]" : "bg-[var(--a-debil)]"}`} />
                  </i>
                  <span aria-hidden="true" className="size-2.5 shrink-0 rounded-full border border-[var(--a-borde-fuerte)]" style={{ background: t.colorHex }} />
                  <span className="min-w-0 flex-1 truncate">{t.nombre}</span>
                  {typeof t.cantidad === "number" && (
                    <span className="shrink-0 font-mono text-[11px] text-[var(--a-debil)]">{t.cantidad}</span>
                  )}
                </button>
              );
            })}
          </div>
        </div>
      )}
    </div>
  );
}
