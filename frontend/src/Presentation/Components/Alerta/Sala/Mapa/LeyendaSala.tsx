import type { ReactNode } from "react";
import type { CapaPanelSala } from "@/Infrastructure/Maps/alertaLayers";
import {
  COLOR_EJECUCION, COLOR_ORDEN_ABIERTA, COLOR_ORDEN_OBSERVADA, COLOR_SALA_ACENTO, COLOR_SALA_BLOQUEO, COLOR_SALA_PENALIZACION, COLOR_SALA_TRAMO_PROPUESTO,
} from "@/Infrastructure/Maps/alertaLayers";
import { LEYENDAS_ANALISIS_SALA } from "@/Infrastructure/Maps/salaCapasAnalisis";
import { COLORES_SIMBOLO } from "@/Infrastructure/Maps/salaSimbolos";

/** A service category switched on in the «Capas» panel, with its catalog name and point colour. */
export interface ServicioLeyenda { codigo: string; nombre: string; colorHex: string }

interface LeyendaSalaProps {
  visibles: Partial<Record<CapaPanelSala, boolean>>;
  /** Crews, orders and execution points are for reviewers only. */
  revisa: boolean;
  /** While the timeline replays, reports are the grey ones of that moment. */
  enVivo: boolean;
  conLineaTiempo: boolean;
  /** Service categories on the map; hospitals and fire stations keep their icon, the rest are points. */
  servicios?: readonly ServicioLeyenda[];
}

const entrada = "flex flex-none items-center gap-1.5";
const marca = (color: string) => <i aria-hidden="true" className="inline-block h-1.5 w-3.5 rounded-sm" style={{ background: color }} />;
/** One symbol and its text inside a pill (marked so the pill's entries can be read in order). */
const conEntrada = (children: ReactNode, key?: string) => <span key={key} data-entrada="" className={entrada}>{children}</span>;
const ICONOS_SERVICIO: Record<string, (typeof LEYENDAS_ANALISIS_SALA.servicios.entradas)[number]> = {
  Hospital: LEYENDAS_ANALISIS_SALA.servicios.entradas[0],
  Bomberos: LEYENDAS_ANALISIS_SALA.servicios.entradas[1],
};

/** Pill of an analysis layer: its short title and the same swatches the map draws (T66). */
const pastillaAnalisis = (capa: "susceptibilidad" | "concentracion" | "accesibilidad") => {
  const { titulo, descripcion, entradas } = LEYENDAS_ANALISIS_SALA[capa];
  return (
    <li title={descripcion}>
      <b className="flex-none font-semibold">{titulo}</b>
      {entradas.map((e) => conEntrada(<>{marca(e.color)}{e.etiqueta}</>, e.etiqueta))}
    </li>
  );
};

/**
 * Legend of design 01 (`.legend`, T58; T66 plan phase 14): a single line that adds one pill per active layer, with the
 * real symbols and colours of the Sala map (shapes by type, restrictions, crews, services and analysis classes). No demo text.
 */
