import { useEffect, useState, type FormEvent } from "react";
import { ApiError, derivar, listarEntidadesActivas, type EntidadActiva, type IncidenteEquipo } from "@/Application/Services/alertaEquipo";
import { sala } from "./salaStyles";

interface DerivarFormProps {
  incidente: IncidenteEquipo;
  onHecho: (mensaje: string) => void;
}

/**
 * Derive to a responsible entity (D27, D28): no email, the public map shows "Derivado a <entidad>" with its channel. The
 * entities come from `GET /api/entidades/activas` (Validador and Administrador); none are ever made up.
 */
export function DerivarForm({ incidente, onHecho }: DerivarFormProps) {
  const [entidades, setEntidades] = useState<EntidadActiva[] | null>(null);
  const [aviso, setAviso] = useState("");
  const [idEntidad, setIdEntidad] = useState("");
  const [pending, setPending] = useState(false);
  const [error, setError] = useState("");

  useEffect(() => {
    let activo = true;
    listarEntidadesActivas()
      .then((items) => { if (activo) setEntidades(items); })
      .catch((cause) => {
        if (!activo) return;
        setEntidades([]);
        setAviso(cause instanceof ApiError && cause.status === 403
          ? "Tu rol no tiene permiso para ver las entidades responsables. Pedile a una persona administradora que revise tus roles."
          : cause instanceof Error ? cause.message : "No pudimos cargar las entidades.");
      });
    return () => { activo = false; };
  }, []);

  async function enviar(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!idEntidad) return;
    setPending(true);
    setError("");
    try {
      await derivar(incidente.id, Number(idEntidad));
      onHecho(`Incidente ${incidente.codigoSeguimiento} derivado.`);
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : "No pudimos derivar el incidente.");
    } finally {
      setPending(false);
    }
  }

  if (entidades === null) return <p role="status" className={`m-0 text-sm ${sala.muted}`}>Cargando entidades…</p>;
  if (aviso) return <p role="status" className={`m-0 text-sm ${sala.muted}`}>{aviso}</p>;
  if (entidades.length === 0)
    return <p role="status" className={`m-0 text-sm ${sala.muted}`}>Todavía no hay entidades responsables cargadas. Una persona administradora tiene que cargarlas con su canal oficial.</p>;
  return (
    <form aria-label="Derivar" className="grid gap-2" onSubmit={(event) => void enviar(event)}>
      <label className="grid gap-1">
        <span className={sala.label}>Entidad responsable</span>
        <select className={sala.control} value={idEntidad} onChange={(event) => setIdEntidad(event.target.value)} required>
          <option value="">Elegí una entidad</option>
          {entidades.map((e) => <option key={e.idEntidad} value={e.idEntidad}>{e.verificado ? e.nombre : `${e.nombre} (sin verificar)`}</option>)}
        </select>
      </label>
      <p className={`m-0 text-xs ${sala.muted}`}>No se envía ningún correo: el mapa público muestra la entidad y su canal oficial.</p>
      {error && <p role="alert" className={sala.error}>{error}</p>}
      <button type="submit" className={sala.primary} disabled={pending || !idEntidad}>{pending ? "Derivando…" : "Derivar"}</button>
    </form>
  );
}
