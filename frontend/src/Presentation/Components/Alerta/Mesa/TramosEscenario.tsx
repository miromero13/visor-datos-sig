import type { TramoEscenario } from "@/Application/Services/escenarios";
import { COLOR_BLOQUEO, COLOR_PENALIZACION } from "@/Infrastructure/Maps/escenarioLayers";
import { formatoTramo, vigencia } from "./mesaFormato";
import { mesa } from "./mesaStyles";

interface Props {
  tramos: TramoEscenario[];
  instante: Date;
  /** Segment IDs the engine did not find in the graph. */
  desconocidos: number[];
  onQuitar: (idTramo: number) => void;
  onRestablecer: () => void;
}

/** Scenario segments split by origin: copied from active restrictions or added by hand in the Mesa. */
export function TramosEscenario({ tramos, instante, desconocidos, onQuitar, onRestablecer }: Props) {
  const grupos = [
    { origen: "vigente" as const, titulo: "De restricciones vigentes", vacio: "No hay restricciones vigentes en el escenario." },
    { origen: "manual" as const, titulo: "Agregados a mano", vacio: "Todavía no agregaste tramos a mano." },
  ];
  return (
    <section aria-labelledby="mesa-tramos-titulo" className={`${mesa.panel} grid gap-3`}>
      <div className="flex items-center justify-between gap-2">
        <h2 id="mesa-tramos-titulo" className="m-0 text-sm font-semibold">Tramos en el escenario</h2>
        <button type="button" className={mesa.secondary} onClick={onRestablecer}>Restablecer restricciones vigentes</button>
      </div>
      {grupos.map((g) => {
        const items = tramos.filter((t) => t.origen === g.origen);
        const idLista = `mesa-tramos-${g.origen}`;
        return (
          <div key={g.origen} className="grid gap-1">
            <p id={idLista} className={mesa.label}>{g.titulo}</p>
            {items.length === 0 ? (
              <p className={`m-0 text-sm ${mesa.muted}`}>{g.vacio}</p>
            ) : (
              <ul aria-labelledby={idLista} className="m-0 grid list-none gap-1 p-0">
                {items.map((t) => (
                  <li key={`${t.idTramo}-${t.tipo}`} className="flex items-start justify-between gap-2 rounded-lg border border-[#d4dbe2] bg-white px-2 py-1.5">
                    <span className="grid gap-0.5">
                      <span className="inline-flex items-center gap-2 text-sm font-medium">
                        <span aria-hidden="true" className="inline-block h-1 w-4 rounded" style={{ background: t.tipo === "Bloqueo" ? COLOR_BLOQUEO : COLOR_PENALIZACION }} />
                        {formatoTramo(t)}
                      </span>
                      <span className={`text-xs ${mesa.dim}`}>{vigencia(t, instante)}{desconocidos.includes(t.idTramo) ? " · no está en este grafo" : ""}</span>
                    </span>
                    <button type="button" className="text-xs text-[#1f5fd6] underline" aria-label={`Quitar tramo ${t.idTramo} del escenario`} onClick={() => onQuitar(t.idTramo)}>Quitar</button>
                  </li>
                ))}
              </ul>
            )}
          </div>
        );
      })}
    </section>
  );
}