export function LeyendaSala({ visibles, revisa, enVivo, conLineaTiempo, servicios = [] }: LeyendaSalaProps) {
  const reportes = visibles.reportes !== false;
  const restricciones = visibles.restricciones !== false;
  const cuadrillas = revisa && visibles.cuadrillas !== false && enVivo;
  const sugerido = conEntrada(<><span aria-hidden="true" className="h-0 w-4 border-t-2 border-dashed" style={{ borderColor: COLOR_SALA_TRAMO_PROPUESTO }} />Tramo sugerido o elegido</>);
  return (
    <ul aria-label="Leyenda del mapa"
      className={
        `pointer-events-none absolute left-[392px] right-[412px] z-[9] m-0 hidden list-none flex-nowrap gap-1.5 overflow-x-auto whitespace-nowrap p-0 text-[11.5px] lg:flex ${conLineaTiempo ? "bottom-[166px]" : "bottom-4"} ` +
        "[&>li]:pointer-events-auto [&>li]:flex [&>li]:flex-none [&>li]:items-center [&>li]:gap-2.5 [&>li]:rounded-full [&>li]:border [&>li]:border-[var(--a-borde)] [&>li]:bg-[var(--a-vidrio)] [&>li]:px-2.5 [&>li]:py-1 [&>li]:text-[var(--a-texto)]"
      }>
      {reportes && !enVivo && (
        <li>{conEntrada(<><span aria-hidden="true" className="size-2.5 rounded-full" style={{ background: COLORES_SIMBOLO.cerrado.relleno }} />Reporte en ese momento</>)}{conEntrada(<>○ anegada □ sumidero ◇ canal △ bloqueada</>)}</li>
      )}
      {reportes && enVivo && (
        <li>
          {conEntrada(<><span aria-hidden="true" className="size-2.5 rounded-full border-[1.6px]" style={{ borderColor: COLOR_SALA_ACENTO }} />Pendiente</>)}
          {conEntrada(<><span aria-hidden="true" className="size-2.5 rounded-full" style={{ background: COLORES_SIMBOLO.validado.relleno }} />Validado</>)}
          {conEntrada(<><span aria-hidden="true" className="size-2.5 rounded-full" style={{ background: COLORES_SIMBOLO.derivado.relleno }} />Derivado</>)}
          {conEntrada(<>○ anegada □ sumidero ◇ canal △ bloqueada</>)}
        </li>
      )}
      {restricciones && (
        <li>
          {conEntrada(<><span aria-hidden="true" className="h-1 w-4 rounded" style={{ background: COLOR_SALA_BLOQUEO }} />Tramo bloqueado</>)}
          {conEntrada(<><span aria-hidden="true" className="h-0 w-4 border-t-4 border-dashed" style={{ borderColor: COLOR_SALA_PENALIZACION }} />Tramo penalizado</>)}
          {enVivo && sugerido}
        </li>
      )}
      {!restricciones && enVivo && <li>{sugerido}</li>}
      {cuadrillas && (
        <li>
          {conEntrada(<><span aria-hidden="true" className="size-2.5 rounded-full border-[1.8px] border-[#0d1116] bg-[#e7edf3]" />Cuadrilla en turno</>)}
          {conEntrada(<><span aria-hidden="true" className="size-2.5 rounded-full border-[1.8px] border-dashed border-[#a2afbc] bg-[#0d1116]" />Cuadrilla sin conexión</>)}
          {conEntrada(<><span aria-hidden="true" className="size-3 rounded-full border-[3px]" style={{ borderColor: COLOR_ORDEN_ABIERTA }} />Orden de cuadrilla abierta</>)}
          {conEntrada(<><span aria-hidden="true" className="size-3 rounded-full border-[3px]" style={{ borderColor: COLOR_ORDEN_OBSERVADA }} />Orden observada: necesita atención</>)}
          {conEntrada(<><span aria-hidden="true" className="size-2.5 rounded-full border-2 border-[var(--a-fondo)]" style={{ background: COLOR_EJECUCION }} />Punto GPS de una ejecución</>)}
        </li>
      )}
      {servicios.length > 0 && (
        <li title={LEYENDAS_ANALISIS_SALA.servicios.descripcion}>
          {servicios.map((s) => {
            const icono = ICONOS_SERVICIO[s.codigo];
            return icono
              ? conEntrada(<><span aria-hidden="true" className="size-2.5 rounded-sm border border-[#0f172a]" style={{ background: icono.color }} />{icono.etiqueta}</>, s.codigo)
              : conEntrada(<><span aria-hidden="true" className="size-2.5 rounded-full border border-[#0f172a]" style={{ background: s.colorHex }} />{s.nombre}</>, s.codigo);
          })}
        </li>
      )}
      {visibles.susceptibilidad && pastillaAnalisis("susceptibilidad")}
      {visibles.concentracion && pastillaAnalisis("concentracion")}
      {visibles.accesibilidad && pastillaAnalisis("accesibilidad")}
    </ul>
  );
}
