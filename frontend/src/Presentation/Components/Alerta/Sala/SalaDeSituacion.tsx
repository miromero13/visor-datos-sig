import { useEffect, useRef, useState, type ReactNode } from "react";
import { Link } from "react-router-dom";
import type { Map as GLMap } from "maplibre-gl";
import type { CuentaAlerta } from "@/Application/Services/alertaAuth";
import { getCatalogo, type CatalogoIncidentes } from "@/Application/Services/alertaPublic";
import { ROLES_REVISORES, type RestriccionSinRemapear, type TramosGeoJson } from "@/Application/Services/alertaEquipo";
import { cargarAlertaCore } from "@/Infrastructure/Engine/alertaCore";
import { crearCacheGrafo } from "@/Infrastructure/Storage/grafoCache";
import { useMotorSala, type DependenciasMotorSala } from "@/Presentation/Hooks/useMotorSala";
import { useBaseMap } from "@/Presentation/Hooks/useBaseMap";
import { useSala } from "@/Presentation/Hooks/useSala";
import { SANTA_CRUZ_CENTER } from "@/Infrastructure/Maps/photon";
import {
  CAPA_SALA, COLOR_SALA_BLOQUEO, COLOR_SALA_PENALIZACION, COLOR_SALA_TRAMO_PROPUESTO, dibujarIncidentesSala, dibujarRestriccionesSala, dibujarTramosPropuestos,
} from "@/Infrastructure/Maps/alertaLayers";
import { BandejaFiltros } from "./BandejaFiltros";
import { BandejaLista } from "./BandejaLista";
import { IncidenteDetalle } from "./IncidenteDetalle";
import { RemapearForm } from "./RemapearForm";
import { RestriccionesResumen } from "./RestriccionesResumen";
import { sala } from "./salaStyles";

const textoConexion = { conectando: "Conectando…", "en-vivo": "En vivo", reconectando: "Reconectando…", desconectado: "Sin conexión en vivo" };
const colorConexion = { conectando: "#f5b04a", "en-vivo": "#62d69e", reconectando: "#f5b04a", desconectado: "#ff6b6b" };

interface Remapeo { restriccion: RestriccionSinRemapear; tramos: number[] }

/**
 * Sala de situación of `/panel` (PT-21, design 01): live inbox and map in sync, incident detail and the review
 * actions, restrictions drawn on their segments and the re-validation of the ones a graph reload could not re-map.
 * `children` is the account box (session, local link, account deletion). `dependenciasMotor` loads alerta-core in
 * WebAssembly, only when someone picks segments on the map.
 */
