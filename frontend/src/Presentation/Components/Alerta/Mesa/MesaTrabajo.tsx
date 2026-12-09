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
import { COLOR_RUTA, dibujarSeleccionTramo, dibujarTramosEscenario } from "@/Infrastructure/Maps/escenarioLayers";
import { useBaseMap } from "@/Presentation/Hooks/useBaseMap";
import type { RestriccionesMesa } from "@/Presentation/Hooks/useMesaEscenarios";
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
const FACTOR_INVALIDO = "El factor tiene que ser un número de 1 o más (por ejemplo 2 o 1,5).";

interface Props {
  motor: MotorEscenarios;
  meta: GrafoVigente;
  desdeCache: boolean;
  restricciones: RestriccionesMesa;
  instante: Date;
  fuenteServicios: FuenteServicios;
}

/**
 * Working area of the Mesa de escenarios (PT-64, design 02): map with tools, scenario segments, the route recomputed
 * live by alerta-core in the browser (no API call, V40), accessibility and the local export.
 */
export function MesaTrabajo({ motor, meta, desdeCache, restricciones, instante, fuenteServicios }: Props) {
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
  const { map, error: mapError, styleVersion } = useBaseMap(containerRef, { center: [SANTA_CRUZ_CENTER.lon, SANTA_CRUZ_CENTER.lat], zoom: 13, onClick: alTocar });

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

  return (
    <div className="grid min-h-0 grid-cols-1 lg:grid-cols-[220px_1fr_380px]">
      <aside aria-label="Herramientas" className="grid content-start gap-2 border-r border-[#d4dbe2] p-3">
        <p className={mesa.label}>Herramientas</p>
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
        <form className="grid gap-1 border-t border-[#d4dbe2] pt-2" onSubmit={(e: FormEvent<HTMLFormElement>) => { e.preventDefault(); porId("Bloqueo"); }}>
          <label className="text-sm" htmlFor="mesa-id-tramo">ID del tramo</label>
          <input id="mesa-id-tramo" inputMode="numeric" className={mesa.control} value={idTexto} onChange={(e) => setIdTexto(e.target.value)} />
          <div className="flex gap-2">
            <button type="submit" className={mesa.secondary}>Cortar por ID</button>
            <button type="button" className={mesa.secondary} onClick={() => porId("Penalizacion")}>Penalizar por ID</button>
          </div>
        </form>
        {(origen || destino) && <button type="button" className={mesa.secondary} onClick={() => { setOrigen(null); setDestino(null); setHerramienta("origen"); }}>Borrar origen y destino</button>}
      </aside>

      <div className="relative min-h-[420px]">
        <div ref={containerRef} className="absolute inset-0" aria-label="Mapa del escenario" />
        {mapError && <p className="absolute left-3 top-3 m-0 rounded-lg bg-white px-3 py-2 text-sm text-[#c8322b] shadow">{mapError}</p>}
      </div>

      <div className="grid content-start gap-3 overflow-y-auto border-l border-[#d4dbe2] p-3 lg:h-[calc(100dvh-65px)]">
        <p role="status" aria-label="Aviso de la Mesa" aria-live="polite" className={`m-0 text-sm ${mesa.muted} empty:hidden`}>{aviso}</p>
        {error && <p role="alert" className={mesa.error}>{error}</p>}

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
          {ruta?.estado === "SinRuta" && <p className="m-0 text-sm font-medium text-[#c8322b]">No hay ruta con este escenario: los cortes dejan el destino sin acceso.</p>}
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
          {mensajeGuardado && <p role="status" className="m-0 text-xs font-medium text-[#166534]">{mensajeGuardado}</p>}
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
      </div>
    </div>
  );
}
