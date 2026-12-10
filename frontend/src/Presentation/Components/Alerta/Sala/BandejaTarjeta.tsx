import { useEffect, useRef, useState, type MutableRefObject } from "react";
import {
  fusionar, obtenerDetalle, obtenerFoto, rechazar, textoLugar, validar,
  type DetalleIncidente, type IncidenteEquipo, type PropiedadesTramo, type SolicitudValidacion, type TipoRestriccion, type TramoBuscado, type TramosGeoJson,
} from "@/Application/Services/alertaEquipo";
import type { CatalogoIncidentes } from "@/Application/Services/alertaPublic";
import type { EstadoMotorSala } from "@/Presentation/Hooks/useMotorSala";
import { BandejaTramos } from "./BandejaTramos";
import { bandeja } from "./Bandeja/bandejaEstilos";
import {
  MOTIVOS_RECHAZO, ORIGEN_TEXTO, VIGENCIAS, distanciaM, hace, lineasDe, longitudM, momentoLaPaz, textoRestriccion,
  type OpcionTramo, type ToqueMapa,
} from "./Bandeja/bandejaFormato";
import { useAtajosBandeja } from "./Bandeja/useAtajosBandeja";
import type { EnvioDemorado } from "@/Presentation/Hooks/useEnvioDemorado";

interface BandejaTarjetaProps {
  incidente: IncidenteEquipo;
  catalogo: CatalogoIncidentes | null;
  /** Bumps when the hub says this incident changed: the detail is read again, the choices on the card stay. */
  cambio: number;
  /** Realtime connection up: without it nothing is validated (plan phase 1 item 9). */
  conectado: boolean;
  enVivo: boolean;
  ahora: Date;
  /** Keyboard shortcuts on (the card is visible on the «Pendientes» tab and no other detail is open). */
  atajos: boolean;
  onHecho: (mensaje: string) => void;
  onAviso: (mensaje: string) => void;
  onAnterior?: () => void;
  onSiguiente: () => void;
  /** Geometry of the checked segments to draw on the map; null when the card closes. */
  onTramos: (tramos: TramosGeoJson | null) => void;
  eligiendo?: boolean;
  onEligiendo?: (eligiendo: boolean) => void;
  motor?: EstadoMotorSala;
  avisoMapa: string;
  toqueMapa: ToqueMapa | null;
  /** Graph version of the area hit layer (`idInstantanea:idArchivoGrafo`): changing it clears map picks. */
  versionArea?: string | null;
  /** Optional ref filled with the active card's validate handler for the ⌘K «Validar reporte actual» action (P12). */
  validarRef?: MutableRefObject<(() => void) | null>;
  /** Number of duplicate reports linked to this report in the queue (P12 «×N» badge). */
  duplicados?: number;
  /**
   * Delayed send (D2, T58): Validar, Rechazar and Fusionar go to the Sala, which sends them after the 8 s «Deshacer» notice.
   * Without it the card sends at once.
   */
  onProgramar?: (envio: EnvioDemorado) => void;
  /** A delayed send of this report failed after the delay: the inline error with «Reintentar». */
  errorEnvio?: ErrorEnvioTarjeta | null;
}

export interface ErrorEnvioTarjeta { accion: "validar" | "rechazar" | "fusionar"; mensaje: string; reintentar: () => void }

type Vigencia = number | "resolver" | null;
type Accion = "validar" | "rechazar" | "fusionar";
const VERBO: Record<Accion, string> = { validar: "validar", rechazar: "rechazar", fusionar: "fusionar" };
const esRestriccion = (valor: string | null | undefined): valor is TipoRestriccion => valor === "Bloqueo" || valor === "Penalizacion";

