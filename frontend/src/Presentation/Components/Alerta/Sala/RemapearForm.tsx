import { useEffect, useRef, useState, type FormEvent } from "react";
import { obtenerTramos, revalidarRestriccion, type RestriccionSinRemapear, type TramosGeoJson } from "@/Application/Services/alertaEquipo";
import type { EstadoMotorSala } from "@/Presentation/Hooks/useMotorSala";
import { sala } from "./salaStyles";

interface RemapearFormProps {
  restriccion: RestriccionSinRemapear;
  tramos: number[];
  onTramos: (tramos: number[]) => void;
  /** Picking segments by tapping the map. */
  eligiendo: boolean;
  onEligiendo: (eligiendo: boolean) => void;
  motor: EstadoMotorSala;
  /** Message of the last map tap (for example, no segment near). */
  avisoMapa: string;
  /** Geometry of the picked segments, to draw them on the map. */
  onGeometria: (tramos: TramosGeoJson | null) => void;
  onHecho: (mensaje: string) => void;
  onCancelar: () => void;
}

const nombre = (r: RestriccionSinRemapear) => `la restricción del tramo ${r.idTramo}`;
const leerIds = (texto: string) => texto.split(/[\s,;]+/).filter(Boolean);

/**
 * Re-map a restriction the road-network reload could not move (L22) to segments of the loaded graph:
 * `POST /api/restricciones/{id}/revalidar` with `{ accion: "remapear", tramos }`. Segments come from their id (checked
 * with `GET /api/tramos`) or from the map (snapped by alerta-core in the browser), with the segment nearest to the
 * incident as a suggestion. The new restriction keeps type, factor, end and incident.
 */
