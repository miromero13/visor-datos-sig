import type { RestriccionSinRemapear, RestriccionVigente } from "@/Application/Services/alertaEquipo";
import { sala } from "./salaStyles";

interface RestriccionesResumenProps {
  vigentes: RestriccionVigente[] | null;
  sinRemapear: RestriccionSinRemapear[] | null;
  grafoNoDisponible: boolean;
  onAbrir: (idIncidente: string) => void;
}

/**
 * Active routing restrictions and the ones a road-network reload could not re-map (L22): routing ignores those until
 * they are validated again, so validators must see them.
 */
export function RestriccionesResumen({ vigentes, sinRemapear, grafoNoDisponible, onAbrir }: RestriccionesResumenProps) {
  if (grafoNoDisponible)
    return <p role="status" className={`m-0 text-sm ${sala.muted}`}>El ruteo todavía no tiene un grafo vial cargado: no hay restricciones que revisar.</p>;
  const bloqueos = vigentes?.filter((r) => r.tipo === "Bloqueo").length ?? 0;
  const penalizaciones = (vigentes?.length ?? 0) - bloqueos;
  return (
    <div className="grid gap-3 text-sm">
      {vigentes && (
        <p className="m-0">
          {vigentes.length === 0
            ? "No hay restricciones de ruteo vigentes."
            : `Tramos con restricción vigente: ${vigentes.length} (Bloqueo ${bloqueos} · Penalización ${penalizaciones}). En el mapa se marcan en el incidente que las originó.`}
        </p>
      )}
      {sinRemapear && sinRemapear.length > 0 && (
        <div role="alert" className="grid gap-2 rounded-lg border border-[#f5b04a]/50 bg-[#f5b04a]/10 p-3">
          <p className="m-0 font-semibold">
            {sinRemapear.length === 1 ? "1 restricción no se pudo re-mapear" : `${sinRemapear.length} restricciones no se pudieron re-mapear`} a la red vial nueva. El ruteo no las aplica.
          </p>
          <ul aria-label="Restricciones sin re-mapear" className="m-0 grid list-none gap-1 p-0">
            {sinRemapear.map((r) => (
              <li key={r.idRestriccion} className="flex items-center justify-between gap-2">
                <span>Tramo <span className="font-mono">{r.idTramo}</span> · {r.tipo}{r.incidente ? ` · ${r.incidente.tipo ?? "Incidente"}` : ""}</span>
                {r.incidente && <button type="button" className={sala.secondary} onClick={() => onAbrir(r.incidente!.id)}>Abrir {r.incidente.codigoSeguimiento}</button>}
              </li>
            ))}
          </ul>
          <p className={`m-0 text-xs ${sala.muted}`}>Todavía no hay una acción para volver a validarlas desde el panel.</p>
        </div>
      )}
    </div>
  );
}
