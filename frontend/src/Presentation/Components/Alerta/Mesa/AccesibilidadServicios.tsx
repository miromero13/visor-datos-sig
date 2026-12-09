import { useEffect, useMemo, useState } from "react";
import {
  construirHexagonosSimulados,
  evaluarUmbral,
  getAccesibilidadEquipo,
  type HexagonosAccesibilidad,
  type RespuestaAccesibilidad,
} from "@/Application/Services/alertaAnalisis";
import type { TramoEscenario } from "@/Application/Services/escenarios";
import type { EstadoServicios, FuenteServicios, ServicioEmergencia, TipoServicio } from "@/Application/Services/serviciosEmergencia";
import type { MotorEscenarios } from "@/Infrastructure/Engine/motorEscenarios";
import type { ModoAccesibilidad } from "@/Infrastructure/Maps/analisisLayers";
import { formatoEntero, formatoFechaHora, formatoMs } from "./mesaFormato";
import { mesa } from "./mesaStyles";

export interface CapaAccesibilidadMesa {
  hexagonos: HexagonosAccesibilidad | null;
  modo: ModoAccesibilidad;
  servicios: ServicioEmergencia[] | null;
}

interface Props {
  motor: MotorEscenarios;
  tramos: TramoEscenario[];
  instante: Date;
  fuente: FuenteServicios;
  servicio: TipoServicio;
  onServicio: (tipo: TipoServicio) => void;
  onCapa?: (capa: CapaAccesibilidadMesa) => void;
}

/**
 * Accessibility to emergency services per H3 cell (E9.1), recomputed live in the browser with `alerta-core` WASM
 * whenever segments change, with ZERO API calls (V40). Fetches base H3 geometries, population and the configured
 * threshold once per service type from `GET /api/analisis/accesibilidad?escenario=Base`.
 */
