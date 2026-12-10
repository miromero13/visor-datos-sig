import { useState, type KeyboardEvent, type ReactNode } from "react";
import { Link, useSearchParams } from "react-router-dom";
import type { CuentaAlerta } from "@/Application/Services/alertaAuth";
import { CategoriasServicioAdmin } from "@/Presentation/Components/Alerta/Admin/CategoriasServicioAdmin";
import { CuentasAdmin } from "@/Presentation/Components/Alerta/Admin/CuentasAdmin";
import { EntidadesAdmin } from "@/Presentation/Components/Alerta/Admin/EntidadesAdmin";
import { MetricasAdmin } from "@/Presentation/Components/Alerta/Admin/MetricasAdmin";
import { ServiciosAdmin } from "@/Presentation/Components/Alerta/Admin/ServiciosAdmin";
import { TiposIncidenteAdmin } from "@/Presentation/Components/Alerta/Admin/TiposIncidenteAdmin";
import { UmbralesAdmin } from "@/Presentation/Components/Alerta/Admin/UmbralesAdmin";
import { BotonTema } from "@/Presentation/Components/Alerta/BotonTema";
import { estiloTema, ui } from "@/Presentation/Components/Alerta/temaAlerta";
import { useTemaAlerta } from "@/Presentation/Hooks/useTemaAlerta";

const PESTANAS = [
  { id: "entidades", nombre: "Entidades responsables" },
  { id: "tipos", nombre: "Tipos de incidente" },
  { id: "servicios", nombre: "Servicios y puntos" },
  { id: "categorias", nombre: "Categorías de servicio" },
  { id: "cuentas", nombre: "Cuentas y roles" },
  { id: "umbrales", nombre: "Umbrales de lluvia" },
  { id: "metricas", nombre: "Métricas" },
] as const;
type Pestana = (typeof PESTANAS)[number]["id"];

/**
 * Administration of Alerta Cruceña at `/panel/admin` (Administrador only; T34), in its own lazily loaded chunk:
 * responsible entities, incident types, emergency services & POIs (manual + OSM sync), service categories,
 * accounts and roles, rain thresholds, and operational metrics. `PanelPage` keeps every other role out. `children` is the account box.
 */
export default function AdminAlerta({ cuenta, children }: { cuenta: CuentaAlerta; children?: ReactNode }) {
  const [searchParams] = useSearchParams();
  const inicialTab = searchParams.get("tab");
  const tabValida = PESTANAS.some((p) => p.id === inicialTab) ? (inicialTab as Pestana) : "entidades";
  const [pestana, setPestana] = useState<Pestana>(tabValida);
  const { tema } = useTemaAlerta();

  // Arrow keys move between tabs (WAI-ARIA tabs pattern).
  const teclas = (event: KeyboardEvent<HTMLDivElement>) => {
    if (event.key !== "ArrowRight" && event.key !== "ArrowLeft") return;
    const i = PESTANAS.findIndex((p) => p.id === pestana);
    const siguiente = PESTANAS[(i + (event.key === "ArrowRight" ? 1 : PESTANAS.length - 1)) % PESTANAS.length];
    setPestana(siguiente.id);
    document.getElementById(`admin-tab-${siguiente.id}`)?.focus();
  };

  return (
    <div data-tema={tema} style={estiloTema(tema)} className={`min-h-[100dvh] ${ui.pagina}`}>
      <header className={`flex flex-wrap items-center justify-between gap-3 border-b ${ui.borde} px-4 py-3`}>
        <div>
          <p className={`m-0 text-xs font-semibold tracking-wide ${ui.acento}`}>Alerta Cruceña</p>
          <h1 className="m-0 text-xl font-semibold tracking-tight">Administración de Alerta Cruceña</h1>
        </div>
        <div className="flex flex-wrap items-center gap-3 text-sm">
          <Link to="/panel" className={`${ui.tenue} underline`}>Volver a la Sala</Link>
          <details className="relative">
            <summary className={`cursor-pointer rounded-lg border border-[var(--a-borde-fuerte)] px-3 py-1.5 ${ui.hover}`}>Tu cuenta</summary>
            <div className={`absolute right-0 z-20 mt-2 w-[min(440px,90vw)] p-1 ${ui.vidrio} ${ui.texto}`}>{children}</div>
          </details>
          <BotonTema />
        </div>
      </header>
      <main className="mx-auto grid w-full max-w-4xl gap-4 p-4">
        <div role="tablist" aria-label="Secciones de administración" className="flex flex-wrap gap-2" onKeyDown={teclas}>
          {PESTANAS.map((p) => (
            <button
              key={p.id}
              id={`admin-tab-${p.id}`}
              type="button"
              role="tab"
              aria-selected={pestana === p.id}
              aria-controls={`admin-panel-${p.id}`}
              tabIndex={pestana === p.id ? 0 : -1}
              className={`rounded-lg px-3 py-1.5 text-sm font-medium ${pestana === p.id ? "bg-[var(--a-acento)] text-[var(--a-tinta-acento)]" : "border border-[var(--a-borde-fuerte)] text-[var(--a-texto)] hover:bg-[var(--a-hover)]"}`}
              onClick={() => setPestana(p.id)}
            >
              {p.nombre}
            </button>
          ))}
        </div>
        <section id={`admin-panel-${pestana}`} role="tabpanel" aria-labelledby={`admin-tab-${pestana}`}>
          {pestana === "entidades" && <EntidadesAdmin />}
          {pestana === "tipos" && <TiposIncidenteAdmin />}
          {pestana === "servicios" && <ServiciosAdmin />}
          {pestana === "categorias" && <CategoriasServicioAdmin />}
          {pestana === "cuentas" && <CuentasAdmin yo={cuenta} />}
          {pestana === "umbrales" && <UmbralesAdmin />}
          {pestana === "metricas" && <MetricasAdmin />}
        </section>
      </main>
    </div>
  );
}
