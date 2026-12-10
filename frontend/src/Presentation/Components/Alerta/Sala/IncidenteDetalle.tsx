import { useEffect, useRef, useState } from "react";
import { ExternalLink } from "lucide-react";
import { ROLES_REVISORES, obtenerDetalle, obtenerFoto, rechazar, resolver, type DetalleIncidente, type IncidenteEquipo, type TramosGeoJson } from "@/Application/Services/alertaEquipo";
import { enlaceOficial, type CatalogoIncidentes } from "@/Application/Services/alertaPublic";
import { fechaHora } from "@/Application/Services/alertaRutas";
import { generaOrden, nombreCuadrilla, type OrdenEquipo } from "@/Application/Services/alertaCuadrillas";
import { CrearOrdenForm } from "./CrearOrdenForm";
import { DerivarForm } from "./DerivarForm";
import { FusionarForm } from "./FusionarForm";
import { ValidarForm } from "./ValidarForm";
import { COLOR_ESTADO, sala } from "./salaStyles";

interface IncidenteDetalleProps {
  id: string;
  roles: string[];
  catalogo: CatalogoIncidentes | null;
  candidatos: IncidenteEquipo[];
  /** Bumps when the hub says this incident changed. */
  cambio: number;
  onHecho: (mensaje: string) => void;
  /** Geometry of the suggested segments (`tramosSugeridosGeometria`) to draw on the map; null while loading or closed. */
  onTramosSugeridos?: (tramos: TramosGeoJson | null) => void;
  /**
   * Crew orders (T23), only for Validador and Administrador: `undefined` hides them; `null` = the incident has no open
   * order (or the open orders are not loaded yet; the API still refuses a second one with 409).
   */
  ordenAbierta?: OrdenEquipo | null;
  onVerOrden?: (id: string) => void;
}

