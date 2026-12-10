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
  /**
   * Street under the pointer when no Sala layer has one (T65, plan phase 12): the invisible hit layer of every segment of
   * the area (`salaTramosArea`), with its metadata and full geometry.
   */
  buscarEnPixel?: (punto: { x: number; y: number }) => TramoEnPixel | null;
  /** Hint line («Clic para asociar o quitar del reporte actual»). */
  pista?: string;
  activo?: boolean;
}

export interface TramoEnPixel { idTramo: number; geometria: GeoJSON.LineString; info: InfoTramo }
interface Bajo { idTramo: number; x: number; y: number; propiedades: Record<string, unknown>; info?: InfoTramo }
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
export function useTooltipTramo({ map, capas, restricciones, infoTramo, obtenerGeometria = obtenerTramos, buscarEnPixel, pista, activo = true }: OpcionesTooltipTramo): TooltipTramoVisible | null {
  const [bajo, setBajo] = useState<Bajo | null>(null);
  const [, setGeometrias] = useState(0);
  const consultados = useRef(new Map<number, InfoTramo | null>());
  const pedidas = useRef(new Set<number>());
  const capasRef = useRef(capas);
  capasRef.current = capas;
  const obtenerRef = useRef(obtenerGeometria);
  obtenerRef.current = obtenerGeometria;
  const buscarRef = useRef(buscarEnPixel);
  buscarRef.current = buscarEnPixel;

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
      const original = e.originalEvent as MouseEvent | undefined;
      if (!rasgo) {
        // Any street of the area (hit layer): its metadata and geometry are already loaded, nothing else is asked.
        const calle = buscarRef.current?.({ x: e.point.x, y: e.point.y }) ?? null;
        if (!calle) { ocultar(); return; }
        mostrado = true;
        setBajo({ idTramo: calle.idTramo, x: original?.clientX ?? e.point.x, y: original?.clientY ?? e.point.y, propiedades: {}, info: calle.info });
        dibujarTramoResaltado(map, calle.geometria);
        return;
      }
      const idTramo = numero(rasgo.properties.idTramo)!;
      mostrado = true;
      setBajo({ idTramo, x: original?.clientX ?? e.point.x, y: original?.clientY ?? e.point.y, propiedades: rasgo.properties ?? {} });
      if (esLinea(rasgo.geometry)) dibujarTramoResaltado(map, rasgo.geometry);
      if (!consultados.current.has(idTramo) && !pedidas.current.has(idTramo)) {
        pedidas.current.add(idTramo);
        obtenerRef.current([idTramo])
          .then((r) => {
            const f = r.features.find((item) => item.properties?.idTramo === idTramo);
            const fp = (f?.properties ?? {}) as Record<string, unknown>;
            consultados.current.set(idTramo, f ? {
              idTramo,
              geometria: esLinea(f.geometry) ? f.geometry : null,
              nombre: texto(fp.nombre),
              barrio: texto(fp.barrio),
              clase: texto(fp.clase),
              longitudM: numero(fp.longitudM),
              indiceSusceptibilidad: numero(fp.indiceSusceptibilidad),
              nivelSusceptibilidad: texto(fp.nivelSusceptibilidad),
            } : null);
          })
          .catch(() => { consultados.current.set(idTramo, null); })
          .finally(() => { pedidas.current.delete(idTramo); setGeometrias((v) => v + 1); });
      }
    };
    map.on("mousemove", alMover);
    // A click (or a tap, which has no hover) shows the same tooltip.
    map.on("click", alMover);
    map.on("mouseout", ocultar);
    return () => {
      map.off("mousemove", alMover);
      map.off("click", alMover);
      map.off("mouseout", ocultar);
      ocultar();
    };
  }, [map, activo]);

  const restriccion = useMemo(() => (bajo ? restricciones.find((r) => r.idTramo === bajo.idTramo) ?? null : null), [bajo, restricciones]);
  if (!bajo || !activo) return null;
  const p = bajo.propiedades;
  // Susceptibility features carry `indice` + `clase` (its class); C2/area/card features carry `nombre`, `barrio`, `longitudM`, `indiceSusceptibilidad`, `nivelSusceptibilidad`.
  const deRasgo: InfoTramo = numero(p.indice) !== undefined
    ? { idTramo: bajo.idTramo, indiceSusceptibilidad: numero(p.indice), nivelSusceptibilidad: texto(p.clase) }
    : {
      idTramo: bajo.idTramo,
      clase: texto(p.clase),
      nombre: texto(p.nombre),
      barrio: texto(p.barrio),
      longitudM: numero(p.longitudM),
      indiceSusceptibilidad: numero(p.indiceSusceptibilidad),
      nivelSusceptibilidad: texto(p.nivelSusceptibilidad),
    };
  const extra = infoTramo?.(bajo.idTramo);
  const consultado = consultados.current.get(bajo.idTramo) ?? undefined;
  const conocido = (datos: InfoTramo | undefined) => Object.fromEntries(Object.entries(datos ?? {}).filter(([, v]) => v !== undefined && v !== null));
  const info: InfoTramo = { ...conocido(consultado), ...conocido(deRasgo), ...conocido(bajo.info), ...conocido(extra), idTramo: bajo.idTramo };
  const textoTramo = textoTooltipTramo(info, restriccion ? { tipo: restriccion.tipo, factor: restriccion.factor, hasta: restriccion.hasta } : null, pista);
  return { x: bajo.x, y: bajo.y, ...textoTramo };
}
