import { useEffect, useMemo, useRef, useState } from "react";
import type { Map as GLMap, MapMouseEvent } from "maplibre-gl";
import { obtenerTramos, type RestriccionVigente, type TramosConsulta } from "@/Application/Services/alertaEquipo";
import { dibujarTramoResaltado } from "@/Infrastructure/Maps/alertaLayers";
import { textoTooltipTramo, type InfoTramo, type TextoTooltipTramo } from "./textoTramo";

export interface TooltipTramoVisible extends TextoTooltipTramo { x: number; y: number }

interface OpcionesTooltipTramo {
  map: GLMap | null;
  /** Style layers whose features carry `idTramo` (restrictions, proposed segments, susceptibility…); missing ones are skipped. */
  capas: string[];
  /** Current restrictions (`GET /api/restricciones/vigentes`): the hovered segment's one is shown. */
  restricciones: RestriccionVigente[];
  /** Extra data the Sala already has for a segment (for example a C2 search result with its name). */
  infoTramo?: (idTramo: number) => InfoTramo | undefined;
  /** `GET /api/tramos?ids=`: the full geometry, to measure the segment. */
  obtenerGeometria?: (ids: number[]) => Promise<TramosConsulta>;
  /** Hint line («Clic para asociar o quitar del reporte actual»). */
  pista?: string;
  activo?: boolean;
}

interface Bajo { idTramo: number; x: number; y: number; propiedades: Record<string, unknown> }
type Linea = GeoJSON.LineString | GeoJSON.MultiLineString;
/** Pointer tolerance (px) around a segment, like the artboard's nearest-segment search. */
const TOLERANCIA_PX = 8;

const esLinea = (g: GeoJSON.Geometry | null | undefined): g is Linea => !!g && (g.type === "LineString" || g.type === "MultiLineString");
const numero = (v: unknown) => (typeof v === "number" && Number.isFinite(v) ? v : undefined);
const texto = (v: unknown) => (typeof v === "string" && v ? v : undefined);

/**
 * Segment under the pointer on the Sala map (design 01 hover, T54): finds the nearest feature with `idTramo` within 8 px on
 * the given layers, highlights it and builds the tooltip text from the feature, `infoTramo`, the current restriction and
 * the `/api/tramos` geometry (fetched once per segment, cached).
 */
export function useTooltipTramo({ map, capas, restricciones, infoTramo, obtenerGeometria = obtenerTramos, pista, activo = true }: OpcionesTooltipTramo): TooltipTramoVisible | null {
  const [bajo, setBajo] = useState<Bajo | null>(null);
  const [, setGeometrias] = useState(0);
  const geometrias = useRef(new Map<number, Linea | null>());
  const pedidas = useRef(new Set<number>());
  const capasRef = useRef(capas);
  capasRef.current = capas;
  const obtenerRef = useRef(obtenerGeometria);
  obtenerRef.current = obtenerGeometria;

  useEffect(() => {
    if (!map || !activo) return;
    let mostrado = false;
    const ocultar = () => {
      if (!mostrado) return;
      mostrado = false;
      setBajo(null);
      dibujarTramoResaltado(map, null);
    };
    const alMover = (e: MapMouseEvent) => {
      const layers = capasRef.current.filter((id) => map.getLayer(id));
      const caja: [[number, number], [number, number]] = [[e.point.x - TOLERANCIA_PX, e.point.y - TOLERANCIA_PX], [e.point.x + TOLERANCIA_PX, e.point.y + TOLERANCIA_PX]];
      const rasgo = layers.length ? map.queryRenderedFeatures(caja, { layers }).find((f) => numero(f.properties?.idTramo) !== undefined) : undefined;
      if (!rasgo) { ocultar(); return; }
      const idTramo = numero(rasgo.properties.idTramo)!;
      const original = e.originalEvent as MouseEvent | undefined;
      mostrado = true;
      setBajo({ idTramo, x: original?.clientX ?? e.point.x, y: original?.clientY ?? e.point.y, propiedades: rasgo.properties ?? {} });
      if (esLinea(rasgo.geometry)) dibujarTramoResaltado(map, rasgo.geometry);
      if (!geometrias.current.has(idTramo) && !pedidas.current.has(idTramo)) {
        pedidas.current.add(idTramo);
        obtenerRef.current([idTramo])
          .then((r) => { const g = r.features.find((f) => f.properties?.idTramo === idTramo)?.geometry; geometrias.current.set(idTramo, esLinea(g) ? g : null); })
          .catch(() => { geometrias.current.set(idTramo, null); })
          .finally(() => { pedidas.current.delete(idTramo); setGeometrias((v) => v + 1); });
      }
    };
    map.on("mousemove", alMover);
    map.on("mouseout", ocultar);
    return () => {
      map.off("mousemove", alMover);
      map.off("mouseout", ocultar);
      ocultar();
    };
  }, [map, activo]);

  const restriccion = useMemo(() => (bajo ? restricciones.find((r) => r.idTramo === bajo.idTramo) ?? null : null), [bajo, restricciones]);
  if (!bajo || !activo) return null;
  const p = bajo.propiedades;
  // Susceptibility features carry `indice` + `clase` (its class); C2 results carry the road `clase`.
  const deRasgo: InfoTramo = numero(p.indice) !== undefined
    ? { idTramo: bajo.idTramo, indiceSusceptibilidad: numero(p.indice), nivelSusceptibilidad: texto(p.clase) }
    : { idTramo: bajo.idTramo, clase: texto(p.clase), nombre: texto(p.nombre), longitudM: numero(p.longitudM) };
  const extra = infoTramo?.(bajo.idTramo);
  const info: InfoTramo = { ...deRasgo, ...Object.fromEntries(Object.entries(extra ?? {}).filter(([, v]) => v !== undefined && v !== null)), idTramo: bajo.idTramo };
  if (info.longitudM == null && !info.geometria) info.geometria = geometrias.current.get(bajo.idTramo) ?? null;
  const textoTramo = textoTooltipTramo(info, restriccion ? { tipo: restriccion.tipo, factor: restriccion.factor, hasta: restriccion.hasta } : null, pista);
  return { x: bajo.x, y: bajo.y, ...textoTramo };
}