/** Suggested segments of the detail with their metadata (T62/T64c), length and distance to the report. */
function sugeridos(detalle: DetalleIncidente): OpcionTramo[] {
  const { incidente, tramosSugeridos, tramosSugeridosGeometria } = detalle;
  return tramosSugeridos.map((idTramo) => {
    const rasgos = tramosSugeridosGeometria.features.filter((f) => Number(f.properties?.idTramo ?? f.id) === idTramo);
    const props = rasgos[0]?.properties as PropiedadesTramo | undefined;
    const lineas = rasgos.flatMap((f) => lineasDe(f.geometry));
    const largoApi = typeof props?.longitudM === "number" && Number.isFinite(props.longitudM) ? props.longitudM : null;
    const indiceApi = typeof props?.indiceSusceptibilidad === "number" && Number.isFinite(props.indiceSusceptibilidad) ? props.indiceSusceptibilidad : null;
    return {
      idTramo, origen: "sugerido",
      nombre: typeof props?.nombre === "string" && props.nombre.trim() ? props.nombre.trim() : null,
      barrio: typeof props?.barrio === "string" && props.barrio.trim() ? props.barrio.trim() : null,
      lineas,
      longitudM: largoApi ?? (lineas.length ? longitudM(lineas) : null),
      distanciaM: lineas.length ? distanciaM(incidente, lineas) : null,
      indice: indiceApi,
      nivel: typeof props?.nivelSusceptibilidad === "string" && props.nivelSusceptibilidad ? props.nivelSusceptibilidad : null,
    };
  });
}

/**
 * Active report card of the «Pendientes» tab (design 01 `.card`): code, type, age, place, citizen note, photo, origin,
 * duplicate warning with «Fusionar F», «Tramos afectados», restriction (Bloqueo B / Penalización P, C1), duration (1–4)
 * and Validar V / Rechazar R (three reasons) / Siguiente J. Only real fields: what the API does not know says «a verificar».
 */
