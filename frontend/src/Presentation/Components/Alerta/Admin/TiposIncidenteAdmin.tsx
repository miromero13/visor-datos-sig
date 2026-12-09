import { useEffect, useState } from "react";
import { getCatalogo, type CatalogoIncidentes } from "@/Application/Services/alertaPublic";
import { sala } from "@/Presentation/Components/Alerta/Sala/salaStyles";
import { TipoIncidenteForm } from "./TipoIncidenteForm";

/**
 * «Tipos de incidente» of the administration (T34, D41): the catalog of `GET /api/public/tipos-incidente`, one form per
 * type. The catalog does not carry the stored penalty factor and radius, so those fields start empty and an empty field
 * changes nothing.
 */
export function TiposIncidenteAdmin() {
  const [catalogo, setCatalogo] = useState<CatalogoIncidentes | null>(null);
  const [error, setError] = useState("");

  useEffect(() => {
    const controller = new AbortController();
    getCatalogo(controller.signal)
      .then(setCatalogo)
      .catch((cause) => { if (!controller.signal.aborted) setError(cause instanceof Error ? cause.message : "No pudimos cargar el catálogo."); });
    return () => controller.abort();
  }, []);

  return (
    <div className="grid gap-3">
      <h2 className="m-0 text-lg font-semibold">Tipos de incidente</h2>
      <p className={`m-0 text-sm ${sala.muted}`}>
        Canal desbordado y sumidero tapado no se pueden validar hasta que cargues su factor de penalización y su radio. El factor va
        en milésimas: 1000 = sin recargo, 2000 = el doble de tiempo de viaje. El catálogo no informa el factor ni el radio ya
        cargados: un campo vacío no cambia el valor guardado. Cada cambio de vigencia queda registrado.
      </p>
      {error && <p role="alert" className={sala.error}>{error}</p>}
      {!catalogo && !error && <p role="status" className={`m-0 text-sm ${sala.muted}`}>Cargando tipos de incidente…</p>}
      {catalogo?.categorias.map((categoria) => (
        <section key={categoria.categoria} aria-labelledby={`categoria-${categoria.categoria}`} className="grid gap-2">
          <h3 id={`categoria-${categoria.categoria}`} className={`${sala.label} m-0`}>{categoria.nombre}</h3>
          {categoria.tipos.length === 0 && <p className={`m-0 text-sm ${sala.muted}`}>Sin tipos en esta categoría.</p>}
          {categoria.tipos.map((tipo) => <TipoIncidenteForm key={tipo.idTipo} tipo={tipo} />)}
        </section>
      ))}
    </div>
  );
}
