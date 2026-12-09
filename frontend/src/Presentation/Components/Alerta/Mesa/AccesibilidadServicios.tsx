import { useEffect, useMemo, useState } from "react";
import type { TramoEscenario } from "@/Application/Services/escenarios";
import type { EstadoServicios, FuenteServicios } from "@/Application/Services/serviciosEmergencia";
import type { MotorEscenarios } from "@/Infrastructure/Engine/motorEscenarios";
import { formatoEntero, formatoMs } from "./mesaFormato";
import { mesa } from "./mesaStyles";

interface Props { motor: MotorEscenarios; tramos: TramoEscenario[]; instante: Date; fuente: FuenteServicios }

/**
 * Accessibility to emergency services per H3 cell (E9.1), recomputed live with the scenario. It needs service
 * locations from the API; until that endpoint exists the panel states the gap and computes nothing.
 */
export function AccesibilidadServicios({ motor, tramos, instante, fuente }: Props) {
  const [estado, setEstado] = useState<EstadoServicios | null>(null);

  useEffect(() => {
    let activo = true;
    fuente.listar()
      .then((r) => { if (activo) setEstado(r); })
      .catch(() => { if (activo) setEstado({ disponible: false, motivo: "No se pudieron consultar los servicios de emergencia." }); });
    return () => { activo = false; };
  }, [fuente]);

  const servicios = estado?.disponible ? estado.servicios : null;
  const base = useMemo(() => (servicios?.length ? motor.accesibilidad(servicios, [], instante) : null), [motor, servicios, instante]);
  const escenario = useMemo(() => (servicios?.length ? motor.accesibilidad(servicios, tramos, instante) : null), [motor, servicios, tramos, instante]);

  return (
    <section aria-labelledby="mesa-acc-titulo" className={`${mesa.panel} grid gap-2`}>
      <h2 id="mesa-acc-titulo" className="m-0 text-sm font-semibold">Accesibilidad a servicios de emergencia</h2>
      {!estado && <p role="status" className={`m-0 text-sm ${mesa.muted}`}>Consultando servicios…</p>}
      {estado && !estado.disponible && <p className={`m-0 text-sm ${mesa.muted}`}>{estado.motivo}</p>}
      {servicios && servicios.length === 0 && <p className={`m-0 text-sm ${mesa.muted}`}>No hay servicios de emergencia cargados.</p>}
      {servicios && base && escenario && (
        <>
          <p className="m-0 text-sm font-medium">{`${formatoEntero(escenario.celdas)} hexágonos H3 alcanzados · sin ruta: base ${formatoEntero(base.sinRuta)}, escenario ${formatoEntero(escenario.sinRuta)}`}</p>
          <p className={`m-0 text-xs ${mesa.dim}`}>
            {`${servicios.length === 1 ? "1 servicio" : `${servicios.length} servicios`} · ${[...new Set(servicios.map((s) => `${s.fuente} (${s.fecha})`))].join("; ")} · recalculado en ${formatoMs(escenario.ms)}`}
          </p>
        </>
      )}
    </section>
  );
}
