import { useCallback, useEffect, useMemo, useRef, useState, type FormEvent } from "react";
import { guardarEscenario, type RespuestaAccesibilidad } from "@/Application/Services/alertaAnalisis";
import { alternarTramo, exportarEscenario, factorAPermil, tramosDesdeVigentes, type Punto, type TipoTramo } from "@/Application/Services/escenarios";
import type { GrafoVigente } from "@/Application/Services/alertaGrafo";
import type { FuenteServicios, TipoServicio } from "@/Application/Services/serviciosEmergencia";
import { saveFile } from "@/Application/Services/exports";
import type { MotorEscenarios } from "@/Infrastructure/Engine/motorEscenarios";
import { SANTA_CRUZ_CENTER } from "@/Infrastructure/Maps/photon";
import { dibujarRuta } from "@/Infrastructure/Maps/alertaLayers";
import { dibujarAccesibilidadHexagonos, dibujarServiciosEmergencia } from "@/Infrastructure/Maps/analisisLayers";
import { COLOR_BLOQUEO, COLOR_PENALIZACION, COLOR_RUTA, dibujarSeleccionTramo, dibujarTramosEscenario } from "@/Infrastructure/Maps/escenarioLayers";
import { LIMITES_BOLIVIA, ZOOM_MINIMO_BOLIVIA } from "@/Infrastructure/Maps/mapServer";
import { useBaseMap } from "@/Presentation/Hooks/useBaseMap";
import { estiloMapaDe, type TemaAlerta } from "@/Presentation/Components/Alerta/temaAlerta";
import type { RestriccionesMesa } from "@/Presentation/Hooks/useMesaEscenarios";
import { ControlesMapaAlerta } from "@/Presentation/Components/Alerta/ControlesMapaAlerta";
import { AccesibilidadServicios, type CapaAccesibilidadMesa } from "./AccesibilidadServicios";
import { EscenariosGuardados } from "./EscenariosGuardados";
import { TramosEscenario } from "./TramosEscenario";
import { formatoEntero, formatoFechaHora, formatoMs, formatoRuta } from "./mesaFormato";
import { mesa } from "./mesaStyles";

type Herramienta = "origen" | "destino" | "cortar" | "penalizar";
const herramientas: Array<{ id: Herramienta; nombre: string; ayuda: string }> = [
  { id: "origen", nombre: "Elegir origen", ayuda: "Tocá el mapa donde empieza la ruta." },
  { id: "destino", nombre: "Elegir destino", ayuda: "Tocá el mapa donde termina la ruta." },
  { id: "cortar", nombre: "Cortar tramo", ayuda: "Tocá una calle para bloquearla en el escenario; otro toque la vuelve a abrir." },
  { id: "penalizar", nombre: "Penalizar tramo", ayuda: "Tocá una calle para hacerla más lenta con el factor elegido; otro toque la quita." },
];
/** Camera padding so the map centres in the area the floating panels leave visible (tools left, results right). */
const PADDING_ESCRITORIO = { left: 272, right: 432, top: 84, bottom: 16 };
const ESCRITORIO = "(min-width: 1024px)";
/** Zoom of the Mesa when it opens and when you go back to Santa Cruz. */
const ZOOM_MESA = 13;
const FACTOR_INVALIDO = "El factor tiene que ser un número de 1 o más (por ejemplo 2 o 1,5).";

interface Props {
  motor: MotorEscenarios;
  meta: GrafoVigente;
  desdeCache: boolean;
  restricciones: RestriccionesMesa;
  instante: Date;
  fuenteServicios: FuenteServicios;
  /** Interface theme: picks the map server style (bright or dark). */
  tema: TemaAlerta;
}

/**
 * Working area of the Mesa de escenarios (PT-64, design 02): map with tools, scenario segments, the route recomputed
 * live by alerta-core in the browser (no API call, V40), accessibility and the local export.
 */
