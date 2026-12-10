import { useState, type FormEvent } from "react";
import { fusionar, type DetalleIncidente, type IncidenteEquipo } from "@/Application/Services/alertaEquipo";
import { fechaHora } from "@/Application/Services/alertaRutas";
import { sala } from "./salaStyles";

interface FusionarFormProps {
  detalle: DetalleIncidente;
  candidatos: IncidenteEquipo[];
  onHecho: (mensaje: string) => void;
}

/** Merge a pending report into another incident (V24). The API suggests one; it never merges on its own. */
export function FusionarForm({ detalle, candidatos, onHecho }: FusionarFormProps) {
  const { incidente, sugerenciaFusion } = detalle;
  const [destino, setDestino] = useState("");
  const [pending, setPending] = useState(false);
  const [error, setError] = useState("");
  const otros = candidatos.filter((c) => c.id !== incidente.id && ["Pendiente", "Validado", "Derivado"].includes(c.estado));

  async function enviar(idDestino: string, codigo: string) {
    setPending(true);
    setError("");
    try {
      await fusionar(incidente.id, idDestino);
      onHecho(`Incidente ${incidente.codigoSeguimiento} fusionado con ${codigo}.`);
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : "No pudimos fusionar el incidente.");
    } finally {
      setPending(false);
    }
  }

  const submit = (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    const elegido = otros.find((c) => c.id === destino);
    if (elegido) void enviar(elegido.id, elegido.codigoSeguimiento);
  };

  return (
    <div className="grid gap-3">
      {sugerenciaFusion ? (
        <div className="grid gap-2 rounded-lg border border-[var(--a-acento)]/40 bg-[var(--a-acento)]/10 p-3 text-sm">
          <p className="m-0">
            Parece el mismo reporte que <span className="font-mono">{sugerenciaFusion.codigoSeguimiento}</span>: a {Math.round(sugerenciaFusion.distanciaM)} m, reportado el {fechaHora(sugerenciaFusion.fechaReporte)}.
          </p>
          <button type="button" className={sala.primary} disabled={pending} onClick={() => void enviar(sugerenciaFusion.id, sugerenciaFusion.codigoSeguimiento)}>
            Fusionar con {sugerenciaFusion.codigoSeguimiento}
          </button>
        </div>
      ) : (
        <p className={`m-0 text-sm ${sala.muted}`}>No hay un reporte parecido cerca en las últimas horas.</p>
      )}
      {otros.length > 0 && (
        <form aria-label="Fusionar con otro incidente" className="grid gap-2" onSubmit={submit}>
          <label className="grid gap-1">
            <span className={sala.label}>Otro incidente</span>
            <select className={sala.control} value={destino} onChange={(event) => setDestino(event.target.value)} required>
              <option value="">Elegí un incidente</option>
              {otros.map((c) => <option key={c.id} value={c.id}>{`${c.codigoSeguimiento} · ${c.tipo ?? "Incidente"} · ${c.estado}`}</option>)}
            </select>
          </label>
          <button type="submit" className={sala.secondary} disabled={pending || !destino}>Fusionar</button>
        </form>
      )}
      {error && <p role="alert" className={sala.error}>{error}</p>}
    </div>
  );
}
