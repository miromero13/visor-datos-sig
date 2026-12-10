import { useState, type FormEvent } from "react";
import { actualizarTipo, type CambioTipo, type TipoAdmin } from "@/Application/Services/alertaAdmin";
import { ui } from "@/Presentation/Components/Alerta/temaAlerta";

const PRIORIDAD_MAXIMA = 2_147_483_647;
const veces = (milesimas: number) => (milesimas / 1000).toLocaleString("es-BO", { maximumFractionDigits: 3 });

/** «Guardado: …» from what the API stored. */
function textoGuardado(t: TipoAdmin, penaliza: boolean): string {
  const partes: string[] = [];
  if (penaliza) {
    partes.push(t.factorPenalizacion != null ? `factor ${t.factorPenalizacion} (×${veces(t.factorPenalizacion)})` : "factor sin cargar");
    partes.push(t.radioPenalizacionM != null ? `radio ${t.radioPenalizacionM} m` : "radio sin cargar");
  }
  partes.push(t.vigenciaPorDefectoHoras != null ? `vigencia ${t.vigenciaPorDefectoHoras} h` : "sin vigencia por defecto");
  if (t.prioridad !== undefined) partes.push(t.prioridad === null ? "prioridad sin asignar" : `prioridad ${t.prioridad}`);
  if (t.generaOrdenCuadrilla !== undefined) partes.push(t.generaOrdenCuadrilla ? "genera orden de cuadrilla" : "no genera orden de cuadrilla");
  return `Guardado: ${partes.join(", ")}.`;
}

const texto = (valor: number | null | undefined) => (valor == null ? "" : String(valor));

/**
 * One incident type (`PUT /api/admin/tipos-incidente/{id}`). Priority is cleared by sending null; the «Genera orden de
 * cuadrilla» switch (T74) is shown only when the API returns it and sent only when it changes; blank duration,
 * penalty factor and radius still leave their saved values intact. The API validates those fields (factor ≥ 1000,
 * radius 1–5000 m, duration 1–8760 h) and its messages are shown as returned.
 */
