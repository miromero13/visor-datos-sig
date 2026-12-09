import { useState, type FormEvent } from "react";
import { validar, type DetalleIncidente, type SolicitudValidacion } from "@/Application/Services/alertaEquipo";
import type { CatalogoIncidentes } from "@/Application/Services/alertaPublic";
import { sala } from "./salaStyles";

interface ValidarFormProps {
  detalle: DetalleIncidente;
  catalogo: CatalogoIncidentes | null;
  onHecho: (mensaje: string) => void;
}

type Vigencia = "tipo" | "horas" | "resolver";

const efecto: Record<string, string> = {
  Ninguna: "Este tipo no crea restricciones de ruteo.",
  Bloqueo: "Validar bloquea los tramos marcados para el ruteo hasta que venza o se resuelva.",
  Penalizacion: "Validar penaliza los tramos cercanos para el ruteo (no los bloquea).",
};

/**
 * Validate (D31, D29, D39): confirm the type, the duration (default from the type, adjustable) and the suggested
 * segments. Only one duration is sent: none (type default), `vigenciaHoras` or `hastaResolver`.
 */
export function ValidarForm({ detalle, catalogo, onHecho }: ValidarFormProps) {
  const { incidente, tramosSugeridos } = detalle;
  const [idTipo, setIdTipo] = useState(incidente.idTipo);
  const [vigencia, setVigencia] = useState<Vigencia>("tipo");
  const [horas, setHoras] = useState("");
  const [tramos, setTramos] = useState<number[]>(tramosSugeridos);
  const [pending, setPending] = useState(false);
  const [error, setError] = useState("");

  const tipos = (catalogo?.categorias ?? []).flatMap((c) => c.tipos);
  const tipo = tipos.find((t) => t.idTipo === idTipo);
  const cambiaTipo = idTipo !== incidente.idTipo;
  const muestraTramos = !cambiaTipo && tramosSugeridos.length > 0;
  const vigenciaElegida: Vigencia = vigencia === "resolver" && !tipo?.vigenciaHastaResolver ? "tipo" : vigencia;

  async function enviar(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const solicitud: SolicitudValidacion = {};
    if (cambiaTipo) solicitud.idTipo = idTipo;
    if (vigenciaElegida === "horas") {
      const valor = Number(horas.replace(",", "."));
      if (!Number.isFinite(valor) || valor <= 0 || valor > 8760) { setError("La vigencia va de más de 0 hasta 8760 horas."); return; }
      solicitud.vigenciaHoras = valor;
    }
    if (vigenciaElegida === "resolver") solicitud.hastaResolver = true;
    if (muestraTramos) {
      if (tramos.length === 0) { setError("Dejá marcado al menos un tramo sugerido."); return; }
      solicitud.tramos = tramos;
    }
    setPending(true);
    setError("");
    try {
      await validar(incidente.id, solicitud);
      onHecho(`Incidente ${incidente.codigoSeguimiento} validado y publicado.`);
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : "No pudimos validar el incidente.");
    } finally {
      setPending(false);
    }
  }

  return (
    <form aria-label="Validar" className="grid gap-3" onSubmit={(event) => void enviar(event)}>
      <label className="grid gap-1">
        <span className={sala.label}>Tipo de incidente</span>
        <select className={sala.control} value={idTipo} onChange={(event) => setIdTipo(Number(event.target.value))}>
          {(catalogo?.categorias ?? []).map((c) => (
            <optgroup key={c.categoria} label={c.nombre}>
              {c.tipos.map((t) => <option key={t.idTipo} value={t.idTipo}>{t.nombre}</option>)}
            </optgroup>
          ))}
          {!tipo && <option value={incidente.idTipo}>{incidente.tipo ?? "Tipo actual"}</option>}
        </select>
      </label>
      {tipo && <p className={`m-0 text-xs ${sala.muted}`}>{efecto[tipo.restriccionRuteo] ?? ""}</p>}

      <fieldset className="grid gap-1.5">
        <legend className={sala.label}>Vigencia</legend>
        <label className="flex items-center gap-2 text-sm">
          <input type="radio" name="vigencia" checked={vigenciaElegida === "tipo"} onChange={() => setVigencia("tipo")} />
          {tipo?.vigenciaPorDefectoHoras ? `La del tipo (${tipo.vigenciaPorDefectoHoras} h)` : "La del tipo"}
        </label>
        <label className="flex items-center gap-2 text-sm">
          <input type="radio" name="vigencia" checked={vigenciaElegida === "horas"} onChange={() => setVigencia("horas")} />
          Otra duración
        </label>
        {vigenciaElegida === "horas" && (
          <label className="ml-6 grid gap-1">
            <span className="text-xs">Horas</span>
            <input className={sala.control} type="number" inputMode="decimal" min="0" max="8760" step="any" value={horas} onChange={(event) => setHoras(event.target.value)} required />
          </label>
        )}
        {tipo?.vigenciaHastaResolver && (
          <label className="flex items-center gap-2 text-sm">
            <input type="radio" name="vigencia" checked={vigenciaElegida === "resolver"} onChange={() => setVigencia("resolver")} />
            Hasta que se resuelva
          </label>
        )}
      </fieldset>

      {muestraTramos && (
        <fieldset className="grid gap-1.5">
          <legend className={sala.label}>Tramos sugeridos</legend>
          <p className={`m-0 text-xs ${sala.muted}`}>Confirmá los tramos que afecta el incidente; quitá los que no correspondan.</p>
          {tramosSugeridos.map((id) => (
            <label key={id} className="flex items-center gap-2 text-sm">
              <input type="checkbox" checked={tramos.includes(id)} onChange={(event) => setTramos((previous) => (event.target.checked ? [...previous, id] : previous.filter((t) => t !== id)))} />
              Tramo <span className="font-mono">{id}</span>
            </label>
          ))}
        </fieldset>
      )}
      {cambiaTipo && tramosSugeridos.length > 0 && <p className={`m-0 text-xs ${sala.muted}`}>Cambiaste el tipo: la API vuelve a calcular los tramos para el tipo nuevo.</p>}

      {error && <p role="alert" className={sala.error}>{error}</p>}
      <button type="submit" className={sala.primary} disabled={pending}>{pending ? "Validando…" : "Validar y publicar"}</button>
    </form>
  );
}
