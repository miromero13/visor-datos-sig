import { useEffect, useState } from "react";
import { actualizarEntidad, listarEntidades, type EntidadAdmin } from "@/Application/Services/alertaAdmin";
import { enlaceOficial } from "@/Application/Services/alertaPublic";
import { sala } from "@/Presentation/Components/Alerta/Sala/salaStyles";
import { EntidadForm } from "./EntidadForm";

const estadoEntidad = (e: EntidadAdmin) =>
  `${e.activa ? "Activa" : "Inactiva"} · ${e.verificado ? `Verificada${e.fuenteVerificacion ? ` (${e.fuenteVerificacion})` : ""}` : "Sin verificar"}`;

/**
 * «Entidades responsables» of the administration (T34, D27, D28, P12): list, create, edit, activate and deactivate.
 * The list starts empty until someone loads real entities with their official channel; nothing is suggested.
 */
export function EntidadesAdmin() {
  const [entidades, setEntidades] = useState<EntidadAdmin[] | null>(null);
  const [error, setError] = useState("");
  const [aviso, setAviso] = useState("");
  const [editando, setEditando] = useState<EntidadAdmin | null>(null);
  const [pendiente, setPendiente] = useState<number | null>(null);

  useEffect(() => {
    let activo = true;
    listarEntidades()
      .then((items) => { if (activo) setEntidades(items); })
      .catch((cause) => { if (activo) setError(cause instanceof Error ? cause.message : "No pudimos cargar las entidades."); });
    return () => { activo = false; };
  }, []);

  const reemplazar = (entidad: EntidadAdmin) =>
    setEntidades((previas) => (previas?.some((e) => e.idEntidad === entidad.idEntidad) ? previas.map((e) => (e.idEntidad === entidad.idEntidad ? entidad : e)) : [...(previas ?? []), entidad]));

  async function alternar(entidad: EntidadAdmin) {
    setPendiente(entidad.idEntidad);
    setError("");
    setAviso("");
    try {
      const guardada = await actualizarEntidad(entidad.idEntidad, {
        nombre: entidad.nombre, canalOficialUrl: entidad.canalOficialUrl, canalOficialTexto: entidad.canalOficialTexto,
        verificado: entidad.verificado, fuenteVerificacion: entidad.fuenteVerificacion, activa: !entidad.activa,
      });
      reemplazar(guardada);
      setAviso(`Entidad «${guardada.nombre}» ${guardada.activa ? "activada" : "desactivada"}.`);
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : "No pudimos guardar la entidad.");
    } finally {
      setPendiente(null);
    }
  }

  return (
    <div className="grid gap-3">
      <h2 className="m-0 text-lg font-semibold">Entidades responsables</h2>
      <p className={`m-0 text-sm ${sala.muted}`}>
        El equipo deriva incidentes solo a entidades activas, y el mapa público muestra su canal oficial. Marcá una entidad como
        verificada solo con la fuente oficial donde confirmaste el canal.
      </p>
      <p role="status" aria-live="polite" className="m-0 text-sm text-[#5fd4e6] empty:hidden">{aviso}</p>
      {error && <p role="alert" className={sala.error}>{error}</p>}
      {!entidades && !error && <p role="status" className={`m-0 text-sm ${sala.muted}`}>Cargando entidades…</p>}
      {entidades && entidades.length === 0 && (
        <p className={`m-0 text-sm ${sala.muted}`}>Todavía no hay entidades responsables cargadas. Cargá cada una con su nombre y su canal oficial: Alerta Cruceña no sugiere entidades ni contactos.</p>
      )}
      {entidades && entidades.length > 0 && (
        <ul aria-label="Entidades responsables" className="m-0 grid list-none gap-2 p-0">
          {entidades.map((e) => {
            const enlace = enlaceOficial(e.canalOficialUrl);
            return (
              <li key={e.idEntidad} className={`${sala.panel} grid gap-1 p-3 text-sm`}>
                <strong>{e.nombre}</strong>
                <span className={`text-xs ${sala.muted}`}>{estadoEntidad(e)}</span>
                {enlace ? (
                  <a href={enlace} target="_blank" rel="noreferrer" className="w-fit text-xs text-[#5fd4e6] underline">{e.canalOficialTexto ?? enlace}</a>
                ) : e.canalOficialTexto ? (
                  <span className="text-xs">{e.canalOficialTexto}</span>
                ) : (
                  <span className={`text-xs ${sala.dim}`}>Sin canal oficial cargado.</span>
                )}
                <div className="flex flex-wrap gap-2">
                  <button type="button" className={sala.secondary} onClick={() => { setAviso(""); setEditando(e); }}>Editar</button>
                  <button type="button" className={e.activa ? sala.danger : sala.secondary} disabled={pendiente === e.idEntidad} onClick={() => void alternar(e)}>{e.activa ? "Desactivar" : "Activar"}</button>
                </div>
              </li>
            );
          })}
        </ul>
      )}
      {editando ? (
        <EntidadForm
          key={editando.idEntidad}
          entidad={editando}
          onGuardada={(entidad) => { reemplazar(entidad); setEditando(null); setAviso(`Entidad «${entidad.nombre}» guardada.`); }}
          onCancelar={() => setEditando(null)}
        />
      ) : (
        <EntidadForm onGuardada={(entidad) => { reemplazar(entidad); setAviso(`Entidad «${entidad.nombre}» creada.`); }} />
      )}
    </div>
  );
}
