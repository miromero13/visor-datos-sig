import { useState, type ReactNode } from "react";
import { Link } from "react-router-dom";
import type { CuentaAlerta } from "@/Application/Services/alertaAuth";
import { fuenteServiciosSinEndpoint, type FuenteServicios } from "@/Application/Services/serviciosEmergencia";
import { cargarAlertaCore } from "@/Infrastructure/Engine/alertaCore";
import { crearCacheGrafo } from "@/Infrastructure/Storage/grafoCache";
import { useMesaEscenarios, type DependenciasMesa, type PasoMesa } from "@/Presentation/Hooks/useMesaEscenarios";
import { MesaTrabajo } from "@/Presentation/Components/Alerta/Mesa/MesaTrabajo";
import { mesa } from "@/Presentation/Components/Alerta/Mesa/mesaStyles";

const textoPaso: Record<PasoMesa, string> = {
  metadatos: "Consultando el grafo vial vigente…",
  descarga: "Descargando la red vial…",
  verificacion: "Verificando la suma SHA-256…",
  motor: "Cargando el motor de ruteo en tu navegador…",
};

interface Props {
  cuenta: CuentaAlerta;
  /** Account box (session, local link, deletion), shown inside "Tu cuenta". */
  children?: ReactNode;
  dependencias?: DependenciasMesa;
  fuenteServicios?: FuenteServicios;
}

/**
 * `/panel/escenarios` (PT-64, design 02), team roles only (guarded by `PanelPage`). Lazily loaded: this chunk and the
 * alerta-core WebAssembly package never reach the public map's bundle.
 */
export default function MesaDeEscenarios({ cuenta, children, dependencias, fuenteServicios = fuenteServiciosSinEndpoint }: Props) {
  const [deps] = useState<DependenciasMesa>(() => dependencias ?? { cargarMotor: cargarAlertaCore, cache: crearCacheGrafo() });
  const carga = useMesaEscenarios(deps);
  const sinCalles = carga.estado === "listo" && carga.motor.info.aristas === 0;

  return (
    <div className={`grid min-h-[100dvh] grid-rows-[auto_1fr] ${mesa.page}`}>
      <header className="flex flex-wrap items-center justify-between gap-3 border-b border-[#d4dbe2] bg-[#f8fafb] px-4 py-3">
        <div>
          <p className="m-0 text-xs font-semibold tracking-wide text-[#1f5fd6]">Alerta Cruceña · simulación de cortes</p>
          <h1 className="m-0 text-xl font-semibold tracking-tight">Mesa de escenarios</h1>
        </div>
        <div className="flex flex-wrap items-center gap-3 text-sm">
          <span className={mesa.muted}>{cuenta.nombre ?? cuenta.email}</span>
          <Link to="/panel" className="text-[#1f5fd6] underline">Sala de situación</Link>
          <Link to="/" className="text-[#1f5fd6] underline">Mapa público</Link>
          <details className="relative">
            <summary className="cursor-pointer rounded-lg border border-[#b9c4ce] bg-white px-3 py-1.5">Tu cuenta</summary>
            <div className="absolute right-0 z-20 mt-2 w-[min(440px,90vw)] rounded-xl bg-white p-1 text-slate-800 shadow-xl">{children}</div>
          </details>
        </div>
      </header>

      {carga.estado === "cargando" && <p role="status" className={`m-0 p-8 text-center text-sm ${mesa.muted}`}>{textoPaso[carga.paso]}</p>}
      {carga.estado === "error" && (
        <div className="p-8">
          <p role="alert" className={`mx-auto max-w-xl ${mesa.panel} text-sm`}>{carga.mensaje}</p>
        </div>
      )}
      {sinCalles && (
        <div className="p-8">
          <p className={`mx-auto max-w-xl ${mesa.panel} text-sm`}>El grafo vigente no tiene calles cargadas: no hay nada para simular todavía.</p>
        </div>
      )}
      {carga.estado === "listo" && !sinCalles && (
        <MesaTrabajo motor={carga.motor} meta={carga.meta} desdeCache={carga.desdeCache} restricciones={carga.restricciones} instante={carga.instante} fuenteServicios={fuenteServicios} />
      )}
    </div>
  );
}
