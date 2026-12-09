import { useEffect, useState, type FormEvent } from "react";
import { ApiError, type IncidenteEquipo } from "@/Application/Services/alertaEquipo";
import { MAX_INDICACIONES, PRIORIDADES_ORDEN, crearOrden, listarCuadrillas, nombreCuadrilla, type CuadrillaDisponible } from "@/Application/Services/alertaCuadrillas";
import { AVISO_SIN_CUADRILLAS, AVISO_SIN_PERMISO_CUADRILLAS, textoOpcionCuadrilla } from "./ordenesFormato";
import { sala } from "./salaStyles";

interface CrearOrdenFormProps {
  incidente: IncidenteEquipo;
  onHecho: (mensaje: string) => void;
}

/**
 * «Crear orden de cuadrilla» for a validated drainage incident (plan Etapa 7, T23): an active crew from
 * `GET /api/cuadrillas/cuentas`, the priority and optional instructions. API refusals (409, 422) are shown as returned.
 */
export function CrearOrdenForm({ incidente, onHecho }: CrearOrdenFormProps) {
  const [cuadrillas, setCuadrillas] = useState<CuadrillaDisponible[] | null>(null);
  const [aviso, setAviso] = useState("");
  const [idCuenta, setIdCuenta] = useState("");
  const [prioridad, setPrioridad] = useState<string>("Media");
  const [indicaciones, setIndicaciones] = useState("");
  const [pending, setPending] = useState(false);
  const [error, setError] = useState("");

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
      await crearOrden({ idIncidente: incidente.id, idCuenta, prioridad, ...(texto ? { indicaciones: texto } : {}) });
      const nombre = nombreCuadrilla(cuadrillas?.find((c) => c.idCuenta === idCuenta)?.nombre);
      onHecho(`Orden de cuadrilla creada para ${nombre} (${incidente.codigoSeguimiento}).`);
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : "No pudimos crear la orden.");
    } finally {
      setPending(false);
    }
  }

  if (cuadrillas === null) return <p role="status" className={`m-0 text-sm ${sala.muted}`}>Cargando cuadrillas…</p>;
  if (aviso) return <p role="status" className={`m-0 text-sm ${sala.muted}`}>{aviso}</p>;
  if (cuadrillas.length === 0) return <p role="status" className={`m-0 text-sm ${sala.muted}`}>{AVISO_SIN_CUADRILLAS}</p>;
  return (
    <form aria-label="Crear orden de cuadrilla" className="grid gap-2" onSubmit={(event) => void enviar(event)}>
      <label className="grid gap-1">
        <span className="text-xs">Cuadrilla</span>
        <select className={sala.control} value={idCuenta} onChange={(event) => setIdCuenta(event.target.value)} required>
          <option value="">Elegí una cuadrilla</option>
          {cuadrillas.map((c) => <option key={c.idCuenta} value={c.idCuenta}>{textoOpcionCuadrilla(c)}</option>)}
        </select>
      </label>
      <label className="grid gap-1">
        <span className="text-xs">Prioridad</span>
        <select className={sala.control} value={prioridad} onChange={(event) => setPrioridad(event.target.value)}>
          {PRIORIDADES_ORDEN.map((p) => <option key={p} value={p}>{p}</option>)}
        </select>
      </label>
      <label className="grid gap-1">
        <span className="text-xs">Indicaciones (opcional, hasta {MAX_INDICACIONES} caracteres)</span>
        <textarea className={`${sala.control} h-20 py-1.5`} value={indicaciones} maxLength={MAX_INDICACIONES} onChange={(event) => setIndicaciones(event.target.value)} />
        <span className={`text-xs ${sala.dim}`}>{indicaciones.length}/{MAX_INDICACIONES}</span>
      </label>
      <p className={`m-0 text-xs ${sala.muted}`}>La cuadrilla recibe la orden en la app con la ubicación del incidente.</p>
      {error && <p role="alert" className={sala.error}>{error}</p>}
      <button type="submit" className={sala.primary} disabled={pending || !idCuenta}>{pending ? "Creando orden…" : "Crear orden de cuadrilla"}</button>
    </form>
  );
}
