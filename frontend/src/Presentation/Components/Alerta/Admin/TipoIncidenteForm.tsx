import { useState, type FormEvent } from "react";
import type { TipoIncidente } from "@/Application/Services/alertaPublic";
import { actualizarTipo, type CambioTipo, type TipoAdmin } from "@/Application/Services/alertaAdmin";
import { sala } from "@/Presentation/Components/Alerta/Sala/salaStyles";

const veces = (milesimas: number) => (milesimas / 1000).toLocaleString("es-BO", { maximumFractionDigits: 3 });

/** «Guardado: …» from what the API stored. */
function textoGuardado(t: TipoAdmin, penaliza: boolean): string {
  const partes: string[] = [];
  if (penaliza) {
    partes.push(t.factorPenalizacion !== null ? `factor ${t.factorPenalizacion} (×${veces(t.factorPenalizacion)})` : "factor sin cargar");
    partes.push(t.radioPenalizacionM !== null ? `radio ${t.radioPenalizacionM} m` : "radio sin cargar");
  }
  partes.push(t.vigenciaPorDefectoHoras !== null ? `vigencia ${t.vigenciaPorDefectoHoras} h` : "sin vigencia por defecto");
  return `Guardado: ${partes.join(", ")}.`;
}

/**
 * One incident type of the catalog (`PUT /api/admin/tipos-incidente/{id}`; T34): default duration and, for the types that
 * penalize routing, the penalty factor (thousandths) and radius. Only filled or changed fields are sent; the API
 * validates (factor ≥ 1000, radius 1–5000 m, duration 1–8760 h) and its messages are shown as returned.
 */
export function TipoIncidenteForm({ tipo }: { tipo: TipoIncidente }) {
  const penaliza = tipo.restriccionRuteo === "Penalizacion";
  const vigenciaInicial = tipo.vigenciaPorDefectoHoras === null ? "" : String(tipo.vigenciaPorDefectoHoras);
  const [vigencia, setVigencia] = useState(vigenciaInicial);
  const [factor, setFactor] = useState("");
  const [radio, setRadio] = useState("");
  const [pending, setPending] = useState(false);
  const [error, setError] = useState("");
  const [resultado, setResultado] = useState("");
  const id = `tipo-${tipo.idTipo}`;

  async function enviar(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setError("");
    setResultado("");
    const cambio: CambioTipo = {};
    if (penaliza && factor.trim()) cambio.factorPenalizacion = Number(factor);
    if (penaliza && radio.trim()) cambio.radioPenalizacionM = Number(radio);
    if (vigencia.trim() && vigencia.trim() !== vigenciaInicial) cambio.vigenciaPorDefectoHoras = Number(vigencia);
    if (Object.keys(cambio).length === 0) { setError("Indicá al menos un valor para cambiar."); return; }
    setPending(true);
    try {
      setResultado(textoGuardado(await actualizarTipo(tipo.idTipo, cambio), penaliza));
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : "No pudimos guardar el tipo.");
    } finally {
      setPending(false);
    }
  }

  return (
    <form aria-label={`Tipo ${tipo.nombre}`} className={`${sala.panel} grid gap-2 p-3 text-sm`} onSubmit={(event) => void enviar(event)}>
      <h4 className="m-0 font-semibold">{tipo.nombre}</h4>
      <span className={`text-xs ${sala.muted}`}>
        {tipo.restriccionRuteo === "Bloqueo" ? "Bloquea el tramo en las rutas" : penaliza ? "Penaliza el tramo en las rutas" : "No cambia las rutas"}
        {tipo.vigenciaHastaResolver ? " · puede quedar vigente hasta que se resuelva" : ""}
      </span>
      <label className="grid gap-1" htmlFor={`${id}-vigencia`}>
        <span className="text-xs">Vigencia por defecto (horas)</span>
        <input id={`${id}-vigencia`} type="number" inputMode="numeric" step={1} className={sala.control} value={vigencia} onChange={(event) => setVigencia(event.target.value)} />
      </label>
      {penaliza && (
        <>
          <label className="grid gap-1" htmlFor={`${id}-factor`}>
            <span className="text-xs">Factor de penalización (milésimas: 1000 = sin recargo, 2000 = el doble de tiempo)</span>
            <input id={`${id}-factor`} type="number" inputMode="numeric" step={1} className={sala.control} value={factor} onChange={(event) => setFactor(event.target.value)} />
          </label>
          <label className="grid gap-1" htmlFor={`${id}-radio`}>
            <span className="text-xs">Radio de penalización (m)</span>
            <input id={`${id}-radio`} type="number" inputMode="numeric" step={1} className={sala.control} value={radio} onChange={(event) => setRadio(event.target.value)} />
          </label>
        </>
      )}
      {error && <p role="alert" className={sala.error}>{error}</p>}
      {resultado && <p role="status" className="m-0 text-sm text-[#62d69e]">{resultado}</p>}
      <button type="submit" className={`${sala.primary} w-fit`} disabled={pending}>{pending ? "Guardando…" : "Guardar tipo"}</button>
    </form>
  );
}
