import { useEffect, useState } from "react";
import { obtenerPrioridades, textoLluvia, textoNivel, type PrioridadesLluvia } from "@/Application/Services/alertaClima";
import { fechaHora } from "@/Application/Services/alertaRutas";
import { OrdenPreventivaForm } from "./OrdenPreventivaForm";
import { sala } from "./salaStyles";

const ORIGEN_TEXTO: Record<string, string> = { RedDrenaje: "red de drenaje", Incidente: "incidente abierto" };
const indice = (valor: number) => valor.toLocaleString("es-BO", { minimumFractionDigits: 2, maximumFractionDigits: 2 });

interface LluviaPanelProps {
  /** Changes when the Sala reloads (hub events such as `AlertaLluviaActualizada`). */
  version: number;
  onVerPunto: (lat: number, lon: number) => void;
  onHecho: (mensaje: string) => void;
}

/**
 * «Lluvia» tab of the Sala (Validador, Administrador; T34, E9.4): the current rain alert and, while it is active, the
 * sumideros and canales the API prioritizes near high-susceptibility segments (`GET /api/clima/alerta/prioridades`),
 * each with «Orden preventiva». Messages are the API's own; the list is never filled in here.
 */
export function LluviaPanel({ version, onVerPunto, onHecho }: LluviaPanelProps) {
  const [datos, setDatos] = useState<PrioridadesLluvia | null>(null);
  const [error, setError] = useState("");
  const [abierto, setAbierto] = useState<string | null>(null);

  useEffect(() => {
    let activo = true;
    obtenerPrioridades()
      .then((resultado) => { if (activo) { setDatos(resultado); setError(""); } })
      .catch((cause) => { if (activo) setError(cause instanceof Error ? cause.message : "No pudimos cargar la lista priorizada."); });
    return () => { activo = false; };
  }, [version]);

  if (error) return <p role="alert" className={sala.error}>{error}</p>;
  if (!datos) return <p role="status" className={`m-0 text-sm ${sala.muted}`}>Cargando alerta de lluvia…</p>;
  const { alerta } = datos;
  const lluvia = textoLluvia(alerta);
  const fecha = fechaHora(alerta.fechaPronostico);

  return (
    <div className="grid gap-3">
      <div className={`${sala.panel} grid gap-1 p-3 text-sm`}>
        <h2 className={`${sala.label} m-0`}>Alerta de lluvia</h2>
        <p className="m-0 font-semibold">{textoNivel(alerta.nivel)}</p>
        <p className="m-0">{alerta.mensaje}</p>
        {lluvia && <p className={`m-0 text-xs ${sala.muted}`}>{lluvia}</p>}
        <p className={`m-0 text-xs ${sala.dim}`}>{fecha ? `Fuente: ${alerta.fuente} · pronóstico del ${fecha}` : `Fuente: ${alerta.fuente}`}</p>
      </div>
      <p className="m-0 text-sm">{datos.mensaje}</p>
      {datos.items.length > 0 && (
        <ul aria-label="Elementos priorizados" className="m-0 grid list-none gap-2 p-0">
          {datos.items.map((item) => {
            const clave = `${item.origen}:${item.idElemento}`;
            return (
              <li key={clave} className={`${sala.panel} grid gap-1.5 p-3 text-sm`}>
                <strong>{item.nombre}</strong>
                <span className={`text-xs ${sala.muted}`}>{`${item.tipo} · ${ORIGEN_TEXTO[item.origen] ?? item.origen}`}</span>
                <span className={`text-xs ${sala.muted}`}>{`Susceptibilidad ${item.susceptibilidadClase} (${indice(item.susceptibilidadIndice)}) · a ${Math.round(item.distanciaM)} m del tramo ${item.idTramoCercano}`}</span>
                <span className="text-xs">{`Prioridad sugerida: ${item.prioridadSugerida}`}</span>
                <div className="flex flex-wrap gap-2">
                  <button type="button" className={sala.secondary} onClick={() => onVerPunto(item.lat, item.lon)}>Ver en el mapa</button>
                  <button type="button" className={sala.secondary} aria-expanded={abierto === clave} onClick={() => setAbierto(abierto === clave ? null : clave)}>Orden preventiva</button>
                </div>
                {abierto === clave && (
                  <OrdenPreventivaForm elemento={item} onHecho={(mensaje) => { setAbierto(null); onHecho(mensaje); }} />
                )}
              </li>
            );
          })}
        </ul>
      )}
    </div>
  );
}
