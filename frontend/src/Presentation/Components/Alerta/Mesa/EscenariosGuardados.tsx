import { useEffect, useState } from "react";
import { getAccesibilidadEquipo, listarEscenarios, type EscenarioResumen, type RespuestaAccesibilidad } from "@/Application/Services/alertaAnalisis";
import { ApiError } from "@/Application/Services/alertaEquipo";
import type { TipoServicio } from "@/Application/Services/serviciosEmergencia";
import { formatoFechaHora, formatoMs } from "./mesaFormato";
import { mesa } from "./mesaStyles";

interface Props {
  version: number;
  servicio: TipoServicio;
  activoId: number | null;
  onVer: (respuesta: RespuestaAccesibilidad | null) => void;
}

/**
 * Saved Mesa scenarios (`GET /api/analisis/escenarios`): lets validators inspect any confirmed scenario's
 * persisted accessibility (`GET /api/analisis/accesibilidad?escenario=<id>`) on the map.
 */
export function EscenariosGuardados({ version, servicio, activoId, onVer }: Props) {
  const [items, setItems] = useState<EscenarioResumen[] | null>(null);
  const [error, setError] = useState("");
  const [cargandoId, setCargandoId] = useState<number | null>(null);

  useEffect(() => {
    let activo = true;
    listarEscenarios()
      .then((lista) => { if (activo) { setItems(lista); setError(""); } })
      .catch((err: unknown) => {
        if (!activo) return;
        if (err instanceof ApiError && err.status === 403) {
          setItems([]);
          setError("Solo Validador o Administrador puede consultar los escenarios guardados.");
        } else {
          setItems([]);
          setError(err instanceof Error && err.message ? err.message : "No pudimos consultar los escenarios guardados.");
        }
      });
    return () => { activo = false; };
  }, [version]);

  const abrir = async (id: number) => {
    if (activoId === id) {
      onVer(null);
      return;
    }
    setCargandoId(id);
    setError("");
    try {
      const resp = await getAccesibilidadEquipo(id, servicio);
      onVer(resp);
    } catch (err) {
      setError(err instanceof Error && err.message ? err.message : "No pudimos cargar ese escenario guardado.");
    } finally {
      setCargandoId(null);
    }
  };

  return (
    <section aria-labelledby="mesa-guardados-titulo" className={`${mesa.panel} grid gap-2`}>
      <div className="flex items-center justify-between gap-2">
        <h2 id="mesa-guardados-titulo" className="m-0 text-sm font-semibold">Escenarios guardados</h2>
        {activoId !== null && (
          <button type="button" className={`text-xs font-medium ${mesa.link}`} onClick={() => onVer(null)}>
            Volver a simulación en vivo
          </button>
        )}
      </div>
      {error && <p role="alert" className={mesa.error}>{error}</p>}
      {items === null && !error && <p role="status" className={`m-0 text-sm ${mesa.muted}`}>Cargando escenarios guardados…</p>}
      {items && items.length === 0 && !error && <p className={`m-0 text-sm ${mesa.muted}`}>Todavía no hay escenarios guardados.</p>}
      {items && items.length > 0 && (
        <ul className="m-0 grid list-none gap-2 p-0">
          {items.map((item) => {
            const seleccionado = activoId === item.id;
            return (
              <li key={item.id} className={`grid gap-1 rounded-lg border p-2 text-sm ${seleccionado ? "border-[var(--a-acento)] bg-[var(--a-hover)]" : "border-[var(--a-borde)] bg-[var(--a-control)]"}`}>
                <div className="flex items-start justify-between gap-2">
                  <span className="font-medium">{item.nombre || `Escenario #${item.id}`}</span>
                  <button
                    type="button"
                    className={`shrink-0 text-xs font-medium disabled:opacity-50 ${mesa.link}`}
                    disabled={cargandoId === item.id}
                    onClick={() => void abrir(item.id)}
                  >
                    {cargandoId === item.id ? "Cargando…" : seleccionado ? "Ocultar" : "Ver en el mapa"}
                  </button>
                </div>
                <p className={`m-0 text-xs ${mesa.dim}`}>
                  {`${formatoFechaHora(item.fecha)} · ${item.cantidadTramos === 1 ? "1 tramo" : `${item.cantidadTramos} tramos`} · ${formatoMs(item.calculoMs)}`}
                </p>
              </li>
            );
          })}
        </ul>
      )}
    </section>
  );
}