export function MesaTrabajo({ motor, meta, desdeCache, restricciones, instante, fuenteServicios, tema }: Props) {
  const vigentes = useMemo(() => (restricciones.estado === "ok" ? tramosDesdeVigentes(restricciones.datos.restricciones) : []), [restricciones]);
  const [tramos, setTramos] = useState(vigentes);
  const [herramienta, setHerramienta] = useState<Herramienta>("origen");
  const [origen, setOrigen] = useState<Punto | null>(null);
  const [destino, setDestino] = useState<Punto | null>(null);
  const [factorTexto, setFactorTexto] = useState("2");
  const [seleccion, setSeleccion] = useState<number | null>(null);
  const [aviso, setAviso] = useState("");
  const [error, setError] = useState("");
  const [idTexto, setIdTexto] = useState("");
  const [nombre, setNombre] = useState("");
  const [servicio, setServicio] = useState<TipoServicio>("Hospital");
  const [capaAcc, setCapaAcc] = useState<CapaAccesibilidadMesa>({ hexagonos: null, modo: "minutos", servicios: null });
  const [escenarioVisto, setEscenarioVisto] = useState<RespuestaAccesibilidad | null>(null);
  const [guardando, setGuardando] = useState(false);
  const [mensajeGuardado, setMensajeGuardado] = useState("");
  const [errorGuardar, setErrorGuardar] = useState("");
  const [versionGuardados, setVersionGuardados] = useState(0);
  const [movil, setMovil] = useState<"herramientas" | "resultados">("herramientas");

  const actualizarCapa = useCallback((capa: CapaAccesibilidadMesa) => setCapaAcc(capa), []);

  const ruta = useMemo(() => (origen && destino ? motor.ruta(origen, destino, tramos, instante) : null), [motor, origen, destino, tramos, instante]);
  const dibujables = useMemo(() => tramos.flatMap((t) => {
    const geometria = motor.geometriaTramo(t.idTramo);
    return geometria ? [{ idTramo: t.idTramo, tipo: t.tipo, origen: t.origen, geometria }] : [];
  }), [motor, tramos]);
  const desconocidos = tramos.filter((t) => !dibujables.some((d) => d.idTramo === t.idTramo)).map((t) => t.idTramo);

  const alternar = (idTramo: number, tipo: TipoTramo) => {
    const factor = tipo === "Penalizacion" ? factorAPermil(factorTexto) : null;
    if (tipo === "Penalizacion" && factor === null) {
      setError(FACTOR_INVALIDO);
      return false;
    }
    setSeleccion(idTramo);
    const quita = tramos.some((t) => t.idTramo === idTramo && t.tipo === tipo);
    setTramos((actuales) => alternarTramo(actuales, idTramo, tipo, factor));
    setAviso(quita ? `Tramo ${idTramo} fuera del escenario.` : `Tramo ${idTramo} agregado al escenario.`);
    return true;
  };

  const alTocar = (punto: Punto) => {
    setError("");
    if (herramienta === "origen") {
      setOrigen(punto);
      if (!destino) setHerramienta("destino");
      return;
    }
    if (herramienta === "destino") {
      setDestino(punto);
      return;
    }
    const tipo: TipoTramo = herramienta === "cortar" ? "Bloqueo" : "Penalizacion";
    if (tipo === "Penalizacion" && factorAPermil(factorTexto) === null) {
      setError(FACTOR_INVALIDO);
      return;
    }
    const ajuste = motor.ajustar(punto);
    if (!ajuste) {
      setSeleccion(null);
      setAviso("No hay una calle a menos de 50 m de ese punto.");
      return;
    }
    alternar(ajuste.idTramo, tipo);
  };

  const containerRef = useRef<HTMLDivElement>(null);
  const { map, lib, error: mapError, styleVersion } = useBaseMap(containerRef, {
    center: [SANTA_CRUZ_CENTER.lon, SANTA_CRUZ_CENTER.lat],
    zoom: ZOOM_MESA,
    theme: estiloMapaDe(tema),
    maxBounds: LIMITES_BOLIVIA,
    minZoom: ZOOM_MINIMO_BOLIVIA,
    onClick: alTocar,
  });

  // Desktop: panels at both sides; below lg: a bottom sheet of 55dvh (plus its 8 px margin).
  useEffect(() => {
    if (!map) return;
    const consulta = typeof window.matchMedia === "function" ? window.matchMedia(ESCRITORIO) : null;
    const aplicar = () => {
      const escritorio = consulta ? consulta.matches : true;
      map.setPadding?.(escritorio ? PADDING_ESCRITORIO : { top: 76, bottom: Math.round(window.innerHeight * 0.55) + 8, left: 0, right: 0 });
    };
    aplicar();
    consulta?.addEventListener?.("change", aplicar);
    return () => consulta?.removeEventListener?.("change", aplicar);
  }, [map]);

  useEffect(() => {
    if (!map) return;
    const hex = escenarioVisto ? escenarioVisto.hexagonos : capaAcc.hexagonos;
    const modo = escenarioVisto ? "minutos" : capaAcc.modo;
    dibujarAccesibilidadHexagonos(map, hex, modo);
    dibujarServiciosEmergencia(map, capaAcc.servicios);
    dibujarTramosEscenario(map, dibujables);
    dibujarSeleccionTramo(map, seleccion === null ? null : motor.geometriaTramo(seleccion));
    const puntos = [
      ...(origen ? [{ ...origen, rol: "origen" as const }] : []),
      ...(destino ? [{ ...destino, rol: "destino" as const }] : []),
    ];
    dibujarRuta(map, ruta?.estado === "ok" ? ruta.geometria : null, puntos, COLOR_RUTA);
  }, [map, escenarioVisto, capaAcc, dibujables, seleccion, motor, ruta, origen, destino, styleVersion]);

  const porId = (tipo: TipoTramo) => {
    setError("");
    const id = Number(idTexto.trim());
    if (!idTexto.trim() || !Number.isSafeInteger(id)) {
      setError("Escribí el ID del tramo (un número entero).");
      return;
    }
    if (!motor.geometriaTramo(id)) {
      setError(`El tramo ${id} no está en el grafo vigente.`);
      return;
    }
    if (alternar(id, tipo)) setIdTexto("");
  };

  const guardar = async () => {
    setGuardando(true);
    setErrorGuardar("");
    setMensajeGuardado("");
    try {
      const resp = await guardarEscenario({
        nombre: nombre.trim() || null,
        instante: instante.toISOString(),
        tramos: tramos.map((t) => ({
          idTramo: t.idTramo,
          tipo: t.tipo,
          factor: t.tipo === "Penalizacion" ? (t.factor ?? 1000) : null,
          desde: t.desde,
          hasta: t.hasta,
        })),
      });
      setMensajeGuardado(`Escenario guardado (#${resp.escenario.id} · calculado en ${formatoMs(resp.calculo.ms)}).`);
      setVersionGuardados((v) => v + 1);
    } catch (err) {
      setErrorGuardar(err instanceof Error && err.message ? err.message : "No pudimos guardar el escenario.");
    } finally {
      setGuardando(false);
    }
  };

  const exportar = () => {
    const doc = exportarEscenario({
      nombre,
      generadoEn: new Date(),
      grafo: { idArchivoGrafo: meta.idArchivoGrafo, sha256: meta.sha256, fechaInstantaneaOsm: meta.fechaInstantaneaOsm },
      tramos,
      origen,
      destino,
      ruta,
    });
    const sello = doc.generadoEn.slice(0, 16).replace(/[-:T]/g, "");
    saveFile({ blob: new Blob([JSON.stringify(doc, null, 2)], { type: "application/json" }), fileName: `escenario-${sello}.json` });
  };

  const otraVersion = restricciones.estado === "ok" && restricciones.datos.sha256.toLowerCase() !== meta.sha256.toLowerCase();
  const ayuda = herramientas.find((h) => h.id === herramienta)!.ayuda;
  const fechaOsm = meta.fechaInstantaneaOsm ?? motor.info.fechaOsm;

  const hojaMovil = "inset-x-2 bottom-2 h-[55dvh]";
  const segmento = "h-8 rounded-full px-3 text-xs font-medium text-[var(--a-tenue)] aria-pressed:bg-[var(--a-acento)] aria-pressed:text-[var(--a-tinta-acento)]";

  return (
    <>
      {/* Below lg the attribution keeps clear of the two-column map controls at the right (no overlap on phones). */}
      <div ref={containerRef} className="absolute inset-0 max-lg:[&_.maplibregl-ctrl-bottom-right]:right-[108px]" role="region" aria-label="Mapa del escenario" />

      <div role="group" aria-label="Vista de la Mesa" className={`${mesa.glass} absolute bottom-[calc(55dvh+0.75rem)] left-2 z-20 flex gap-1 p-1 lg:hidden`}>
        <button type="button" aria-pressed={movil === "herramientas"} className={segmento} onClick={() => setMovil("herramientas")}>Herramientas</button>
        <button type="button" aria-pressed={movil === "resultados"} className={segmento} onClick={() => setMovil("resultados")}>Resultados</button>
      </div>

      <aside
        aria-label="Herramientas"
        className={`${mesa.glass} absolute ${hojaMovil} z-10 ${movil === "herramientas" ? "grid" : "hidden"} content-start gap-2 overflow-y-auto p-3 lg:inset-x-auto lg:bottom-auto lg:left-4 lg:top-[84px] lg:grid lg:h-auto lg:max-h-[calc(100%-100px)] lg:w-[240px]`}
      >
        <p className={`${mesa.label} m-0`}>Herramientas</p>
        {herramientas.map((h) => (
          <button key={h.id} type="button" aria-pressed={herramienta === h.id} className={`${mesa.tool} ${herramienta === h.id ? mesa.toolOn : mesa.toolOff}`} onClick={() => { setHerramienta(h.id); setError(""); }}>
            {h.nombre}
          </button>
        ))}
        <p className={`m-0 text-xs ${mesa.muted}`}>{ayuda}</p>
        <label className="grid gap-1 text-sm" htmlFor="mesa-factor">
          Factor de penalización (×)
          <input id="mesa-factor" inputMode="decimal" className={mesa.control} value={factorTexto} onChange={(e) => setFactorTexto(e.target.value)} />
        </label>
        <p className={`m-0 text-xs ${mesa.dim}`}>Vos elegís el factor del escenario: 2 = el tramo tarda el doble.</p>
        <form className="grid gap-1 border-t border-[var(--a-borde)] pt-2" onSubmit={(e: FormEvent<HTMLFormElement>) => { e.preventDefault(); porId("Bloqueo"); }}>
          <label className="text-sm" htmlFor="mesa-id-tramo">ID del tramo</label>
          <input id="mesa-id-tramo" inputMode="numeric" className={mesa.control} value={idTexto} onChange={(e) => setIdTexto(e.target.value)} />
          <div className="flex flex-wrap gap-2">
            <button type="submit" className={mesa.secondary}>Cortar por ID</button>
            <button type="button" className={mesa.secondary} onClick={() => porId("Penalizacion")}>Penalizar por ID</button>
          </div>
        </form>
        {error && <p role="alert" className={mesa.error}>{error}</p>}
        {(origen || destino) && <button type="button" className={mesa.secondary} onClick={() => { setOrigen(null); setDestino(null); setHerramienta("origen"); }}>Borrar origen y destino</button>}
      </aside>

      <aside
        aria-label="Resultados del escenario"
        className={`${mesa.glass} absolute ${hojaMovil} z-10 ${movil === "resultados" ? "grid" : "hidden"} content-start gap-3 overflow-y-auto p-3 lg:inset-x-auto lg:bottom-4 lg:left-auto lg:right-4 lg:top-[84px] lg:grid lg:h-auto lg:w-[400px]`}
      >
        <section aria-label="Red vial" className={`${mesa.panel} grid gap-1`}>
          <h2 className="m-0 text-sm font-semibold">Red vial cargada</h2>
          <p className="m-0 text-sm">{`${formatoEntero(motor.info.nodos)} nodos · ${formatoEntero(motor.info.aristas)} aristas`}</p>
          {fechaOsm && <p className={`m-0 text-xs ${mesa.dim}`}>{`Instantánea OSM: ${formatoFechaHora(fechaOsm)}`}</p>}
          <p className={`m-0 text-xs ${mesa.dim}`}>{`${desdeCache ? "Copia local verificada" : "Descargada y verificada"} (SHA-256 ${meta.sha256.slice(0, 12)}…)`}</p>
          {restricciones.estado === "ok" && <p className={`m-0 text-xs ${mesa.dim}`}>{`${restricciones.datos.restricciones.length === 1 ? "1 restricción vigente" : `${restricciones.datos.restricciones.length} restricciones vigentes`} al ${formatoFechaHora(instante.toISOString())}`}</p>}
          {restricciones.estado === "error" && <p className={mesa.warn}>{`No se pudieron cargar las restricciones vigentes: el escenario arranca con la red libre. (${restricciones.mensaje})`}</p>}
          {otraVersion && <p className={mesa.warn}>Las restricciones vigentes son de otra versión del grafo. Recargá la página para usar la misma versión.</p>}
        </section>

        <section aria-labelledby="mesa-ruta-titulo" className={`${mesa.panel} grid gap-1`}>
          <h2 id="mesa-ruta-titulo" className="m-0 text-sm font-semibold">Ruta del escenario</h2>
          {!ruta && <p className={`m-0 text-sm ${mesa.muted}`}>Elegí un origen y un destino en el mapa.</p>}
          {ruta?.estado === "ok" && (
            <>
              <p className="m-0 text-base font-semibold">{formatoRuta(ruta)}</p>
              <p className={`m-0 text-xs ${mesa.dim}`}>{ruta.tramos.length === 1 ? "Pasa por 1 tramo" : `Pasa por ${ruta.tramos.length} tramos`}</p>
            </>
          )}
          {ruta?.estado === "SinRuta" && <p className="m-0 text-sm font-medium text-[var(--a-tinta-peligro)]">No hay ruta con este escenario: los cortes dejan el destino sin acceso.</p>}
          {(ruta?.estado === "OrigenFueraDeRed" || ruta?.estado === "DestinoFueraDeRed") && (
            <p className="m-0 text-sm">
              {`${ruta.estado === "OrigenFueraDeRed" ? "El origen" : "El destino"} está a más de 250 m de una calle de la red`}
              {ruta.distanciaM !== null ? ` (la más cercana está a ${formatoEntero(Math.round(ruta.distanciaM))} m).` : "."}
            </p>
          )}
          {ruta && <p className={`m-0 text-xs ${mesa.dim}`}>{`Recalculada en tu navegador en ${formatoMs(ruta.ms)}`}</p>}
        </section>

        <TramosEscenario
          tramos={tramos}
          instante={instante}
          desconocidos={desconocidos}
          onQuitar={(id) => { setTramos((actuales) => actuales.filter((t) => t.idTramo !== id)); setAviso(`Tramo ${id} fuera del escenario.`); }}
          onRestablecer={() => { setTramos((actuales) => [...vigentes, ...actuales.filter((t) => t.origen === "manual" && !vigentes.some((v) => v.idTramo === t.idTramo))]); setAviso("Restricciones vigentes restablecidas."); }}
        />

        <AccesibilidadServicios
          motor={motor}
          tramos={tramos}
          instante={instante}
          fuente={fuenteServicios}
          servicio={servicio}
          onServicio={(tipo) => { setServicio(tipo); setEscenarioVisto(null); }}
          onCapa={actualizarCapa}
        />

        <section aria-labelledby="mesa-guardar-titulo" className={`${mesa.panel} grid gap-2`}>
          <h2 id="mesa-guardar-titulo" className="m-0 text-sm font-semibold">Guardar escenario</h2>
          <label className="grid gap-1 text-sm" htmlFor="mesa-nombre">
            Nombre del escenario
            <input id="mesa-nombre" className={mesa.control} value={nombre} onChange={(e) => setNombre(e.target.value)} maxLength={120} />
          </label>
          {mensajeGuardado && <p role="status" className={mesa.ok}>{mensajeGuardado}</p>}
          {errorGuardar && <p role="alert" className={mesa.error}>{errorGuardar}</p>}
          <div className="flex flex-wrap gap-2">
            <button type="button" className={mesa.primary} disabled={guardando} onClick={() => void guardar()}>
              {guardando ? "Guardando…" : "Guardar escenario"}
            </button>
            <button type="button" className={mesa.secondary} onClick={exportar}>Exportar JSON</button>
          </div>
        </section>

        <EscenariosGuardados
          version={versionGuardados}
          servicio={servicio}
          activoId={escenarioVisto?.idEscenario ?? null}
          onVer={setEscenarioVisto}
        />
      </aside>

      <ul aria-label="Leyenda del mapa" className={`${mesa.glass} absolute bottom-4 left-[272px] z-10 m-0 hidden list-none flex-wrap gap-x-4 gap-y-1 px-3 py-2 text-xs lg:flex`}>
        <li className="flex items-center gap-2"><span aria-hidden="true" className="h-1 w-4 rounded" style={{ background: COLOR_BLOQUEO }} />Tramo cortado</li>
        <li className="flex items-center gap-2"><span aria-hidden="true" className="h-0 w-4 border-t-4 border-dashed" style={{ borderColor: COLOR_PENALIZACION }} />Tramo penalizado</li>
        <li className="flex items-center gap-2"><span aria-hidden="true" className="h-1 w-4 rounded" style={{ background: COLOR_RUTA }} />Ruta calculada</li>
      </ul>

      <ControlesMapaAlerta map={map} lib={lib} zoomInicio={ZOOM_MESA} onAviso={setAviso} className="absolute bottom-[calc(55dvh+1rem)] right-2 z-10 lg:bottom-12 lg:right-[432px]" />

      {mapError && (
        <p role="alert" className={`${mesa.glass} absolute inset-x-2 top-[136px] z-10 m-0 mx-auto w-max max-w-[calc(100%-1rem)] p-3 text-sm text-[var(--a-tinta-peligro)] lg:left-[272px] lg:right-[432px] lg:top-[84px]`}>{mapError}</p>
      )}

      <p
        role="status"
        aria-label="Aviso de la Mesa"
        aria-live="polite"
        className={`${mesa.glass} absolute bottom-[calc(55dvh+3rem)] left-1/2 z-20 m-0 w-max max-w-[calc(100%-1rem)] -translate-x-1/2 px-4 py-2.5 text-sm text-[var(--a-acento)] empty:hidden lg:bottom-16 lg:left-[calc(50%-80px)] lg:max-w-[min(520px,calc(100%-720px))]`}
      >
        {aviso}
      </p>
    </>
  );
}
