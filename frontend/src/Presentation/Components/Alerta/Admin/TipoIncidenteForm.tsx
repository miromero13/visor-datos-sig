import { useState, type FormEvent } from "react";
import { actualizarTipo, type CambioTipo, type TipoAdmin } from "@/Application/Services/alertaAdmin";
import { sala } from "@/Presentation/Components/Alerta/Sala/salaStyles";

const veces = (milesimas: number) => (milesimas / 1000).toLocaleString("es-BO", { maximumFractionDigits: 3 });

/** «Guardado: …» from what the API stored. */
function textoGuardado(t: TipoAdmin, penaliza: boolean): string {
  const partes: string[] = [];
  if (penaliza) {
    partes.push(t.factorPenalizacion != null ? `factor ${t.factorPenalizacion} (×${veces(t.factorPenalizacion)})` : "factor sin cargar");
    partes.push(t.radioPenalizacionM != null ? `radio ${t.radioPenalizacionM} m` : "radio sin cargar");
  }
  partes.push(t.vigenciaPorDefectoHoras != null ? `vigencia ${t.vigenciaPorDefectoHoras} h` : "sin vigencia por defecto");
  return `Guardado: ${partes.join(", ")}.`;
}

const texto = (valor: number | null | undefined) => (valor == null ? "" : String(valor));

/**
 * One incident type (`PUT /api/admin/tipos-incidente/{id}`; T34, T35): default duration and, for the types that penalize
 * routing, the penalty factor (thousandths) and radius. The fields start with the saved values; only changed, non-empty
 * fields are sent (the API keeps a value that is not sent). The API validates (factor ≥ 1000, radius 1–5000 m,
 * duration 1–8760 h) and its messages are shown as returned.
 */
export function TipoIncidenteForm({ tipo: inicial }: { tipo: TipoAdmin }) {
  const [guardado, setGuardado] = useState(inicial);
  const penaliza = guardado.restriccionRuteo === "Penalizacion";
  const [vigencia, setVigencia] = useState(texto(inicial.vigenciaPorDefectoHoras));
  const [factor, setFactor] = useState(texto(inicial.factorPenalizacion));
  const [radio, setRadio] = useState(texto(inicial.radioPenalizacionM));
  const [pending, setPending] = useState(false);
  const [error, setError] = useState("");
  const [resultado, setResultado] = useState(false);
  const id = `tipo-${guardado.idTipo}`;
  const cambiado = (campo: string, actual: number | null | undefined) => campo.trim() !== "" && campo.trim() !== texto(actual);

  async function enviar(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setError("");
    setResultado(false);
    const cambio: CambioTipo = {};
    if (penaliza && cambiado(factor, guardado.factorPenalizacion)) cambio.factorPenalizacion = Number(factor);
    if (penaliza && cambiado(radio, guardado.radioPenalizacionM)) cambio.radioPenalizacionM = Number(radio);
    if (cambiado(vigencia, guardado.vigenciaPorDefectoHoras)) cambio.vigenciaPorDefectoHoras = Number(vigencia);
    if (Object.keys(cambio).length === 0) { setError("Indicá al menos un valor para cambiar."); return; }
    setPending(true);
    try {
      const nuevo = await actualizarTipo(guardado.idTipo, cambio);
      setGuardado(nuevo);
      setFactor(texto(nuevo.factorPenalizacion));
      setRadio(texto(nuevo.radioPenalizacionM));
      setVigencia(texto(nuevo.vigenciaPorDefectoHoras));
      setResultado(true);
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : "No pudimos guardar el tipo.");
    } finally {
      setPending(false);
    }
  }

  return (
    <form aria-label={`Tipo ${guardado.nombre}`} className={`${sala.panel} grid gap-2 p-3 text-sm`} onSubmit={(event) => void enviar(event)}>
      <h4 className="m-0 font-semibold">{guardado.nombre}</h4>
      <span className={`text-xs ${sala.muted}`}>
        {guardado.restriccionRuteo === "Bloqueo" ? "Bloquea el tramo en las rutas" : penaliza ? "Penaliza el tramo en las rutas" : "No cambia las rutas"}
        {guardado.vigenciaHastaResolver ? " · puede quedar vigente hasta que se resuelva" : ""}
      </span>
      <span className={`text-xs ${resultado ? "text-[#62d69e]" : sala.muted}`} role={resultado ? "status" : undefined}>{textoGuardado(guardado, penaliza)}</span>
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
      <button type="submit" className={`${sala.primary} w-fit`} disabled={pending}>{pending ? "Guardando…" : "Guardar tipo"}</button>
    </form>
  );
}
