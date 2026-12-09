import { useState } from "react";
import { revalidarRestriccion, type RestriccionSinRemapear } from "@/Application/Services/alertaEquipo";
import { sala } from "./salaStyles";

/** Expire an un-remapped restriction after a confirmation: `{ accion: "expirar" }`. */
export function DarPorVencida({ restriccion, onHecho }: { restriccion: RestriccionSinRemapear; onHecho: (mensaje: string, idRestriccion: number) => void }) {
  const [confirmando, setConfirmando] = useState(false);
  const [pending, setPending] = useState(false);
  const [error, setError] = useState("");

  async function expirar() {
    setPending(true);
    setError("");
    try {
      await revalidarRestriccion(restriccion.idRestriccion, { accion: "expirar" });
      onHecho(`La restricción del tramo ${restriccion.idTramo} quedó dada de baja.`, restriccion.idRestriccion);
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : "No pudimos dar por vencida la restricción.");
      setConfirmando(false);
    } finally {
      setPending(false);
    }
  }

  return (
    <>
      {confirmando ? (
        <span className="flex flex-wrap items-center gap-2 text-xs">
          Deja de aplicarse y no se re-mapea.
          <button type="button" className={sala.danger} disabled={pending} onClick={() => void expirar()}>{pending ? "Dando de baja…" : "Sí, dar por vencida"}</button>
          <button type="button" className={sala.secondary} disabled={pending} onClick={() => setConfirmando(false)}>No</button>
        </span>
      ) : (
        <button type="button" className={sala.danger} aria-label={`Dar por vencida la restricción del tramo ${restriccion.idTramo}`} onClick={() => setConfirmando(true)}>Dar por vencida</button>
      )}
      {error && <p role="alert" className={`${sala.error} w-full`}>{error}</p>}
    </>
  );
}