export function SalaDeSituacion({ cuenta, children, dependenciasMotor }: { cuenta: CuentaAlerta; children?: ReactNode; dependenciasMotor?: DependenciasMotorSala }) {
  const s = useSala();
  const [catalogo, setCatalogo] = useState<CatalogoIncidentes | null>(null);
  const [seleccionado, setSeleccionado] = useState<string | null>(null);
  const [sugeridos, setSugeridos] = useState<TramosGeoJson | null>(null);
  const [remapeo, setRemapeo] = useState<Remapeo | null>(null);
  const [geometriaRemapeo, setGeometriaRemapeo] = useState<TramosGeoJson | null>(null);
  const [eligiendo, setEligiendo] = useState(false);
  const [avisoMapa, setAvisoMapa] = useState("");
  const [deps] = useState<DependenciasMotorSala>(() => dependenciasMotor ?? { cargarMotor: cargarAlertaCore, cache: crearCacheGrafo() });
  const motor = useMotorSala(deps);
  const containerRef = useRef<HTMLDivElement>(null);
  const mapRef = useRef<GLMap | null>(null);
  const { map, error: mapError, styleVersion } = useBaseMap(containerRef, {
    center: [SANTA_CRUZ_CENTER.lon, SANTA_CRUZ_CENTER.lat],
    zoom: 12,
    onClick: (point, screen) => {
      if (remapeo && eligiendo) {
        if (motor.estado.estado !== "listo") return;
        const ajuste = motor.estado.motor.ajustar(point);
        if (!ajuste) { setAvisoMapa("No hay un tramo a menos de 50 m de donde tocaste."); return; }
        setAvisoMapa("");
        const { tramos } = remapeo;
        setRemapeo({ ...remapeo, tramos: tramos.includes(ajuste.idTramo) ? tramos.filter((t) => t !== ajuste.idTramo) : [...tramos, ajuste.idTramo] });
        return;
      }
      const hit = mapRef.current?.queryRenderedFeatures([screen.x, screen.y], { layers: [CAPA_SALA] })?.[0];
      if (hit?.properties?.id) setSeleccionado(String(hit.properties.id));
    },
  });
  mapRef.current = map;
  const revisa = cuenta.roles.some((rol) => ROLES_REVISORES.includes(rol));

  useEffect(() => {
    getCatalogo().then(setCatalogo).catch(() => { /* filters by category stay empty */ });
  }, []);

  // One effect, in drawing order: segment lines below the incident points.
  useEffect(() => {
    if (!map) return;
    dibujarRestriccionesSala(map, s.vigentes ?? []);
    dibujarTramosPropuestos(map, "sugeridos", seleccionado ? sugeridos : null);
    dibujarTramosPropuestos(map, "remapeo", remapeo ? geometriaRemapeo : null);
    dibujarIncidentesSala(map, s.mapa, seleccionado);
  }, [map, s.mapa, s.vigentes, seleccionado, sugeridos, remapeo, geometriaRemapeo, styleVersion]);

  // Someone else re-validated the restriction being re-mapped (hub → reload): close the form and say so.
  useEffect(() => {
    if (!remapeo || !s.sinRemapear || s.sinRemapear.some((r) => r.idRestriccion === remapeo.restriccion.idRestriccion)) return;
    s.setAnuncio(`Otra persona ya re-validó la restricción del tramo ${remapeo.restriccion.idTramo}.`);
    cerrarRemapeo();
    // Only a new list decides it.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [s.sinRemapear]);

  function cerrarRemapeo() {
    setRemapeo(null);
    setEligiendo(false);
    setAvisoMapa("");
    setGeometriaRemapeo(null);
  }

  const elegir = (valor: boolean) => {
    setEligiendo(valor);
    setAvisoMapa("");
    if (valor) void motor.cargar();
  };

  const revalidada = (mensaje: string, idRestriccion: number) => {
    if (remapeo?.restriccion.idRestriccion === idRestriccion) cerrarRemapeo();
    s.setAnuncio(mensaje);
    s.recargar();
  };

  const abrir = (id: string) => {
    setSeleccionado(id);
    const item = s.mapa.find((candidate) => candidate.id === id) ?? s.bandeja?.items.find((candidate) => candidate.id === id);
    if (map && item) map.easeTo({ center: [item.lon, item.lat] });
  };

  const items = s.bandeja?.items ?? [];
  const soloPendientes = s.filtro.estados.length === 1 && s.filtro.estados[0] === "Pendiente" && !s.filtro.categoria && !s.filtro.idTipo;
  const candidatos = [...s.mapa, ...items.filter((item) => !s.mapa.some((m) => m.id === item.id))];

  return (
    <div className="grid min-h-[100dvh] grid-rows-[auto_1fr] bg-[#0a0d11] text-[#e7edf3]">
      <header className="flex flex-wrap items-center justify-between gap-3 border-b border-white/10 px-4 py-3">
        <div>
          <p className="m-0 text-xs font-semibold tracking-wide text-[#5fd4e6]">Alerta Cruceña</p>
          <h1 className="m-0 text-xl font-semibold tracking-tight">Sala de situación</h1>
        </div>
        <div className="flex flex-wrap items-center gap-3 text-sm">
          <span className="inline-flex items-center gap-2" data-testid="estado-conexion">
            <span aria-hidden="true" className="size-2.5 rounded-full" style={{ background: colorConexion[s.conexion] }} />
            {textoConexion[s.conexion]}
          </span>
          {s.conexion === "desconectado" && <button type="button" className={sala.secondary} onClick={s.reconectar}>Reconectar</button>}
          <Link to="/panel/escenarios" className="text-[#a2afbc] underline">Mesa de escenarios</Link>
          <Link to="/" className="text-[#a2afbc] underline">Mapa público</Link>
          <details className="relative">
            <summary className="cursor-pointer rounded-lg border border-white/15 px-3 py-1.5">Tu cuenta</summary>
            <div className="absolute right-0 z-20 mt-2 w-[min(440px,90vw)] rounded-xl bg-white p-1 text-slate-800 shadow-xl">{children}</div>
          </details>
        </div>
        <p role="status" aria-live="polite" className="m-0 w-full text-sm text-[#5fd4e6] empty:hidden">{s.anuncio}</p>
      </header>

      <div className="grid min-h-0 grid-cols-1 lg:grid-cols-[340px_1fr_400px]">
        <section aria-label="Bandeja" className="grid content-start gap-3 overflow-y-auto border-r border-white/10 p-3 lg:h-[calc(100dvh-65px)]">
          <BandejaFiltros filtro={s.filtro} catalogo={catalogo} onCambiar={s.setFiltro} />
          {s.error && <p role="alert" className={sala.error}>{s.error}</p>}
          {s.cargando && !s.bandeja && <p role="status" className={`m-0 text-sm ${sala.muted}`}>Cargando bandeja…</p>}
          {s.bandeja && (
            <p className={`m-0 text-xs ${sala.muted}`}>{s.bandeja.total === 1 ? "1 incidente" : `${s.bandeja.total} incidentes`}{items.length < s.bandeja.total ? ` · mostrando ${items.length}` : ""}</p>
          )}
          {s.bandeja && items.length === 0 && (
            <p className={`m-0 text-sm ${sala.muted}`}>{soloPendientes ? "No hay reportes pendientes. Cuando llegue uno aparece acá en el momento." : "No hay incidentes con estos filtros."}</p>
          )}
          <BandejaLista items={items} seleccionado={seleccionado} nuevos={s.nuevos} onSeleccionar={abrir} />
          {s.bandeja && items.length < s.bandeja.total && <button type="button" className={sala.secondary} onClick={() => void s.cargarMas()}>Cargar más</button>}
          <div className={`${sala.panel} p-3`}>
            <h2 className={`${sala.label} m-0 mb-2`}>Restricciones</h2>
            <RestriccionesResumen
              vigentes={s.vigentes}
              sinRemapear={s.sinRemapear}
              grafoNoDisponible={s.grafoNoDisponible}
              onAbrir={abrir}
              puedeRevalidar={revisa}
              remapeando={remapeo?.restriccion.idRestriccion ?? null}
              onRemapear={(restriccion) => { cerrarRemapeo(); setRemapeo({ restriccion, tramos: [] }); }}
              onHecho={revalidada}
              formularioRemapeo={remapeo && (
                <RemapearForm
                  key={remapeo.restriccion.idRestriccion}
                  restriccion={remapeo.restriccion}
                  tramos={remapeo.tramos}
                  onTramos={(tramos) => setRemapeo((previous) => previous && { ...previous, tramos })}
                  eligiendo={eligiendo}
                  onEligiendo={elegir}
                  motor={motor.estado}
                  avisoMapa={avisoMapa}
                  onGeometria={setGeometriaRemapeo}
                  onHecho={(mensaje) => revalidada(mensaje, remapeo.restriccion.idRestriccion)}
                  onCancelar={cerrarRemapeo}
                />
              )}
            />
          </div>
        </section>

        <div className="relative min-h-[50vh] lg:h-[calc(100dvh-65px)]">
          <div ref={containerRef} className="absolute inset-0" role="region" aria-label="Mapa de incidentes pendientes y activos" />
          <ul aria-label="Leyenda del mapa" className="absolute bottom-8 left-3 m-0 grid list-none gap-1 rounded-lg bg-[#11161d] p-2.5 text-xs">
            <li className="flex items-center gap-2"><span aria-hidden="true" className="size-2.5 rounded-full bg-[#f5b04a]" />Pendiente</li>
            <li className="flex items-center gap-2"><span aria-hidden="true" className="size-2.5 rounded-full bg-[#5fd4e6]" />Validado</li>
            <li className="flex items-center gap-2"><span aria-hidden="true" className="size-2.5 rounded-full bg-[#b28dff]" />Derivado</li>
            <li className="flex items-center gap-2"><span aria-hidden="true" className="h-1 w-4 rounded" style={{ background: COLOR_SALA_BLOQUEO }} />Tramo bloqueado</li>
            <li className="flex items-center gap-2"><span aria-hidden="true" className="h-0 w-4 border-t-4 border-dashed" style={{ borderColor: COLOR_SALA_PENALIZACION }} />Tramo penalizado</li>
            <li className="flex items-center gap-2"><span aria-hidden="true" className="h-0 w-4 border-t-2 border-dashed" style={{ borderColor: COLOR_SALA_TRAMO_PROPUESTO }} />Tramo sugerido o elegido</li>
          </ul>
          {remapeo && eligiendo && (
            <p role="status" className="absolute inset-x-3 top-3 m-0 rounded-lg bg-[#11161d] p-3 text-sm text-[#5fd4e6]">Tocá el mapa para marcar o desmarcar tramos.</p>
          )}
          {mapError && <p role="alert" className="absolute inset-x-3 top-3 m-0 rounded-lg bg-[#11161d] p-3 text-sm text-[#ffb3b3]">{mapError}</p>}
        </div>

        <section aria-label="Detalle del incidente" className="overflow-y-auto border-l border-white/10 p-4 lg:h-[calc(100dvh-65px)]">
          {seleccionado ? (
            <IncidenteDetalle
              id={seleccionado}
              roles={cuenta.roles}
              catalogo={catalogo}
              candidatos={candidatos}
              cambio={s.cambio?.id === seleccionado ? s.cambio.n : 0}
              onHecho={(mensaje) => { s.setAnuncio(mensaje); s.recargar(); }}
              onTramosSugeridos={setSugeridos}
            />
          ) : (
            <p className={`m-0 text-sm ${sala.muted}`}>Elegí un incidente de la bandeja o del mapa.</p>
          )}
        </section>
      </div>
    </div>
  );
}
