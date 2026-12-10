import { useEffect, useState } from "react";
import type { Map as GLMap } from "maplibre-gl";
import {
  getAccesibilidadEquipo,
  getConcentracion,
  getSusceptibilidad,
  listarEscenarios,
  type EscenarioResumen,
  type RespuestaAccesibilidad,
  type RespuestaConcentracion,
  type RespuestaSusceptibilidad,
} from "@/Application/Services/alertaAnalisis";
import type { Bbox, CatalogoIncidentes } from "@/Application/Services/alertaPublic";
import type { TipoServicio } from "@/Application/Services/serviciosEmergencia";
import {
  dibujarAccesibilidadHexagonos,
  dibujarConcentracionGi,
  dibujarSusceptibilidadTramos,
  type ModoAccesibilidad,
} from "@/Infrastructure/Maps/analisisLayers";
import { formatoEntero, formatoFechaHora, formatoMs } from "../Mesa/mesaFormato";
import { sala } from "./salaStyles";

type CapaActiva = "accesibilidad" | "concentracion" | "susceptibilidad";

interface Props {
  map: GLMap | null;
  styleVersion: number;
  catalogo: CatalogoIncidentes | null;
}

const isoFecha = (d: Date) => d.toISOString().slice(0, 10);

/**
 * Spatial analysis panel for the Sala de situación (plan Etapa 9, lazy-loaded so it stays out of the main chunk).
 * Requires `Validador` or `Administrador`. Draws accessibility H3 hexagons, Gi* concentration zones, or AHP
 * flood-susceptibility segments onto the Sala map, always showing sources, dates (D8) and honest method notes.
 */
