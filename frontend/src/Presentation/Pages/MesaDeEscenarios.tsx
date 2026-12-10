import { useState, type ReactNode } from "react";
import { Link } from "react-router-dom";
import type { CuentaAlerta } from "@/Application/Services/alertaAuth";
import { fuenteServiciosApi, type FuenteServicios } from "@/Application/Services/serviciosEmergencia";
import { cargarAlertaCore } from "@/Infrastructure/Engine/alertaCore";
import { crearCacheGrafo } from "@/Infrastructure/Storage/grafoCache";
import { useMesaEscenarios, type DependenciasMesa, type PasoMesa } from "@/Presentation/Hooks/useMesaEscenarios";
import { MesaTrabajo } from "@/Presentation/Components/Alerta/Mesa/MesaTrabajo";
import { mesa } from "@/Presentation/Components/Alerta/Mesa/mesaStyles";
import { BotonTema } from "@/Presentation/Components/Alerta/BotonTema";
import { estiloTema } from "@/Presentation/Components/Alerta/temaAlerta";
import { useTemaAlerta } from "@/Presentation/Hooks/useTemaAlerta";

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
 * alerta-core WebAssembly package never reach the public map's bundle. Same floating language as the Sala: the map
 * fills the page and the bar, tools and results float over it, in the light or dark Alerta theme.
 */
export default function MesaDeEscenarios({ cuenta, children, dependencias, fuenteServicios = fuenteServiciosApi }: Props) {
  const [deps] = useState<DependenciasMesa>(() => dependencias ?? { cargarMotor: cargarAlertaCore, cache: crearCacheGrafo() });
  const carga = useMesaEscenarios(deps);
  const sinCalles = carga.estado === "listo" && carga.motor.info.aristas === 0;

  const { tema } = useTemaAlerta();
  const tarjeta = (contenido: ReactNode) => (
    <div className="absolute inset-0 grid place-items-center p-4 pt-[96px]">{contenido}</div>
  );

  return (
    <div
      data-tema={tema}
      style={estiloTema(tema)}
      className={
        `relative h-[100dvh] overflow-hidden ${mesa.page} ` +
        // Floating controls replace MapLibre's; the mandatory attribution moves to the visible map area.
        "[&_.maplibregl-ctrl-top-left]:hidden [&_.maplibregl-ctrl-bottom-right]:bottom-[calc(55dvh+3rem)] " +
        "lg:[&_.maplibregl-ctrl-bottom-right]:bottom-0 lg:[&_.maplibregl-ctrl-bottom-right]:right-[432px]"
      }
    >
      {carga.estado === "listo" && !sinCalles && (
        <MesaTrabajo motor={carga.motor} meta={carga.meta} desdeCache={carga.desdeCache} restricciones={carga.restricciones} instante={carga.instante} fuenteServicios={fuenteServicios} tema={tema} />
      )}
      {carga.estado === "cargando" && tarjeta(<p role="status" className={`${mesa.glass} m-0 max-w-xl px-5 py-4 text-center text-sm ${mesa.muted}`}>{textoPaso[carga.paso]}</p>)}
      {carga.estado === "error" && tarjeta(<p role="alert" className={`${mesa.glass} m-0 max-w-xl p-4 text-sm`}>{carga.mensaje}</p>)}
      {sinCalles && tarjeta(<p className={`${mesa.glass} m-0 max-w-xl p-4 text-sm`}>El grafo vigente no tiene calles cargadas: no hay nada para simular todavía.</p>)}

      <header className="pointer-events-none absolute inset-x-2 top-2 z-20 flex flex-wrap items-start gap-2 lg:inset-x-4 lg:top-4 lg:flex-nowrap lg:gap-3">
        <div className={`${mesa.glass} pointer-events-auto flex h-[52px] w-full shrink-0 items-center gap-2.5 pl-2.5 pr-3.5 lg:w-[360px]`}>
          <svg width="28" height="28" viewBox="0 0 28 28" aria-hidden="true" className="flex-none">
            <circle cx="14" cy="14" r="12.5" fill="none" stroke="var(--a-acento)" strokeWidth="1.5" />
            <circle cx="14" cy="14" r="7.5" fill="none" stroke="var(--a-acento)" strokeOpacity=".5" />
            <path d="M6 17c3-2 5 2 8 0s5 2 8 0" fill="none" stroke="var(--a-texto)" strokeWidth="1.8" strokeLinecap="round" />
          </svg>
          <div className="min-w-0">
            <p className="m-0 truncate text-[15px] font-semibold leading-tight tracking-[0.01em]">Alerta Cruceña</p>
            <h1 className={`m-0 truncate text-[12.5px] font-normal leading-tight ${mesa.muted}`}>Mesa de escenarios</h1>
          </div>
          <span className={`ml-auto hidden truncate text-xs sm:inline ${mesa.dim}`}>Simulación de cortes</span>
        </div>

        <div className={`${mesa.glass} pointer-events-auto flex flex-wrap items-center gap-3 px-3 py-2 text-sm lg:ml-auto lg:flex-nowrap`}>
          <span className={`max-w-[200px] truncate ${mesa.muted}`}>{cuenta.nombre ?? cuenta.email}</span>
          <Link to="/panel" className={mesa.link}>Sala de situación</Link>
          <Link to="/" className={mesa.link}>Mapa público</Link>
          <details className="relative">
            <summary className="cursor-pointer rounded-lg border border-[var(--a-borde-fuerte)] px-3 py-1.5 hover:bg-[var(--a-hover)]">Tu cuenta</summary>
            <div className="absolute right-0 z-30 mt-2 w-[min(440px,90vw)] rounded-xl border border-[var(--a-borde)] bg-[var(--a-panel)] p-1 text-[var(--a-texto)] shadow-[var(--a-sombra)]">{children}</div>
          </details>
          <BotonTema />
        </div>
      </header>
    </div>
  );
}