export function BandejaTarjeta(props: BandejaTarjetaProps) {
  const { incidente, catalogo, cambio, conectado, enVivo, ahora, atajos, onHecho, onAviso, onAnterior, onSiguiente, onTramos, avisoMapa, toqueMapa, versionArea, validarRef, duplicados = 0, onProgramar, errorEnvio } = props;
  const [detalle, setDetalle] = useState<DetalleIncidente | null>(null);
  const [errorCarga, setErrorCarga] = useState("");
  const [foto, setFoto] = useState<{ url: string; fuente: string; etiqueta: string } | { error: string } | null>(null);
  const [opciones, setOpciones] = useState<OpcionTramo[]>([]);
  const [marcados, setMarcados] = useState<number[]>([]);
  const [tipo, setTipo] = useState<TipoRestriccion | null>(null);
  /** Type corrected by the reviewer (D31); the API then recomputes the segments for the new type. */
  const [idTipo, setIdTipo] = useState(incidente.idTipo);
  const [corrigiendo, setCorrigiendo] = useState(false);
  const [vigencia, setVigencia] = useState<Vigencia>(null);
  const [motivos, setMotivos] = useState(false);
  const [faltanTramos, setFaltanTramos] = useState(false);
  const [sinConexion, setSinConexion] = useState(false);
  const [enCurso, setEnCurso] = useState<Accion | null>(null);
  const [errorAccion, setErrorAccion] = useState<{ accion: Accion; mensaje: string; reintentar: () => void } | null>(null);
  const campoTramo = useRef<HTMLInputElement>(null);
  const primerMotivo = useRef<HTMLButtonElement>(null);
  const iniciado = useRef(false);
  const montado = useRef(true);
  useEffect(() => () => { montado.current = false; }, []);

  useEffect(() => {
    let activo = true;
    obtenerDetalle(incidente.id)
      .then((result) => { if (activo) { setDetalle(result); setErrorCarga(""); } })
      .catch((cause) => { if (activo) setErrorCarga(cause instanceof Error && cause.message ? cause.message : "No pudimos cargar el reporte."); });
    return () => { activo = false; };
  }, [incidente.id, cambio]);

  // The choices start from the first detail read; later reloads (hub) do not undo what the person marked.
  useEffect(() => {
    if (!detalle || iniciado.current) return;
    iniciado.current = true;
    const iniciales = sugeridos(detalle);
    setOpciones(iniciales);
    let cercano: { id: number; distancia: number } | undefined;
    for (const { idTramo, distanciaM } of iniciales) {
      if (distanciaM === null || !Number.isFinite(distanciaM)) continue;
      if (!cercano || distanciaM < cercano.distancia || (distanciaM === cercano.distancia && idTramo < cercano.id)) {
        cercano = { id: idTramo, distancia: distanciaM };
      }
    }
    setMarcados(cercano ? [cercano.id] : []);
    const sugerido = detalle.tipoRestriccionSugerido ?? detalle.incidente.restriccionRuteo;
    setTipo(esRestriccion(sugerido) ? sugerido : null);
  }, [detalle]);

  const fotoUrl = detalle?.incidente.fotoUrl ?? null;
  useEffect(() => {
    setFoto(null);
    if (!fotoUrl) return;
    let activo = true;
    let objectUrl: string | null = null;
    obtenerFoto(fotoUrl)
      .then((blob) => {
        if (!activo) return;
        objectUrl = URL.createObjectURL(blob);
        // IncidenteFotoStore only saves sanitized uploads. EvidenceImage keeps JPEG orientation, when present.
        let etiqueta = "Foto adjunta";
        if (fotoUrl === `/api/incidentes/${incidente.id}/foto`) {
          if (blob.type === "image/png" || blob.type === "image/webp") etiqueta += " · EXIF eliminado";
          else if (blob.type === "image/jpeg") etiqueta += " · EXIF eliminado salvo la orientación";
        }
        setFoto({ url: objectUrl, fuente: fotoUrl, etiqueta });
      })
      .catch((cause) => { if (activo) setFoto({ error: cause instanceof Error ? cause.message : "No pudimos cargar la foto." }); });
    return () => {
      activo = false;
      if (objectUrl) URL.revokeObjectURL(objectUrl);
    };
  }, [fotoUrl, incidente.id]);

  // Segments of the active card on the map: picked = solid (`marcado: true`), unpicked suggestions = dashed.
  const tramosRef = useRef(onTramos);
  tramosRef.current = onTramos;
  useEffect(() => {
    if (!detalle) return;
    // A corrected type makes the API recompute the segments: the marked ones are not sent, so they are not drawn.
    const features = opciones
      .filter(() => idTipo === incidente.idTipo)
      .flatMap((o) => {
        const marcado = marcados.includes(o.idTramo);
        return o.lineas.map((coordinates): GeoJSON.Feature<GeoJSON.LineString, PropiedadesTramo & { marcado: boolean; origen: OpcionTramo["origen"] }> => ({
          type: "Feature",
          id: o.idTramo,
          geometry: { type: "LineString", coordinates },
          properties: {
            idTramo: o.idTramo,
            marcado,
            origen: o.origen,
            nombre: o.nombre,
            barrio: o.barrio ?? null,
            longitudM: o.longitudM,
            indiceSusceptibilidad: o.indice,
            nivelSusceptibilidad: (o.nivel as PropiedadesTramo["nivelSusceptibilidad"]) ?? null,
          },
        }));
      });
    tramosRef.current({ type: "FeatureCollection", features });
  }, [detalle, opciones, marcados, idTipo, incidente.idTipo]);
  useEffect(() => () => tramosRef.current(null), []);

  const alternar = (idTramo: number) => {
    setFaltanTramos(false);
    setMarcados((previos) => (previos.includes(idTramo) ? previos.filter((t) => t !== idTramo) : [...previos, idTramo]));
  };

  // A click on any street of the map (hit layer, phase 12) adds the segment or toggles it.
  const ultimoToque = useRef(toqueMapa?.n ?? 0);
  useEffect(() => {
    if (!toqueMapa || toqueMapa.n === ultimoToque.current) return;
    ultimoToque.current = toqueMapa.n;
    const { idTramo, lineas, nombre, barrio, longitudM: largo, indice, nivel } = toqueMapa;
    if (!opciones.some((o) => o.idTramo === idTramo)) {
      setOpciones((previas) => [...previas, {
        idTramo, origen: "mapa", nombre: nombre ?? null, barrio: barrio ?? null, lineas,
        longitudM: largo ?? (lineas.length ? longitudM(lineas) : null),
        distanciaM: null, indice: indice ?? null, nivel: nivel ?? null,
      }]);
      setFaltanTramos(false);
      setMarcados((previos) => [...previos, idTramo]);
      return;
    }
    alternar(idTramo);
  }, [toqueMapa, opciones]);

  // Changing the graph version of the loaded area invalidates segments picked from the previous graph.
  const versionPrevia = useRef<string | null>(null);
  useEffect(() => {
    if (!versionArea) return;
    if (versionPrevia.current && versionPrevia.current !== versionArea) {
      setOpciones((previas) => {
        const quitados = new Set(previas.filter((o) => o.origen === "mapa").map((o) => o.idTramo));
        if (quitados.size > 0) setMarcados((m) => m.filter((id) => !quitados.has(id)));
        return previas.filter((o) => o.origen !== "mapa");
      });
    }
    versionPrevia.current = versionArea;
  }, [versionArea]);

  const agregar = (tramo: TramoBuscado) => {
    setFaltanTramos(false);
    if (!opciones.some((o) => o.idTramo === tramo.idTramo)) {
      setOpciones((previas) => [...previas, {
        idTramo: tramo.idTramo, origen: "busqueda", nombre: tramo.nombre, barrio: tramo.barrio ?? null, lineas: lineasDe(tramo.geometria), longitudM: tramo.longitudM,
        distanciaM: tramo.distanciaM ?? null, indice: tramo.indiceSusceptibilidad ?? null, nivel: tramo.nivelSusceptibilidad ?? null,
      }]);
    }
    setMarcados((previos) => (previos.includes(tramo.idTramo) ? previos : [...previos, tramo.idTramo]));
  };

  const codigo = incidente.codigoSeguimiento;
  const tipos = (catalogo?.categorias ?? []).flatMap((c) => c.tipos);
  const cambiaTipo = idTipo !== incidente.idTipo;
  const tipoCatalogo = tipos.find((t) => t.idTipo === idTipo);
  const sugerido = !detalle ? null : cambiaTipo ? tipoCatalogo?.restriccionRuteo ?? null : detalle.tipoRestriccionSugerido ?? detalle.incidente.restriccionRuteo;
  const restringe = esRestriccion(sugerido);
  const horasDelTipo = tipoCatalogo?.vigenciaPorDefectoHoras ?? null;
  const admiteResolver = !!tipoCatalogo?.vigenciaHastaResolver;
  const elegida = vigencia === null ? VIGENCIAS.findIndex((v) => v.horas !== null && v.horas === horasDelTipo) : VIGENCIAS.findIndex((v) => (vigencia === "resolver" ? v.horas === null : v.horas === vigencia));
  const horas = vigencia === "resolver" ? null : vigencia ?? horasDelTipo;
  const hasta = vigencia === "resolver" ? "se levanta al resolver" : horas !== null ? `vence a las ${momentoLaPaz(new Date(ahora.getTime() + horas * 3_600_000), ahora)}` : "la del tipo de incidente";

  async function ejecutar(accion: Accion, enviar: (opciones: { keepalive: boolean }) => Promise<unknown>, mensaje: string, reintentar: () => void, aviso: string) {
    if (onProgramar) {
      setErrorAccion(null);
      onProgramar({ idIncidente: incidente.id, codigo, accion, aviso, hecho: mensaje, enviar });
      return;
    }
    setEnCurso(accion);
    setErrorAccion(null);
    try {
      await enviar({ keepalive: false });
      onHecho(mensaje);
    } catch (cause) {
      if (montado.current) setErrorAccion({ accion, mensaje: cause instanceof Error && cause.message ? cause.message : "Volvé a intentar en un momento.", reintentar });
    } finally {
      if (montado.current) setEnCurso(null);
    }
  }

  function validarReporte() {
    if (!enVivo || !detalle || enCurso) return;
    if (!conectado) { setSinConexion(true); return; }
    setSinConexion(false);
    const solicitud: SolicitudValidacion = {};
    if (cambiaTipo) solicitud.idTipo = idTipo;
    if (restringe) {
      if (!cambiaTipo) {
        if (marcados.length === 0) { setFaltanTramos(true); campoTramo.current?.focus(); return; }
        solicitud.tramos = marcados;
      }
      if (tipo && tipo !== sugerido) solicitud.tipoRestriccion = tipo;
    }
    if (vigencia === "resolver") solicitud.hastaResolver = true;
    else if (vigencia !== null) solicitud.vigenciaHoras = vigencia;
    const tramos = solicitud.tramos?.length ?? 0;
    const conRestriccion = restringe && tramos > 0
      ? ` con ${(tipo ?? sugerido) === "Bloqueo" ? "Bloqueo" : "Penalización"} en ${tramos === 1 ? "1 tramo" : `${tramos} tramos`}`
      : "";
    void ejecutar("validar", (opciones) => validar(incidente.id, solicitud, opciones), `Incidente ${codigo} validado y publicado.`, validarReporte,
      `${codigo} validado${conRestriccion}. Se envía en 8 s; podés deshacerlo.`);
  }

  function rechazarReporte(motivo: string) {
    if (!enVivo || enCurso) return;
    void ejecutar("rechazar", (opciones) => rechazar(incidente.id, motivo, opciones), `Incidente ${codigo} rechazado.`, () => rechazarReporte(motivo),
      `${codigo} rechazado: ${motivo.toLocaleLowerCase("es")}. No se publica. Se envía en 8 s.`);
  }

  function fusionarReporte() {
    if (!enVivo || enCurso || !detalle) return;
    const destino = detalle.sugerenciaFusion;
    if (!destino) { onAviso("Este reporte no tiene un duplicado sugerido."); return; }
    void ejecutar("fusionar", (opciones) => fusionar(incidente.id, destino.id, opciones), `Incidente ${codigo} fusionado con ${destino.codigoSeguimiento}.`, fusionarReporte,
      `${codigo} fusionado con ${destino.codigoSeguimiento}. Se envía en 8 s.`);
  }

  const corregirTipo = (nuevo: number) => {
    setIdTipo(nuevo);
    setVigencia(null);
    const restriccion = nuevo === incidente.idTipo ? detalle?.tipoRestriccionSugerido ?? detalle?.incidente.restriccionRuteo : tipos.find((t) => t.idTipo === nuevo)?.restriccionRuteo;
    setTipo(esRestriccion(restriccion) ? restriccion : null);
  };
  const elegirVigencia = (indice: number) => {
    const opcion = VIGENCIAS[indice];
    if (opcion.horas === null && !admiteResolver) return;
    setVigencia(opcion.horas ?? "resolver");
  };
  const alternarMotivos = () => setMotivos((abiertos) => !abiertos);
  useEffect(() => { if (motivos) primerMotivo.current?.focus(); }, [motivos]);

  useAtajosBandeja({
    validar: validarReporte,
    rechazar: alternarMotivos,
    fusionar: fusionarReporte,
    restriccion: (t) => { if (restringe) setTipo(t); },
    vigencia: elegirVigencia,
  }, atajos);

  useEffect(() => {
    if (!validarRef) return;
    validarRef.current = validarReporte;
    return () => { validarRef.current = null; };
  });

  const tecla = (t: string, primaria = false) => <kbd className={primaria ? bandeja.teclaPrimaria : bandeja.tecla}>{t}</kbd>;
  const sugerencia = detalle?.sugerenciaFusion ?? null;
  const minutosDuplicado = sugerencia ? Math.round(Math.abs(Date.parse(incidente.fechaReporte) - Date.parse(sugerencia.fechaReporte)) / 60_000) : 0;
  const primerSugerido = opciones.find((o) => o.origen === "sugerido");
  const lugarIncidente = textoLugar(detalle?.incidente.calle ?? incidente.calle, detalle?.incidente.barrio ?? incidente.barrio);
  const lugarSugerido = primerSugerido ? textoLugar(primerSugerido.nombre, primerSugerido.barrio) : null;
  const lugar = detalle
    ? lugarIncidente ?? lugarSugerido ?? (primerSugerido ? `Tramo ${primerSugerido.idTramo} · barrio a verificar` : "Lugar a verificar")
    : lugarIncidente;

  return (
    <article aria-label={`Incidente ${codigo}`} className={bandeja.tarjeta}>
      <div className="flex items-baseline gap-2">
        <span className={bandeja.codigo}>{codigo}</span>
        {(duplicados > 1 || sugerencia) && (
          <span aria-label={`${Math.max(duplicados, 2)} reportes agrupables`} className="rounded-full bg-[var(--a-acento)]/15 px-1.5 py-0.5 font-mono text-[11px] font-semibold text-[var(--a-acento)]">
            {`×${Math.max(duplicados, 2)}`}
          </span>
        )}
        <span className={bandeja.tipo}>{cambiaTipo ? tipoCatalogo?.nombre ?? incidente.tipo : incidente.tipo ?? "Incidente"}</span>
        <span className={bandeja.hace}>{hace(incidente.fechaReporte, ahora)}</span>
      </div>
      {tipos.length > 0 && (
        corrigiendo ? (
          <label className="mt-1.5 grid gap-1 text-xs text-[var(--a-tenue)]">
            Tipo de incidente
            <select className={bandeja.campo} value={idTipo} onChange={(evento) => corregirTipo(Number(evento.target.value))}>
              {(catalogo?.categorias ?? []).map((c) => (
                <optgroup key={c.categoria} label={c.nombre}>
                  {c.tipos.map((t) => <option key={t.idTipo} value={t.idTipo}>{t.nombre}</option>)}
                </optgroup>
              ))}
              {!tipos.some((t) => t.idTipo === incidente.idTipo) && <option value={incidente.idTipo}>{incidente.tipo ?? "Tipo actual"}</option>}
            </select>
          </label>
        ) : (
          <button type="button" className="mt-0.5 border-0 bg-transparent p-0 text-xs text-[var(--a-tenue)] underline hover:text-[var(--a-texto)]" onClick={() => setCorrigiendo(true)}>Corregir tipo</button>
        )
      )}
      {errorCarga && <p role="alert" className={bandeja.errorCampo}>{errorCarga}</p>}
      {lugar && <p className={bandeja.donde}>{lugar}</p>}
      {!detalle && !errorCarga && <p role="status" className={bandeja.donde}>Cargando reporte…</p>}
      {incidente.descripcion && <p className={bandeja.nota}>“{incidente.descripcion}”</p>}
      <div className={bandeja.evidencia}>
        {incidente.tieneFoto ? (
          foto && "url" in foto && foto.fuente === fotoUrl
            ? <><img src={foto.url} alt={`Foto del reporte ${codigo}`} width={64} height={44} className="h-11 w-16 flex-none rounded-md object-cover" /><span>{foto.etiqueta}</span></>
            : foto && "error" in foto ? <span role="alert" className="text-[var(--a-tinta-peligro)]">{foto.error}</span> : <span role="status">Cargando foto…</span>
        ) : <span>Sin foto adjunta</span>}
        <span className="ml-auto text-right">{ORIGEN_TEXTO[incidente.origen] ?? `Origen: ${incidente.origen}`}</span>
      </div>
      {sugerencia && (
        <div className={bandeja.duplicado}>
          <p className="m-0 flex-1">
            Posible duplicado de <b className="font-mono">{sugerencia.codigoSeguimiento}</b>: a {Math.round(sugerencia.distanciaM)} m, {minutosDuplicado} min de diferencia.
          </p>
          <button type="button" className={bandeja.boton} aria-busy={enCurso === "fusionar"} onClick={fusionarReporte}>Fusionar {tecla("F")}</button>
        </div>
      )}

      {detalle && !restringe && <p className={`${bandeja.mensajeCampo} mt-2.5`}>Este tipo no crea restricciones de ruteo.</p>}
      {detalle && restringe && cambiaTipo && <p className={`${bandeja.mensajeCampo} mt-2.5`}>Cambiaste el tipo: la API vuelve a calcular los tramos para el tipo nuevo.</p>}
      {detalle && restringe && (
        <>
          {!cambiaTipo && <BandejaTramos
            opciones={opciones}
            marcados={marcados}
            onAlternar={alternar}
            onAgregar={agregar}
            punto={{ lat: incidente.lat, lon: incidente.lon }}
            error={faltanTramos}
            campoRef={campoTramo}
            avisoMapa={avisoMapa}
          />}
          <div className={bandeja.rotulo}><span>Restricción para el ruteo</span></div>
          <div role="group" aria-label="Tipo de restricción" className={bandeja.fila}>
            <button type="button" aria-pressed={tipo === "Bloqueo"} className={`${bandeja.eleccion} ${bandeja.eleccionBloqueo}`} onClick={() => setTipo("Bloqueo")}>
              Bloqueo {tecla("B")}
            </button>
            <button type="button" aria-pressed={tipo === "Penalizacion"} className={`${bandeja.eleccion} ${bandeja.eleccionPenal}`} onClick={() => setTipo("Penalizacion")}>
              {textoRestriccion("Penalizacion", detalle.factorPenalizacion)} {tecla("P")}
            </button>
          </div>
        </>
      )}

      {detalle && (
        <>
          <div className={bandeja.rotulo}><span>Vigencia</span><span className={bandeja.hasta}>{hasta}</span></div>
          <div role="group" aria-label="Vigencia" className={bandeja.filaVigencia}>
            {VIGENCIAS.map((v, i) => (
              <button
                key={v.etiqueta}
                type="button"
                aria-pressed={i === elegida}
                disabled={v.horas === null && !admiteResolver}
                title={v.horas === null && !admiteResolver ? "Este tipo de incidente no admite vigencia hasta resolver." : undefined}
                className={bandeja.eleccion}
                onClick={() => elegirVigencia(i)}
              >
                {v.etiqueta} {tecla(String(i + 1))}
              </button>
            ))}
          </div>
        </>
      )}

      <div className={bandeja.decidir}>
        <button type="button" className={`${bandeja.botonPrimario} disabled:cursor-not-allowed disabled:opacity-50 aria-disabled:cursor-not-allowed aria-disabled:opacity-50`} aria-busy={enCurso === "validar"} disabled={!enVivo || !detalle}
          aria-disabled={!conectado || undefined} title={!enVivo ? "Volvé a en vivo para validar." : !conectado ? "Validar se habilita al reconectar." : undefined} onClick={validarReporte}>
          {enCurso === "validar" ? "Validando…" : <>Validar {tecla("V", true)}</>}
        </button>
        <button type="button" className={bandeja.botonPeligro} aria-expanded={motivos} onClick={alternarMotivos}>Rechazar {tecla("R")}</button>
        {onAnterior && <button type="button" className={bandeja.boton} aria-label="Reporte anterior" onClick={onAnterior}>Anterior {tecla("K")}</button>}
        <button type="button" className={bandeja.boton} aria-label="Siguiente reporte" onClick={onSiguiente}>Siguiente {tecla("J")}</button>
      </div>
      {motivos && (
        <div role="group" aria-labelledby={`motivos-${incidente.id}`} className={bandeja.motivos}>
          <p id={`motivos-${incidente.id}`} className="m-0 mb-0.5 w-full text-xs text-[var(--a-tenue)]">Motivo del rechazo (no se publica)</p>
          {MOTIVOS_RECHAZO.map((motivo, i) => (
            <button key={motivo} ref={i === 0 ? primerMotivo : undefined} type="button" className={bandeja.boton} aria-busy={enCurso === "rechazar"} onClick={() => rechazarReporte(motivo)}>{motivo}</button>
          ))}
        </div>
      )}
      {sinConexion && !conectado && (
        <div role="alert" className={bandeja.errorEnLinea}><p>Sin conexión en tiempo real: reconectá antes de validar. No se guardó nada.</p></div>
      )}
      {(errorAccion ?? errorEnvio) && (() => {
        const error = (errorAccion ?? errorEnvio)!;
        return (
          <div role="alert" className={bandeja.errorEnLinea}>
            <p><b>No se pudo {VERBO[error.accion]} {codigo}.</b> {error.mensaje}</p>
            <button type="button" className={`${bandeja.boton} disabled:cursor-not-allowed disabled:opacity-50`} disabled={!enVivo || (error.accion === "validar" && !conectado)}
              title={error.accion === "validar" && !conectado ? "Reconectá para reintentar la validación." : undefined} onClick={error.reintentar}>Reintentar</button>
          </div>
        );
      })()}
    </article>
  );
}
