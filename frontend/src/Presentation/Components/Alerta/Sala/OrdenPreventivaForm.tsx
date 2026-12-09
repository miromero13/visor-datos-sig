import { useEffect, useState, type FormEvent } from "react";
import { ApiError } from "@/Application/Services/alertaEquipo";
import { MAX_INDICACIONES, PRIORIDADES_ORDEN, listarCuadrillas, nombreCuadrilla, type CuadrillaDisponible } from "@/Application/Services/alertaCuadrillas";
import { crearOrdenPreventiva, type ElementoPriorizado } from "@/Application/Services/alertaClima";
import { AVISO_SIN_CUADRILLAS, AVISO_SIN_PERMISO_CUADRILLAS, textoOpcionCuadrilla } from "./ordenesFormato";
import { sala } from "./salaStyles";

interface OrdenPreventivaFormProps {
  elemento: ElementoPriorizado;
  onHecho: (mensaje: string) => void;
}

/**
 * «Orden preventiva» for a prioritized sumidero or canal during an active rain alert (T34, E9.4): an active crew of
 * `GET /api/cuadrillas/cuentas`, the priority (the suggested one by default) and optional instructions, sent to
 * `POST /api/clima/alerta/ordenes-preventivas`. API refusals (for example 409 without an active alert) are shown as returned.
 */
export function OrdenPreventivaForm({ elemento, onHecho }: OrdenPreventivaFormProps) {
  const [cuadrillas, setCuadrillas] = useState<CuadrillaDisponible[] | null>(null);
  const [aviso, setAviso] = useState("");
  const [idCuenta, setIdCuenta] = useState("");
  const [prioridad, setPrioridad] = useState<string>((PRIORIDADES_ORDEN as readonly string[]).includes(elemento.prioridadSugerida) ? elemento.prioridadSugerida : "Alta");
  const [indicaciones, setIndicaciones] = useState("");
  const [pending, setPending] = useState(false);
  const [error, setError] = useState("");
  const id = `preventiva-${elemento.origen}-${elemento.idElemento}`;

  useEffect(() => {
    let activo = true;
    listarCuadrillas()
      .then((items) => { if (activo) setCuadrillas(items); })
      .catch((cause) => {
        if (!activo) return;
        setCuadrillas([]);
        setAviso(cause instanceof ApiError && cause.status === 403 ? AVISO_SIN_PERMISO_CUADRILLAS : cause instanceof Error ? cause.message : "No pudimos cargar las cuadrillas.");
      });
    return () => { activo = false; };
  }, []);

  async function enviar(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!idCuenta) return;
    setPending(true);
    setError("");
    try {
      const texto = indicaciones.trim();
      await crearOrdenPreventiva({
        idCuenta, prioridad, idElemento: elemento.idElemento, tipoElemento: elemento.tipo, nombreElemento: elemento.nombre, ...(texto ? { indicaciones: texto } : {}),
      });
      onHecho(`Orden preventiva creada para ${nombreCuadrilla(cuadrillas?.find((c) => c.idCuenta === idCuenta)?.nombre)} (${elemento.nombre}).`);
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : "No pudimos crear la orden preventiva.");
    } finally {
      setPending(false);
    }
  }

  if (cuadrillas === null) return <p role="status" className={`m-0 text-sm ${sala.muted}`}>Cargando cuadrillas…</p>;
  if (aviso) return <p role="status" className={`m-0 text-sm ${sala.muted}`}>{aviso}</p>;
  if (cuadrillas.length === 0) return <p role="status" className={`m-0 text-sm ${sala.muted}`}>{AVISO_SIN_CUADRILLAS}</p>;
  return (
    <form aria-label={`Orden preventiva para ${elemento.nombre}`} className="grid gap-2" onSubmit={(event) => void enviar(event)}>
      <label className="grid gap-1" htmlFor={`${id}-cuadrilla`}>
        <span className="text-xs">Cuadrilla</span>
        <select id={`${id}-cuadrilla`} className={sala.control} value={idCuenta} onChange={(event) => setIdCuenta(event.target.value)} required>
          <option value="">Elegí una cuadrilla</option>
          {cuadrillas.map((c) => <option key={c.idCuenta} value={c.idCuenta}>{textoOpcionCuadrilla(c)}</option>)}
        </select>
      </label>
      <label className="grid gap-1" htmlFor={`${id}-prioridad`}>
        <span className="text-xs">Prioridad</span>
        <select id={`${id}-prioridad`} className={sala.control} value={prioridad} onChange={(event) => setPrioridad(event.target.value)}>
          {PRIORIDADES_ORDEN.map((p) => <option key={p} value={p}>{p}</option>)}
        </select>
      </label>
      <label className="grid gap-1" htmlFor={`${id}-indicaciones`}>
        <span className="text-xs">Indicaciones (opcional, hasta {MAX_INDICACIONES} caracteres)</span>
        <textarea id={`${id}-indicaciones`} className={`${sala.control} h-16 py-1.5`} value={indicaciones} maxLength={MAX_INDICACIONES} onChange={(event) => setIndicaciones(event.target.value)} />
      </label>
      {error && <p role="alert" className={sala.error}>{error}</p>}
      <button type="submit" className={sala.primary} disabled={pending || !idCuenta}>{pending ? "Creando orden…" : "Crear orden preventiva"}</button>
    </form>
  );
}
