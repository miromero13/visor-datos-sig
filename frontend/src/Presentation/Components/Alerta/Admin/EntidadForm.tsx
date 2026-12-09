import { useState, type FormEvent } from "react";
import { actualizarEntidad, crearEntidad, type DatosEntidad, type EntidadAdmin } from "@/Application/Services/alertaAdmin";
import { sala } from "@/Presentation/Components/Alerta/Sala/salaStyles";

interface EntidadFormProps {
  /** The entity to edit; without it the form creates a new one. */
  entidad?: EntidadAdmin;
  onGuardada: (entidad: EntidadAdmin, creada: boolean) => void;
  onCancelar?: () => void;
}

const opcional = (valor: string) => (valor.trim() ? valor.trim() : null);

/**
 * Create or edit a responsible entity (`POST /api/admin/entidades`, `PUT /api/admin/entidades/{id}`; T34). Every field
 * starts empty for a new entity: nothing is suggested. The API validates (name, http(s) URL, a verified entity needs its
 * official source) and its messages are shown as returned.
 */
export function EntidadForm({ entidad, onGuardada, onCancelar }: EntidadFormProps) {
  const [nombre, setNombre] = useState(entidad?.nombre ?? "");
  const [url, setUrl] = useState(entidad?.canalOficialUrl ?? "");
  const [texto, setTexto] = useState(entidad?.canalOficialTexto ?? "");
  const [verificado, setVerificado] = useState(entidad?.verificado ?? false);
  const [fuente, setFuente] = useState(entidad?.fuenteVerificacion ?? "");
  const [activa, setActiva] = useState(entidad?.activa ?? true);
  const [pending, setPending] = useState(false);
  const [error, setError] = useState("");
  const id = entidad ? `entidad-${entidad.idEntidad}` : "entidad-nueva";

  async function enviar(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setPending(true);
    setError("");
    const datos: DatosEntidad = { nombre: nombre.trim(), canalOficialUrl: opcional(url), canalOficialTexto: opcional(texto), verificado, fuenteVerificacion: opcional(fuente), activa };
    try {
      const guardada = entidad ? await actualizarEntidad(entidad.idEntidad, datos) : await crearEntidad(datos);
      if (!entidad) { setNombre(""); setUrl(""); setTexto(""); setVerificado(false); setFuente(""); setActiva(true); }
      onGuardada(guardada, !entidad);
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : "No pudimos guardar la entidad.");
    } finally {
      setPending(false);
    }
  }

  return (
    <form aria-label={entidad ? `Editar entidad ${entidad.nombre}` : "Nueva entidad"} className={`${sala.panel} grid gap-2 p-3 text-sm`} onSubmit={(event) => void enviar(event)}>
      <h3 className={`${sala.label} m-0`}>{entidad ? `Editar «${entidad.nombre}»` : "Nueva entidad"}</h3>
      <label className="grid gap-1" htmlFor={`${id}-nombre`}>
        <span className="text-xs">Nombre</span>
        <input id={`${id}-nombre`} className={sala.control} value={nombre} maxLength={150} required onChange={(event) => setNombre(event.target.value)} />
      </label>
      <label className="grid gap-1" htmlFor={`${id}-url`}>
        <span className="text-xs">Enlace del canal oficial (opcional)</span>
        <input id={`${id}-url`} type="url" className={sala.control} value={url} maxLength={500} onChange={(event) => setUrl(event.target.value)} />
      </label>
      <label className="grid gap-1" htmlFor={`${id}-texto`}>
        <span className="text-xs">Texto del canal oficial (opcional)</span>
        <input id={`${id}-texto`} className={sala.control} value={texto} maxLength={300} onChange={(event) => setTexto(event.target.value)} />
      </label>
      <label className="flex items-center gap-2" htmlFor={`${id}-verificado`}>
        <input id={`${id}-verificado`} type="checkbox" checked={verificado} onChange={(event) => setVerificado(event.target.checked)} />
        <span>Verificada con una fuente oficial</span>
      </label>
      <label className="grid gap-1" htmlFor={`${id}-fuente`}>
        <span className="text-xs">Fuente de verificación</span>
        <input id={`${id}-fuente`} className={sala.control} value={fuente} maxLength={500} aria-describedby={`${id}-fuente-ayuda`} onChange={(event) => setFuente(event.target.value)} />
      </label>
      <span id={`${id}-fuente-ayuda`} className={`-mt-1 text-xs ${sala.dim}`}>Obligatoria para marcarla como verificada: dónde confirmaste el canal oficial.</span>
      <label className="flex items-center gap-2" htmlFor={`${id}-activa`}>
        <input id={`${id}-activa`} type="checkbox" checked={activa} onChange={(event) => setActiva(event.target.checked)} />
        <span>Activa (el equipo puede derivarle incidentes)</span>
      </label>
      {error && <p role="alert" className={sala.error}>{error}</p>}
      <div className="flex flex-wrap gap-2">
        <button type="submit" className={sala.primary} disabled={pending}>{pending ? "Guardando…" : entidad ? "Guardar cambios" : "Crear entidad"}</button>
        {onCancelar && <button type="button" className={sala.secondary} onClick={onCancelar}>Cancelar</button>}
      </div>
    </form>
  );
}
