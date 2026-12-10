import { useEffect, useState } from "react";
import { obtenerDetalle, resolver, textoLugar, type IncidenteEquipo, type RestriccionIncidente } from "@/Application/Services/alertaEquipo";
import { BandejaVacio } from "./BandejaVacio";
import { bandeja } from "./Bandeja/bandejaEstilos";
import { momentoLaPaz, textoRestriccion } from "./Bandeja/bandejaFormato";

interface BandejaValidadosProps {
  /** Published incidents (Validado, Derivado) of the Sala map. */
  incidentes: IncidenteEquipo[];
  ahora: Date;
  /** Resolving is offered to every team role that may resolve (the API decides). */
  puedeResolver: boolean;
  onAbrir: (id: string) => void;
  onHecho: (mensaje: string) => void;
}

/** Key of what a row shows: the restrictions of an incident only change when it is validated again or its end changes. */
const clave = (i: IncidenteEquipo) => `${i.id}|${i.estado}|${i.fechaValidacion ?? ""}|${i.vigenteHasta ?? ""}`;

/**
 * «Validados» tab (design 01 `.vrow`): code, type, the restriction really created (Bloqueo or Penalización ×N, read from
 * the incident detail), its segment, «vigente hasta HH:MM» or «hasta resolver», and «Resolver».
 */
export function BandejaValidados({ incidentes, ahora, puedeResolver, onAbrir, onHecho }: BandejaValidadosProps) {
  const [restricciones, setRestricciones] = useState<Record<string, RestriccionIncidente[]>>({});
  const [enCurso, setEnCurso] = useState<string | null>(null);
  const [errores, setErrores] = useState<Record<string, string>>({});
  const claves = incidentes.map(clave).join(",");

  useEffect(() => {
    let activo = true;
    for (const incidente of incidentes) {
      const k = clave(incidente);
      if (restricciones[k]) continue;
      obtenerDetalle(incidente.id)
        .then((detalle) => { if (activo) setRestricciones((previas) => ({ ...previas, [k]: detalle.restricciones.filter((r) => r.activa) })); })
        .catch(() => { /* the row keeps what the list knows */ });
    }
    return () => { activo = false; };
    // Only a different set of incidents asks again.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [claves]);

  async function resolverIncidente(incidente: IncidenteEquipo) {
    setEnCurso(incidente.id);
    setErrores((previos) => ({ ...previos, [incidente.id]: "" }));
    try {
      await resolver(incidente.id);
      onHecho(`Incidente ${incidente.codigoSeguimiento} resuelto.`);
    } catch (cause) {
      setErrores((previos) => ({ ...previos, [incidente.id]: cause instanceof Error && cause.message ? cause.message : "No pudimos resolver el incidente." }));
    } finally {
      setEnCurso(null);
    }
  }

  if (incidentes.length === 0)
    return <BandejaVacio titulo="Sin restricciones vigentes" texto="Las restricciones aparecen acá cuando validás un reporte." />;

  return (
    <ul aria-label="Incidentes validados" className="m-0 list-none p-0">
      {incidentes.map((incidente) => {
        const propias = restricciones[clave(incidente)];
        const primera = propias?.[0];
        const lugar = textoLugar(incidente.calle, incidente.barrio);
        const tramo = propias === undefined
          ? lugar
          : propias.length === 0
            ? (lugar ? `${lugar} · Sin restricción de ruteo` : "Sin restricción de ruteo")
            : lugar ?? (propias.length === 1 ? `Tramo ${propias[0].idTramo}` : `${propias.length} tramos`);
        const fin = incidente.vigenteHasta ? `vigente hasta ${momentoLaPaz(new Date(incidente.vigenteHasta), ahora)}` : "hasta resolver";
        const tipo = primera && (primera.tipo === "Bloqueo" || primera.tipo === "Penalizacion") ? primera.tipo : null;
        return (
          <li key={incidente.id} aria-label={incidente.codigoSeguimiento} className={bandeja.filaValidada}>
            <div>
              <button type="button" aria-label={`Abrir ${incidente.codigoSeguimiento}`} className="border-0 bg-transparent p-0 font-mono text-[13px] font-bold text-[var(--a-acento)] hover:underline" onClick={() => onAbrir(incidente.id)}>
                {incidente.codigoSeguimiento}
              </button>{" "}
              {incidente.tipo ?? "Incidente"}
              {tipo && <span className={`${bandeja.etiqueta} ${tipo === "Bloqueo" ? bandeja.etiquetaBloqueo : bandeja.etiquetaPenal}`}>{textoRestriccion(tipo, primera?.factor)}</span>}
            </div>
            {puedeResolver ? (
              <button type="button" className={`${bandeja.boton} row-span-2 h-8 self-center`} aria-busy={enCurso === incidente.id} disabled={enCurso === incidente.id} onClick={() => void resolverIncidente(incidente)}>Resolver</button>
            ) : <span className="row-span-2" />}
            <div className={bandeja.meta}>{tramo ? `${tramo} · ${fin}` : fin}</div>
            {errores[incidente.id] && <p role="alert" className={`${bandeja.errorCampo} col-span-2`}>{errores[incidente.id]}</p>}
          </li>
        );
      })}
    </ul>
  );
}