export function TipoIncidenteForm({ tipo: inicial }: { tipo: TipoAdmin }) {
  const [guardado, setGuardado] = useState(inicial);
  const penaliza = guardado.restriccionRuteo === "Penalizacion";
  const [prioridad, setPrioridad] = useState(texto(inicial.prioridad));
  const [prioridadInvalida, setPrioridadInvalida] = useState(false);
  const [generaOrden, setGeneraOrden] = useState(inicial.generaOrdenCuadrilla === true);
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
    const entrada = prioridad.trim();
    const nuevaPrioridad = entrada === "" ? null : Number(entrada);
    if (nuevaPrioridad !== null && (!/^\d+$/.test(entrada) || nuevaPrioridad < 1 || nuevaPrioridad > PRIORIDAD_MAXIMA)) {
      setPrioridadInvalida(true);
      return;
    }
    const cambio: CambioTipo = {};
    if (nuevaPrioridad !== (guardado.prioridad ?? null)) cambio.prioridad = nuevaPrioridad;
    if (guardado.generaOrdenCuadrilla !== undefined && generaOrden !== guardado.generaOrdenCuadrilla) cambio.generaOrdenCuadrilla = generaOrden;
    if (penaliza && cambiado(factor, guardado.factorPenalizacion)) cambio.factorPenalizacion = Number(factor);
    if (penaliza && cambiado(radio, guardado.radioPenalizacionM)) cambio.radioPenalizacionM = Number(radio);
    if (cambiado(vigencia, guardado.vigenciaPorDefectoHoras)) cambio.vigenciaPorDefectoHoras = Number(vigencia);
    if (Object.keys(cambio).length === 0) { setError("Indicá al menos un valor para cambiar."); return; }
    setPending(true);
    try {
      const nuevo = await actualizarTipo(guardado.idTipo, cambio);
      setGuardado(nuevo);
      setPrioridad(texto(nuevo.prioridad));
      setGeneraOrden(nuevo.generaOrdenCuadrilla === true);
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
    <form aria-label={`Tipo ${guardado.nombre}`} className={`${ui.panel} grid gap-2 p-3 text-sm`} onSubmit={(event) => void enviar(event)}>
      <h4 className="m-0 font-semibold">{guardado.nombre}</h4>
      <span className={`text-xs ${ui.tenue}`}>
        {guardado.restriccionRuteo === "Bloqueo" ? "Bloquea el tramo en las rutas" : penaliza ? "Penaliza el tramo en las rutas" : "No cambia las rutas"}
        {guardado.vigenciaHastaResolver ? " · puede quedar vigente hasta que se resuelva" : ""}
      </span>
      <span className={`text-xs ${resultado ? "text-[var(--a-acento)]" : ui.tenue}`} role={resultado ? "status" : undefined}>{textoGuardado(guardado, penaliza)}</span>
      <div className="grid gap-1">
        <label className="text-xs" htmlFor={`${id}-prioridad`}>Prioridad</label>
        <input
          id={`${id}-prioridad`}
          type="text"
          inputMode="numeric"
          className={ui.control}
          value={prioridad}
          aria-invalid={prioridadInvalida || undefined}
          aria-describedby={`${id}-prioridad-ayuda${prioridadInvalida ? ` ${id}-prioridad-error` : ""}`}
          onChange={(event) => { setPrioridad(event.target.value); setPrioridadInvalida(false); }}
        />
        <span id={`${id}-prioridad-ayuda`} className={`text-xs ${ui.tenue}`}>
          El 1 es el más urgente. Dejá el campo vacío para quitar la prioridad; los tipos sin prioridad van al final.
        </span>
        {prioridadInvalida && (
          <p id={`${id}-prioridad-error`} role="alert" className={ui.error}>Indicá una prioridad entera del 1 al {PRIORIDAD_MAXIMA}.</p>
        )}
      </div>
      {guardado.generaOrdenCuadrilla !== undefined && (
        <div className="grid gap-1">
          <label className="flex items-center gap-2 text-xs" htmlFor={`${id}-genera-orden`}>
            <input
              id={`${id}-genera-orden`}
              type="checkbox"
              checked={generaOrden}
              aria-describedby={`${id}-genera-orden-ayuda`}
              onChange={(event) => setGeneraOrden(event.target.checked)}
            />
            Genera orden de cuadrilla
          </label>
          <span id={`${id}-genera-orden-ayuda`} className={`text-xs ${ui.tenue}`}>
            Si está activado, la Sala ofrece «Crear orden de cuadrilla» en los incidentes validados de este tipo.
          </span>
        </div>
      )}
      <label className="grid gap-1" htmlFor={`${id}-vigencia`}>
        <span className="text-xs">Vigencia por defecto (horas)</span>
        <input id={`${id}-vigencia`} type="number" inputMode="numeric" step={1} className={ui.control} value={vigencia} onChange={(event) => setVigencia(event.target.value)} />
      </label>
      {penaliza && (
        <>
          <label className="grid gap-1" htmlFor={`${id}-factor`}>
            <span className="text-xs">Factor de penalización (milésimas: 1000 = sin recargo, 2000 = el doble de tiempo)</span>
            <input id={`${id}-factor`} type="number" inputMode="numeric" step={1} className={ui.control} value={factor} onChange={(event) => setFactor(event.target.value)} />
          </label>
          <label className="grid gap-1" htmlFor={`${id}-radio`}>
            <span className="text-xs">Radio de penalización (m)</span>
            <input id={`${id}-radio`} type="number" inputMode="numeric" step={1} className={ui.control} value={radio} onChange={(event) => setRadio(event.target.value)} />
          </label>
        </>
      )}
      {error && <p role="alert" className={ui.error}>{error}</p>}
      <button type="submit" className={`${ui.primario} w-fit`} disabled={pending}>{pending ? "Guardando…" : "Guardar tipo"}</button>
    </form>
  );
}
