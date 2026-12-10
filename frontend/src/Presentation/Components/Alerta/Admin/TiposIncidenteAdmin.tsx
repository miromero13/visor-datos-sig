import { useEffect, useState } from "react";
import { CATEGORIAS_INCIDENTE, listarTipos, type TipoAdmin } from "@/Application/Services/alertaAdmin";
import { ui } from "@/Presentation/Components/Alerta/temaAlerta";
import { TipoIncidenteForm } from "./TipoIncidenteForm";

/**
 * «Tipos de incidente» of the administration (T34, T35, D41): every type of `GET /api/admin/tipos-incidente` with its
 * saved default duration, penalty factor, radius and priority, one form per type, grouped by category.
 */
export function TiposIncidenteAdmin() {
  const [tipos, setTipos] = useState<TipoAdmin[] | null>(null);
  const [error, setError] = useState("");

  useEffect(() => {
    let vigente = true;
    listarTipos()
      .then((lista) => { if (vigente) setTipos(lista); })
      .catch((cause) => { if (vigente) setError(cause instanceof Error ? cause.message : "No pudimos cargar los tipos de incidente."); });
    return () => { vigente = false; };
  }, []);

  return (
    <div className="grid gap-3">
      <h2 className="m-0 text-lg font-semibold">Tipos de incidente</h2>
      <p className={`m-0 text-sm ${ui.tenue}`}>
        Canal desbordado y sumidero tapado no se pueden validar hasta que cargues su factor de penalización y su radio. El factor va
        en milésimas: 1000 = sin recargo, 2000 = el doble de tiempo de viaje. Si dejás el factor, el radio o la vigencia en blanco,
        se mantiene el valor guardado. Cada cambio de vigencia queda registrado. Para recalibrar la vigencia, mirá el tiempo observado en
        «Métricas».
      </p>
      {error && <p role="alert" className={ui.error}>{error}</p>}
      {!tipos && !error && <p role="status" className={`m-0 text-sm ${ui.tenue}`}>Cargando tipos de incidente…</p>}
      {tipos && tipos.length === 0 && <p className={`m-0 text-sm ${ui.tenue}`}>No hay tipos de incidente cargados.</p>}
      {tipos && CATEGORIAS_INCIDENTE.map(({ categoria, nombre }) => {
        const delGrupo = tipos.filter((t) => t.categoria === categoria);
        if (delGrupo.length === 0) return null;
        return (
          <section key={categoria} aria-labelledby={`categoria-${categoria}`} className="grid gap-2">
            <h3 id={`categoria-${categoria}`} className={`${ui.etiqueta} m-0`}>{nombre}</h3>
            {delGrupo.map((tipo) => <TipoIncidenteForm key={tipo.idTipo} tipo={tipo} />)}
          </section>
        );
      })}
    </div>
  );
}