export function RemapearForm({ restriccion, tramos, onTramos, eligiendo, onEligiendo, motor, avisoMapa, onGeometria, onHecho, onCancelar }: RemapearFormProps) {
  const [anterior, setAnterior] = useState("");
  const [texto, setTexto] = useState("");
  const [aviso, setAviso] = useState("");
  const [faltantes, setFaltantes] = useState<number[]>([]);
  const [pending, setPending] = useState(false);
  const [error, setError] = useState("");
  const geometria = useRef(onGeometria);
  geometria.current = onGeometria;

  useEffect(() => {
    let activo = true;
    obtenerTramos([restriccion.idTramo])
      .then((r) => {
        if (!activo) return;
        setAnterior(r.desconocidos.includes(restriccion.idTramo)
          ? `El tramo ${restriccion.idTramo} ya no está en la red vial vigente.`
          : `El tramo ${restriccion.idTramo} sigue en la red vial vigente, pero la restricción quedó en la instantánea anterior.`);
      })
      .catch(() => { /* the form still works by id or on the map */ });
    return () => { activo = false; };
  }, [restriccion.idTramo]);

  const clave = tramos.join(",");
  useEffect(() => {
    let activo = true;
    if (tramos.length === 0) { geometria.current(null); setFaltantes([]); return; }
    obtenerTramos(tramos)
      .then((r) => { if (activo) { geometria.current(r); setFaltantes(r.desconocidos); } })
      .catch((cause) => { if (activo) setError(cause instanceof Error ? cause.message : "No pudimos dibujar los tramos elegidos."); });
    return () => { activo = false; };
    // The ids, not the array identity, decide what to draw.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [clave]);

  useEffect(() => () => geometria.current(null), []);

  async function agregar() {
    const partes = leerIds(texto);
    const invalidos = partes.filter((p) => !/^\d+$/.test(p));
    if (partes.length === 0 || invalidos.length > 0) { setAviso("Escribí IDs de tramo: números enteros separados por comas."); return; }
    const ids = partes.map(Number).filter((id) => !tramos.includes(id));
    setAviso("");
    if (ids.length === 0) { setTexto(""); return; }
    try {
      const r = await obtenerTramos(ids);
      const conocidos = ids.filter((id) => !r.desconocidos.includes(id));
      if (conocidos.length) onTramos([...tramos, ...conocidos]);
      if (r.desconocidos.length) setAviso(`Estos tramos no están en la red vial vigente: ${r.desconocidos.join(", ")}.`);
      setTexto("");
    } catch (cause) {
      setAviso(cause instanceof Error ? cause.message : "No pudimos consultar los tramos.");
    }
  }

  async function enviar(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (tramos.length === 0) return;
    setPending(true);
    setError("");
    try {
      await revalidarRestriccion(restriccion.idRestriccion, { accion: "remapear", tramos });
      onHecho(`La restricción pasó a ${tramos.length === 1 ? "1 tramo" : `${tramos.length} tramos`} de la red vial vigente.`);
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : "No pudimos re-mapear la restricción.");
    } finally {
      setPending(false);
    }
  }

  const incidente = restriccion.incidente;
  const sugerencia = motor.estado === "listo" && incidente ? motor.motor.ajustar({ lat: incidente.lat, lon: incidente.lon }) : null;

  return (
    <form aria-label={`Re-mapear ${nombre(restriccion)}`} className="grid gap-2 rounded-lg border border-[var(--a-borde)] bg-[var(--a-panel)] p-2.5" onSubmit={(event) => void enviar(event)}>
      {anterior && <p className={`m-0 text-xs ${sala.muted}`}>{anterior}</p>}
      <p className={`m-0 text-xs ${sala.muted}`}>
        La restricción nueva conserva el tipo ({restriccion.tipo === "Penalizacion" ? "Penalización" : restriccion.tipo}), el fin y el incidente.
      </p>

      <div className="grid gap-1">
        <label className="grid gap-1">
          <span className={sala.label}>ID de tramo</span>
          <input className={sala.control} inputMode="numeric" value={texto} onChange={(event) => setTexto(event.target.value)} onKeyDown={(event) => { if (event.key === "Enter") { event.preventDefault(); void agregar(); } }} />
        </label>
        <button type="button" className={sala.secondary} onClick={() => void agregar()}>Agregar</button>
      </div>
      {aviso && <p role="status" className="m-0 text-xs text-[var(--a-tinta-peligro)]">{aviso}</p>}

      <button type="button" className={sala.secondary} aria-pressed={eligiendo} onClick={() => onEligiendo(!eligiendo)}>
        {eligiendo ? "Terminar de elegir" : "Elegir en el mapa"}
      </button>
      {eligiendo && motor.estado === "cargando" && <p role="status" className={`m-0 text-xs ${sala.muted}`}>Cargando la red vial para elegir tramos…</p>}
      {eligiendo && motor.estado === "error" && <p role="alert" className={sala.error}>{motor.mensaje}</p>}
      {motor.estado === "listo" && incidente && (
        sugerencia ? (
          <div className="flex flex-wrap items-center justify-between gap-2 text-xs">
            <span>{`Sugerido: tramo ${sugerencia.idTramo}, a ${Math.round(sugerencia.distanciaM)} m del incidente.`}</span>
            <button type="button" className={sala.secondary} disabled={tramos.includes(sugerencia.idTramo)} onClick={() => onTramos([...tramos, sugerencia.idTramo])}>Aceptar sugerencia</button>
          </div>
        ) : <p className={`m-0 text-xs ${sala.muted}`}>No hay un tramo a menos de 50 m del incidente para sugerir.</p>
      )}
      {avisoMapa && <p role="status" className="m-0 text-xs text-[var(--a-tinta-peligro)]">{avisoMapa}</p>}

      {tramos.length > 0 ? (
        <fieldset className="grid gap-1">
          <legend className={sala.label}>Tramos nuevos</legend>
          {tramos.map((id) => (
            <label key={id} className="flex items-center gap-2 text-sm">
              <input type="checkbox" checked onChange={() => onTramos(tramos.filter((t) => t !== id))} />
              Tramo <span className="font-mono">{id}</span>
            </label>
          ))}
        </fieldset>
      ) : <p className={`m-0 text-xs ${sala.muted}`}>Todavía no elegiste tramos.</p>}
      {faltantes.length > 0 && <p role="status" className="m-0 text-xs text-[var(--a-tinta-peligro)]">Estos tramos no están en la red vial vigente: {faltantes.join(", ")}.</p>}

      {error && <p role="alert" className={sala.error}>{error}</p>}
      <div className="flex flex-wrap gap-2">
        <button type="submit" className={sala.primary} disabled={pending || tramos.length === 0}>{pending ? "Re-mapeando…" : "Re-mapear"}</button>
        <button type="button" className={sala.secondary} onClick={onCancelar}>Cancelar</button>
      </div>
    </form>
  );
}