export default function AnalisisPanel({ map, styleVersion, catalogo }: Props) {
  const [capa, setCapa] = useState<CapaActiva>("accesibilidad");

  // Accessibility state
  const [servicio, setServicio] = useState<TipoServicio>("Hospital");
  const [escenario, setEscenario] = useState<string>("Actual");
  const [modo, setModo] = useState<ModoAccesibilidad>("minutos");
  const [escenarios, setEscenarios] = useState<EscenarioResumen[]>([]);
  const [acc, setAcc] = useState<RespuestaAccesibilidad | null>(null);
  const [accCargando, setAccCargando] = useState(false);
  const [accError, setAccError] = useState("");

  // Gi* concentration state
  const [desde, setDesde] = useState(() => isoFecha(new Date(Date.now() - 30 * 86_400_000)));
  const [hasta, setHasta] = useState(() => isoFecha(new Date()));
  const [categoria, setCategoria] = useState("");
  const [conc, setConc] = useState<RespuestaConcentracion | null>(null);
  const [concCargando, setConcCargando] = useState(false);
  const [concError, setConcError] = useState("");

  // Susceptibility state
  const [susc, setSusc] = useState<RespuestaSusceptibilidad | null>(null);
  const [suscCargando, setSuscCargando] = useState(false);
  const [suscError, setSuscError] = useState("");

  useEffect(() => {
    let activo = true;
    listarEscenarios()
      .then((lista) => { if (activo) setEscenarios(lista); })
      .catch(() => { /* keep Base and Actual selectable */ });
    return () => { activo = false; };
  }, []);

  useEffect(() => {
    if (capa !== "accesibilidad") return;
    let activo = true;
    setAccCargando(true);
    setAccError("");
    const clave: "Base" | "Actual" | number = escenario === "Base" || escenario === "Actual" ? escenario : Number(escenario);
    getAccesibilidadEquipo(clave, servicio)
      .then((resp) => { if (activo) setAcc(resp); })
      .catch((err: unknown) => {
        if (activo) {
          setAcc(null);
          setAccError(err instanceof Error && err.message ? err.message : "No pudimos cargar la accesibilidad.");
        }
      })
      .finally(() => { if (activo) setAccCargando(false); });
    return () => { activo = false; };
  }, [capa, escenario, servicio]);

  // Draw the active analysis layer and clear inactive ones.
  useEffect(() => {
    if (!map) return;
    dibujarAccesibilidadHexagonos(map, capa === "accesibilidad" ? (acc?.hexagonos ?? null) : null, modo);
    dibujarConcentracionGi(map, capa === "concentracion" ? (conc?.zonas ?? null) : null);
    dibujarSusceptibilidadTramos(map, capa === "susceptibilidad" ? (susc?.tramos ?? null) : null);
  }, [map, capa, acc, modo, conc, susc, styleVersion]);

  // Clear all analysis layers when leaving the Análisis tab.
  useEffect(() => {
    return () => {
      if (!map) return;
      dibujarAccesibilidadHexagonos(map, null, "minutos");
      dibujarConcentracionGi(map, null);
      dibujarSusceptibilidadTramos(map, null);
    };
  }, [map]);

  const consultarConcentracion = async () => {
    setConcCargando(true);
    setConcError("");
    try {
      const resp = await getConcentracion({
        desde: `${desde}T00:00:00Z`,
        hasta: `${hasta}T23:59:59Z`,
        categoria: categoria || null,
      });
      setConc(resp);
    } catch (err) {
      setConc(null);
      setConcError(err instanceof Error && err.message ? err.message : "No pudimos calcular la concentración.");
    } finally {
      setConcCargando(false);
    }
  };

  const consultarSusceptibilidad = async () => {
    if (!map) return;
    const b = map.getBounds();
    const bbox: Bbox = [b.getWest(), b.getSouth(), b.getEast(), b.getNorth()];
    setSuscCargando(true);
    setSuscError("");
    try {
      const resp = await getSusceptibilidad(bbox);
      setSusc(resp);
    } catch (err) {
      setSusc(null);
      setSuscError(err instanceof Error && err.message ? err.message : "No pudimos cargar la susceptibilidad.");
    } finally {
      setSuscCargando(false);
    }
  };

  const pill = (activa: boolean) =>
    `rounded-lg px-2.5 py-1.5 text-xs font-medium ${activa ? "bg-[var(--a-acento)] text-[var(--a-tinta-acento)]" : "border border-[var(--a-borde-fuerte)] text-[var(--a-texto)] hover:bg-[var(--a-hover)]"}`;

  const celdasCount = acc?.resumen?.celdas ?? acc?.hexagonos.features.length ?? 0;
  const sinRutaCount = acc?.resumen?.celdasSinRuta ?? acc?.hexagonos.features.filter((f) => f.properties.costoMs === null).length ?? 0;

  return (
    <section aria-label="Análisis espacial" className="grid gap-3">
      <div className="flex flex-wrap gap-1.5" role="group" aria-label="Capa de análisis">
        <button type="button" aria-pressed={capa === "accesibilidad"} className={pill(capa === "accesibilidad")} onClick={() => setCapa("accesibilidad")}>Accesibilidad</button>
        <button type="button" aria-pressed={capa === "concentracion"} className={pill(capa === "concentracion")} onClick={() => setCapa("concentracion")}>Concentración (Gi*)</button>
        <button type="button" aria-pressed={capa === "susceptibilidad"} className={pill(capa === "susceptibilidad")} onClick={() => setCapa("susceptibilidad")}>Susceptibilidad</button>
      </div>

      {capa === "accesibilidad" && (
        <div className={`${sala.panel} grid gap-2.5 p-3 text-sm`}>
          <label className="grid gap-1">
            <span className={sala.label}>Servicio</span>
            <select aria-label="Servicio" className={sala.control} value={servicio} onChange={(e) => setServicio(e.target.value as TipoServicio)}>
              <option value="Hospital">Hospitales</option>
              <option value="Bomberos">Bomberos</option>
            </select>
          </label>

          <label className="grid gap-1">
            <span className={sala.label}>Escenario</span>
            <select aria-label="Escenario" className={sala.control} value={escenario} onChange={(e) => setEscenario(e.target.value)}>
              <option value="Actual">Actual (restricciones vigentes)</option>
              <option value="Base">Base (red libre)</option>
              {escenarios.map((e) => (
                <option key={e.id} value={String(e.id)}>
                  {`#${e.id} · ${e.nombre || "Escenario guardado"} (${e.cantidadTramos} tramos)`}
                </option>
              ))}
            </select>
          </label>

          <div className="flex gap-1.5" role="group" aria-label="Modo de visualización">
            <button type="button" aria-pressed={modo === "minutos"} className={pill(modo === "minutos")} onClick={() => setModo("minutos")}>Minutos</button>
            <button type="button" aria-pressed={modo === "diferencia"} className={pill(modo === "diferencia")} onClick={() => setModo("diferencia")}>Diferencia vs base</button>
          </div>

          {accCargando && <p role="status" className={`m-0 text-xs ${sala.muted}`}>Cargando accesibilidad…</p>}
          {accError && <p role="alert" className={sala.error}>{accError}</p>}

          {acc && !accCargando && (
            <div className="grid gap-2 border-t border-[var(--a-borde)] pt-2 text-xs">
              <p className="m-0 text-sm font-medium">
                {`${celdasCount === 1 ? "1 hexágono H3" : `${formatoEntero(celdasCount)} hexágonos H3`} · sin ruta: ${formatoEntero(sinRutaCount)}`}
              </p>
              <p className={`m-0 ${sala.muted}`}>
                {`Calculado en ${formatoMs(acc.calculo.ms)}${acc.calculo.enCache ? " (caché)" : ""} · ${acc.resumen?.serviciosEnRed ?? 0} servicios en red`}
              </p>
              {acc.comparacionBase && <p className={`m-0 ${sala.muted}`}>{acc.comparacionBase}</p>}

              {acc.umbral.poblacionSobreUmbral !== null && acc.umbral.minutos !== null ? (
                <div className="rounded-lg border border-[var(--a-borde)] bg-[var(--a-control)] p-2">
                  <p className="m-0 font-medium text-[var(--a-texto)]">
                    {`Población a más de ${acc.umbral.minutos} min: ${formatoEntero(Math.round(acc.umbral.poblacionSobreUmbral))} · sin ruta: ${formatoEntero(Math.round(acc.umbral.poblacionSinRuta ?? 0))}`}
                  </p>
                  {acc.umbral.justificacion && <p className={`m-0 mt-1 ${sala.dim}`}>{`Umbral: ${acc.umbral.justificacion}`}</p>}
                </div>
              ) : (
                <p className={`m-0 ${sala.muted}`}>{acc.umbral.nota}</p>
              )}

              <div className={`grid gap-0.5 border-t border-[var(--a-borde)] pt-2 text-[11px] ${sala.dim}`}>
                {acc.fuentes.servicios.fuente && (
                  <p className="m-0">{`Servicios: ${acc.fuentes.servicios.fuente}${acc.fuentes.servicios.fecha ? ` (${formatoFechaHora(acc.fuentes.servicios.fecha)})` : ""}`}</p>
                )}
                <p className="m-0">{`Red vial: ${acc.fuentes.red.fuente}${acc.fuentes.red.fecha ? ` (${formatoFechaHora(acc.fuentes.red.fecha)})` : ""}`}</p>
                {acc.fuentes.poblacion && (
                  <p className="m-0">{`Población: ${acc.fuentes.poblacion.fuente} (${acc.fuentes.poblacion.fecha})`}</p>
                )}
                <p className="m-0">{`Restricciones: ${acc.fuentes.restricciones.fuente} (${acc.fuentes.restricciones.cantidad})`}</p>
              </div>
            </div>
          )}
        </div>
      )}

      {capa === "concentracion" && (
        <div className={`${sala.panel} grid gap-2.5 p-3 text-sm`}>
          <label className="grid gap-1">
            <span className={sala.label}>Desde</span>
            <input type="date" className={sala.control} value={desde} onChange={(e) => setDesde(e.target.value)} />
          </label>
          <label className="grid gap-1">
            <span className={sala.label}>Hasta</span>
            <input type="date" className={sala.control} value={hasta} onChange={(e) => setHasta(e.target.value)} />
          </label>
          <label className="grid gap-1">
            <span className={sala.label}>Categoría (opcional)</span>
            <select className={sala.control} value={categoria} onChange={(e) => setCategoria(e.target.value)}>
              <option value="">Todas las categorías</option>
              {(catalogo?.categorias ?? []).map((c) => (
                <option key={c.categoria} value={c.categoria}>{c.nombre}</option>
              ))}
            </select>
          </label>
          <button type="button" className={sala.primary} disabled={concCargando} onClick={() => void consultarConcentracion()}>
            {concCargando ? "Calculando…" : "Calcular concentración"}
          </button>
          {concError && <p role="alert" className={sala.error}>{concError}</p>}
          {conc && (
            <div className="grid gap-1.5 border-t border-[var(--a-borde)] pt-2 text-xs">
              <p className="m-0 text-sm font-medium">{`${formatoEntero(conc.zonas.features.length)} zonas significativas · ${formatoEntero(conc.reportes)} reportes`}</p>
              {conc.nota && <p className={`m-0 ${sala.muted}`}>{conc.nota}</p>}
              <p className={`m-0 ${sala.muted}`}>{conc.aviso}</p>
              <p className={`m-0 text-[11px] ${sala.dim}`}>{conc.metodo}</p>
            </div>
          )}
        </div>
      )}

      {capa === "susceptibilidad" && (
        <div className={`${sala.panel} grid gap-2.5 p-3 text-sm`}>
          <p className={`m-0 text-xs ${sala.muted}`}>Consultá el índice AHP de susceptibilidad a anegamiento para los tramos visibles en el mapa.</p>
          <button type="button" className={sala.primary} disabled={suscCargando || !map} onClick={() => void consultarSusceptibilidad()}>
            {suscCargando ? "Cargando…" : "Cargar en área visible"}
          </button>
          {suscError && <p role="alert" className={sala.error}>{suscError}</p>}
          {susc && (
            <div className="grid gap-1.5 border-t border-[var(--a-borde)] pt-2 text-xs">
              <p className="m-0 text-sm font-medium">{`${formatoEntero(susc.tramos.features.length)} tramos en el área`}</p>
              {susc.versionModelo && (
                <p className={`m-0 ${sala.dim}`}>{`Modelo: ${susc.versionModelo}${susc.fechaModelo ? ` (${susc.fechaModelo})` : ""}${susc.fuente ? ` · ${susc.fuente}` : ""}`}</p>
              )}
              <p className={`m-0 ${sala.muted}`}>{susc.nota}</p>
            </div>
          )}
        </div>
      )}
    </section>
  );
}