export function AccesibilidadServicios({ motor, tramos, instante, fuente, servicio, onServicio, onCapa }: Props) {
  const [estado, setEstado] = useState<EstadoServicios | null>(null);
  const [vistaMapa, setVistaMapa] = useState<"oculta" | ModoAccesibilidad>("minutos");
  const [basePorServicio, setBasePorServicio] = useState<Partial<Record<TipoServicio, RespuestaAccesibilidad>>>({});

  useEffect(() => {
    let activo = true;
    fuente.listar()
      .then((r) => { if (activo) setEstado(r); })
      .catch(() => { if (activo) setEstado({ disponible: false, motivo: "No se pudieron consultar los servicios de emergencia." }); });
    return () => { activo = false; };
  }, [fuente]);

  const todosServicios = estado?.disponible ? estado.servicios : null;
  const servicios = useMemo(() => (todosServicios ? todosServicios.filter((s) => s.tipo === servicio) : null), [todosServicios, servicio]);
  const baseApi = basePorServicio[servicio] ?? null;

  // Fetch Base geometries, population and configured threshold ONCE per service type (never on segment edits).
  useEffect(() => {
    if (!todosServicios?.length || basePorServicio[servicio]) return;
    let activo = true;
    getAccesibilidadEquipo("Base", servicio)
      .then((resp) => {
        if (activo) setBasePorServicio((prev) => ({ ...prev, [servicio]: resp }));
      })
      .catch(() => {
        /* If unavailable (e.g. role without analysis access), WASM metrics still compute without H3 polygons. */
      });
    return () => { activo = false; };
  }, [todosServicios, servicio, basePorServicio]);

  const base = useMemo(() => (servicios?.length ? motor.accesibilidad(servicios, [], instante) : null), [motor, servicios, instante]);
  const escenario = useMemo(() => (servicios?.length ? motor.accesibilidad(servicios, tramos, instante) : null), [motor, servicios, tramos, instante]);

  useEffect(() => {
    if (!escenario) return;
    console.info(`[Mesa] Accesibilidad (${servicio}) recalculada en navegador: ${escenario.ms} ms (${escenario.celdas} celdas, ${escenario.sinRuta} sin ruta)`);
  }, [escenario, servicio]);

  const poblacionPorHex = useMemo(() => {
    const mapa = new Map<string, number>();
    if (!baseApi) return mapa;
    for (const f of baseApi.hexagonos.features) {
      if (f.properties.poblacion !== null && Number.isFinite(f.properties.poblacion)) {
        mapa.set(f.properties.idHex, f.properties.poblacion);
      }
    }
    return mapa;
  }, [baseApi]);

  const umbralLive = useMemo(() => {
    if (!escenario || !baseApi) return null;
    return evaluarUmbral(escenario.detalle, poblacionPorHex, baseApi.umbral);
  }, [escenario, baseApi, poblacionPorHex]);

  const hexagonosLive = useMemo(() => {
    if (!escenario || !base || !baseApi) return null;
    return construirHexagonosSimulados(escenario.detalle, base.detalle, baseApi.hexagonos);
  }, [escenario, base, baseApi]);

  const empeoradas = useMemo(() => {
    if (!escenario || !base) return 0;
    const baseMap = new Map(base.detalle.map((c) => [c.idHex, c.minutos]));
    let n = 0;
    for (const c of escenario.detalle) {
      const bm = baseMap.get(c.idHex) ?? null;
      if (bm !== null && (c.minutos === null || c.minutos > bm)) n += 1;
    }
    return n;
  }, [escenario, base]);

  useEffect(() => {
    if (!onCapa) return;
    if (vistaMapa === "oculta" || !hexagonosLive) {
      onCapa({ hexagonos: null, modo: "minutos", servicios: null });
    } else {
      onCapa({ hexagonos: hexagonosLive, modo: vistaMapa, servicios });
    }
  }, [onCapa, vistaMapa, hexagonosLive, servicios]);

  const tabClass = (activo: boolean) =>
    `rounded-md border px-2 py-1 text-xs font-medium ${activo ? "border-[#1f5fd6] bg-[rgba(31,95,214,.1)] text-[#1f5fd6]" : "border-[#d4dbe2] bg-white text-[#132030] hover:bg-[#eef2f6]"}`;

  return (
    <section aria-labelledby="mesa-acc-titulo" className={`${mesa.panel} grid gap-2`}>
      <h2 id="mesa-acc-titulo" className="m-0 text-sm font-semibold">Accesibilidad a servicios de emergencia</h2>
      {!estado && <p role="status" className={`m-0 text-sm ${mesa.muted}`}>Consultando servicios…</p>}
      {estado && !estado.disponible && <p className={`m-0 text-sm ${mesa.muted}`}>{estado.motivo}</p>}
      {todosServicios && (
        <div className="flex flex-wrap gap-1.5" role="group" aria-label="Tipo de servicio">
          {(["Hospital", "Bomberos"] as TipoServicio[]).map((tipo) => (
            <button key={tipo} type="button" aria-pressed={servicio === tipo} className={tabClass(servicio === tipo)} onClick={() => onServicio(tipo)}>
              {tipo === "Hospital" ? "Hospitales" : "Bomberos"}
            </button>
          ))}
        </div>
      )}
      {servicios && servicios.length === 0 && (
        <p className={`m-0 text-sm ${mesa.muted}`}>{`No hay ${servicio === "Hospital" ? "hospitales" : "cuarteles de bomberos"} cargados.`}</p>
      )}
      {servicios && base && escenario && (
        <>
          {baseApi && (
            <div className="flex flex-wrap gap-1.5" role="group" aria-label="Capa de accesibilidad en el mapa">
              <button type="button" aria-pressed={vistaMapa === "minutos"} className={tabClass(vistaMapa === "minutos")} onClick={() => setVistaMapa("minutos")}>Minutos</button>
              <button type="button" aria-pressed={vistaMapa === "diferencia"} className={tabClass(vistaMapa === "diferencia")} onClick={() => setVistaMapa("diferencia")}>Diferencia vs base</button>
              <button type="button" aria-pressed={vistaMapa === "oculta"} className={tabClass(vistaMapa === "oculta")} onClick={() => setVistaMapa("oculta")}>Ocultar capa</button>
            </div>
          )}
          <p className="m-0 text-sm font-medium">
            {`${formatoEntero(escenario.celdas)} hexágonos H3 · sin ruta: base ${formatoEntero(base.sinRuta)}, escenario ${formatoEntero(escenario.sinRuta)}`}
            {empeoradas > 0 ? ` · ${formatoEntero(empeoradas)} empeoran` : ""}
          </p>
          <p className={`m-0 text-xs ${mesa.dim}`}>
            {`Recalculada en tu navegador en ${formatoMs(escenario.ms)} · ${escenario.serviciosEnRed} en red${escenario.serviciosFueraDeRed > 0 ? ` (${escenario.serviciosFueraDeRed} fuera de red)` : ""}`}
          </p>
          {umbralLive && umbralLive.poblacionSobreUmbral !== null && umbralLive.minutos !== null ? (
            <div className="rounded-lg border border-[#d4dbe2] bg-white p-2 text-xs">
              <p className="m-0 font-medium text-[#132030]">
                {`Población a más de ${umbralLive.minutos} min: ${formatoEntero(Math.round(umbralLive.poblacionSobreUmbral))} · sin ruta: ${formatoEntero(Math.round(umbralLive.poblacionSinRuta ?? 0))}`}
              </p>
              {umbralLive.justificacion && <p className={`m-0 mt-0.5 ${mesa.dim}`}>{`Umbral: ${umbralLive.justificacion}`}</p>}
            </div>
          ) : umbralLive ? (
            <p className={`m-0 text-xs ${mesa.muted}`}>{umbralLive.nota}</p>
          ) : null}
          <div className={`grid gap-0.5 border-t border-[#d4dbe2] pt-1.5 text-[11px] ${mesa.dim}`}>
            <p className="m-0">
              {`Servicios: ${[...new Set(servicios.map((s) => (s.fecha ? `${s.fuente} (${formatoFechaHora(s.fecha)})` : s.fuente)))].join("; ")}`}
            </p>
            {baseApi?.fuentes.poblacion && (
              <p className="m-0">{`Población: ${baseApi.fuentes.poblacion.fuente} (${baseApi.fuentes.poblacion.fecha})`}</p>
            )}
            {baseApi?.fuentes.red && (
              <p className="m-0">{`Red vial: ${baseApi.fuentes.red.fuente}${baseApi.fuentes.red.fecha ? ` (${formatoFechaHora(baseApi.fuentes.red.fecha)})` : ""}`}</p>
            )}
          </div>
        </>
      )}
    </section>
  );
}