/** Detail of one incident for the team: photo (team only), suggested segments, merge suggestion, restrictions and the actions its state allows. */
export function IncidenteDetalle({ id, roles, catalogo, candidatos, cambio, onHecho, onTramosSugeridos, ordenAbierta, onVerOrden }: IncidenteDetalleProps) {
  const [detalle, setDetalle] = useState<DetalleIncidente | null>(null);
  const [error, setError] = useState("");
  const [foto, setFoto] = useState<{ url: string } | { error: string } | null>(null);
  const [motivo, setMotivo] = useState("");
  const [pending, setPending] = useState(false);
  const [accionError, setAccionError] = useState("");
  const [recarga, setRecarga] = useState(0);

  useEffect(() => {
    let activo = true;
    setError("");
    obtenerDetalle(id)
      .then((result) => { if (activo) setDetalle(result); })
      .catch((cause) => { if (activo) setError(cause instanceof Error ? cause.message : "No pudimos cargar el incidente."); });
    return () => { activo = false; };
  }, [id, cambio, recarga]);

  const sugeridosRef = useRef(onTramosSugeridos);
  sugeridosRef.current = onTramosSugeridos;
  const sugeridos = detalle?.incidente.id === id ? detalle.tramosSugeridosGeometria : null;
  useEffect(() => { sugeridosRef.current?.(sugeridos); }, [sugeridos]);
  useEffect(() => () => sugeridosRef.current?.(null), []);

  const fotoUrl = detalle?.incidente.id === id ? detalle.incidente.fotoUrl : null;
  useEffect(() => {
    setFoto(null);
    if (!fotoUrl) return;
    let activo = true;
    let objectUrl: string | null = null;
    obtenerFoto(fotoUrl)
      .then((blob) => {
        if (!activo) return;
        objectUrl = URL.createObjectURL(blob);
        setFoto({ url: objectUrl });
      })
      .catch((cause) => { if (activo) setFoto({ error: cause instanceof Error ? cause.message : "No pudimos cargar la foto." }); });
    return () => {
      activo = false;
      if (objectUrl) URL.revokeObjectURL(objectUrl);
    };
  }, [fotoUrl]);

  const hecho = (mensaje: string) => {
    setMotivo("");
    setRecarga((value) => value + 1);
    onHecho(mensaje);
  };

  async function accion(ejecutar: () => Promise<unknown>, mensaje: string) {
    setPending(true);
    setAccionError("");
    try {
      await ejecutar();
      hecho(mensaje);
    } catch (cause) {
      setAccionError(cause instanceof Error ? cause.message : "No pudimos completar la acción.");
    } finally {
      setPending(false);
    }
  }

  if (error) return <p role="alert" className={sala.error}>{error}</p>;
  if (!detalle || detalle.incidente.id !== id) return <p role="status" className={`m-0 text-sm ${sala.muted}`}>Cargando incidente…</p>;
  const { incidente, restricciones, tramosSugeridos } = detalle;
  const revisa = roles.some((rol) => ROLES_REVISORES.includes(rol));
  const pendiente = incidente.estado === "Pendiente";
  const publicado = incidente.estado === "Validado" || incidente.estado === "Derivado";
  const nombreCategoria = catalogo?.categorias.find((c) => c.categoria === incidente.categoria)?.nombre ?? incidente.categoria;
  const enlace = enlaceOficial(incidente.derivadoA?.canalOficialUrl);
  const seccion = "grid gap-2 border-t border-[var(--a-borde)] pt-3";
  const tipoCatalogo = catalogo?.categorias.flatMap((c) => c.tipos).find((t) => t.idTipo === incidente.idTipo);
  // T74: the type's «Genera orden de cuadrilla» switch decides; the API still answers 422 if it changed meanwhile.
  const ofreceOrden = revisa && ordenAbierta !== undefined && (!!ordenAbierta || (incidente.estado === "Validado" && generaOrden(tipoCatalogo)));

  return (
    <article aria-label={`Incidente ${incidente.codigoSeguimiento}`} className="grid gap-3 text-sm">
      <header className="grid gap-1">
        <h2 className="m-0 text-lg font-semibold">{incidente.tipo ?? "Incidente"}</h2>
        <p className={`m-0 flex flex-wrap items-center gap-2 ${sala.muted}`}>
          <span className="rounded px-1.5 text-xs font-medium text-[#0a0d11]" style={{ background: COLOR_ESTADO[incidente.estado] ?? "#8794a1" }}>{incidente.estado}</span>
          <span className="font-mono">{incidente.codigoSeguimiento}</span>
          <span>{nombreCategoria}</span>
        </p>
        <p className={`m-0 ${sala.dim}`}>Reportado el {fechaHora(incidente.fechaReporte)} · origen: {incidente.origen}</p>
        {incidente.vigenteHasta && <p className="m-0">Vigente hasta {fechaHora(incidente.vigenteHasta)}</p>}
        {publicado && !incidente.vigenteHasta && <p className="m-0">Vigente hasta que se resuelva</p>}
      </header>

      {incidente.tieneFoto ? (
        foto && "url" in foto ? <img src={foto.url} alt={`Foto del reporte ${incidente.codigoSeguimiento}`} className="max-h-72 w-full rounded-lg object-cover" />
          : foto && "error" in foto ? <p role="alert" className={sala.error}>{foto.error}</p>
            : <p role="status" className={`m-0 ${sala.muted}`}>Cargando foto…</p>
      ) : <p className={`m-0 ${sala.muted}`}>El reporte no tiene foto.</p>}
      {incidente.descripcion && <p className="m-0 whitespace-pre-wrap rounded-lg bg-[var(--a-control)] p-2.5">{incidente.descripcion}</p>}

      {incidente.derivadoA && (
        <p className="m-0 grid gap-1">
          <span className="font-medium">{incidente.derivadoA.etiqueta}</span>
          {enlace && <a href={enlace} target="_blank" rel="noopener noreferrer" className="inline-flex items-center gap-1 text-[var(--a-acento)] underline">{incidente.derivadoA.canalOficialTexto || "Canal oficial"} <ExternalLink size={13} aria-hidden="true" /></a>}
        </p>
      )}

      {restricciones.length > 0 && (
        <section className={seccion} aria-label="Restricciones del incidente">
          <h3 className={sala.label}>Restricciones de ruteo</h3>
          <ul className="m-0 grid list-none gap-1 p-0">
            {restricciones.map((r) => (
              <li key={r.idRestriccion}>
                {r.tipo === "Penalizacion" ? "Penalización" : r.tipo} · tramo <span className="font-mono">{r.idTramo}</span> · {r.hasta ? `hasta ${fechaHora(r.hasta)}` : "sin fin"}{r.activa ? "" : " · levantada"}
              </li>
            ))}
          </ul>
        </section>
      )}

      {pendiente && revisa && (
        <>
          <section className={seccion} aria-label="Validar el incidente">
            <h3 className={sala.label}>Validar</h3>
            <ValidarForm key={`${incidente.id}-${tramosSugeridos.join(",")}`} detalle={detalle} catalogo={catalogo} onHecho={hecho} />
          </section>
          <section className={seccion} aria-label="Fusionar el incidente">
            <h3 className={sala.label}>Fusionar</h3>
            <FusionarForm detalle={detalle} candidatos={candidatos} onHecho={hecho} />
          </section>
          <section className={seccion} aria-label="Rechazar el incidente">
            <h3 className={sala.label}>Rechazar</h3>
            <label className="grid gap-1">
              <span className="text-xs">Motivo (opcional, queda en la auditoría)</span>
              <input className={sala.control} value={motivo} maxLength={500} onChange={(event) => setMotivo(event.target.value)} />
            </label>
            <button type="button" className={sala.danger} disabled={pending} onClick={() => void accion(() => rechazar(incidente.id, motivo.trim() || undefined), `Incidente ${incidente.codigoSeguimiento} rechazado.`)}>Rechazar reporte</button>
          </section>
        </>
      )}
      {incidente.estado === "Validado" && revisa && (
        <section className={seccion} aria-label="Derivar el incidente">
          <h3 className={sala.label}>Derivar</h3>
          <DerivarForm incidente={incidente} onHecho={hecho} />
        </section>
      )}
      {ofreceOrden && (
        <section className={seccion} aria-label="Orden de cuadrilla">
          <h3 className={sala.label}>Orden de cuadrilla</h3>
          {ordenAbierta ? (
            <>
              <p className="m-0">
                Este incidente ya tiene una orden abierta: {ordenAbierta.estado} · {ordenAbierta.cuadrilla ? nombreCuadrilla(ordenAbierta.cuadrilla.nombre) : "sin cuadrilla"} · prioridad {ordenAbierta.prioridad}.
              </p>
              <button type="button" className={sala.secondary} onClick={() => onVerOrden?.(ordenAbierta.id)}>Ver orden</button>
            </>
          ) : <CrearOrdenForm key={incidente.id} incidente={incidente} onHecho={hecho} />}
        </section>
      )}
      {publicado && (
        <section className={seccion} aria-label="Resolver el incidente">
          <h3 className={sala.label}>Resolver</h3>
          <p className={`m-0 text-xs ${sala.muted}`}>Resolver levanta sus restricciones y lo saca del mapa público.</p>
          <button type="button" className={sala.secondary} disabled={pending} onClick={() => void accion(() => resolver(incidente.id), `Incidente ${incidente.codigoSeguimiento} resuelto.`)}>Marcar como resuelto</button>
        </section>
      )}
      {pendiente && !revisa && <p className={`m-0 ${sala.muted}`}>Validar, fusionar y rechazar son tareas de las personas validadoras.</p>}
      {accionError && <p role="alert" className={sala.error}>{accionError}</p>}
    </article>
  );
}
