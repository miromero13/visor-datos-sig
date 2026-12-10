import type { ReactNode } from "react";
import type { RestriccionSinRemapear, RestriccionVigente } from "@/Application/Services/alertaEquipo";
import { DarPorVencida } from "./DarPorVencida";
import { sala } from "./salaStyles";

interface RestriccionesResumenProps {
  vigentes: RestriccionVigente[] | null;
  sinRemapear: RestriccionSinRemapear[] | null;
  grafoNoDisponible: boolean;
  onAbrir: (idIncidente: string) => void;
  /** Validador or Administrador: may re-map or expire an un-remapped restriction. */
  puedeRevalidar: boolean;
  /** Restriction whose re-mapping form is open, and that form. */
  remapeando: number | null;
  formularioRemapeo: ReactNode;
  onRemapear: (restriccion: RestriccionSinRemapear) => void;
  onHecho: (mensaje: string, idRestriccion: number) => void;
}

/**
 * Active routing restrictions and the ones a road-network reload could not re-map (L22): routing ignores those until a
 * validator re-maps them to the loaded graph or gives them up as expired (`POST /api/restricciones/{id}/revalidar`).
 */
export function RestriccionesResumen({ vigentes, sinRemapear, grafoNoDisponible, onAbrir, puedeRevalidar, remapeando, formularioRemapeo, onRemapear, onHecho }: RestriccionesResumenProps) {
  if (grafoNoDisponible)
    return <p role="status" className={`m-0 text-sm ${sala.muted}`}>El ruteo todavía no tiene un grafo vial cargado: no hay restricciones que revisar.</p>;
  const bloqueos = vigentes?.filter((r) => r.tipo === "Bloqueo").length ?? 0;
  const penalizaciones = (vigentes?.length ?? 0) - bloqueos;
  const sinGeometria = vigentes?.filter((r) => !r.geometria).length ?? 0;
  return (
    <div className="grid gap-3 text-sm">
      {vigentes && (
        <p className="m-0">
          {vigentes.length === 0
            ? "No hay restricciones de ruteo vigentes."
            : `Tramos con restricción vigente: ${vigentes.length} (Bloqueo ${bloqueos} · Penalización ${penalizaciones}). En el mapa se dibujan sobre cada tramo.`}
          {sinGeometria > 0 && ` ${sinGeometria === 1 ? "1 tramo sin geometría" : `${sinGeometria} tramos sin geometría`} en la red vial vigente: no se dibuja.`}
        </p>
      )}
      {sinRemapear && sinRemapear.length > 0 && (
        <div role="alert" className="grid gap-2 rounded-lg border border-[var(--a-aviso)]/50 bg-[var(--a-aviso)]/10 p-3">
          <p className="m-0 font-semibold">
            {sinRemapear.length === 1 ? "1 restricción no se pudo re-mapear" : `${sinRemapear.length} restricciones no se pudieron re-mapear`} a la red vial nueva. El ruteo no las aplica.
          </p>
          <ul aria-label="Restricciones sin re-mapear" className="m-0 grid list-none gap-2 p-0">
            {sinRemapear.map((r) => (
              <li key={r.idRestriccion} className="grid gap-1.5">
                <span>Tramo <span className="font-mono">{r.idTramo}</span> · {r.tipo === "Penalizacion" ? "Penalización" : r.tipo}{r.incidente ? ` · ${r.incidente.tipo ?? "Incidente"}` : ""}</span>
                <span className="flex flex-wrap gap-2">
                  {r.incidente && <button type="button" className={sala.secondary} onClick={() => onAbrir(r.incidente!.id)}>Abrir {r.incidente.codigoSeguimiento}</button>}
                  {puedeRevalidar && remapeando !== r.idRestriccion && (
                    <button type="button" className={sala.secondary} aria-label={`Re-mapear la restricción del tramo ${r.idTramo}`} onClick={() => onRemapear(r)}>Re-mapear</button>
                  )}
                  {puedeRevalidar && <DarPorVencida restriccion={r} onHecho={onHecho} />}
                </span>
                {remapeando === r.idRestriccion && formularioRemapeo}
              </li>
            ))}
          </ul>
          <p className={`m-0 text-xs ${sala.muted}`}>
            {puedeRevalidar
              ? "Re-mapealas a tramos de la red vial vigente o dalas por vencidas."
              : "Re-mapearlas o darlas por vencidas es tarea de las personas validadoras."}
          </p>
        </div>
      )}
    </div>
  );
}
