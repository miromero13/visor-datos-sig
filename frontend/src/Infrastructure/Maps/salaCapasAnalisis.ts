import type { CircleLayerSpecification, FillLayerSpecification, FilterSpecification, LineLayerSpecification, Map as GLMap, SymbolLayerSpecification } from "maplibre-gl";
import { CAPA_ACCESIBILIDAD, CAPA_CONCENTRACION, CAPA_SERVICIOS, CAPA_SUSCEPTIBILIDAD } from "./analisisLayers";
import { emptyFeatureCollection, upsertGeoJson } from "./overlays";

/** Sala replacements for the shared analysis styles, not additional drawers for the same map. Their existing
 * `analisis-*` IDs and prefixes keep visibility groups and feature queries compatible. */
export const CAPAS_SERVICIOS_SALA = [CAPA_SERVICIOS, "analisis-servicios-icono", "analisis-servicios-nombre"] as const;

interface EntradaLeyenda {
  etiqueta: string;
  color: string;
  icono?: string;
}
interface LeyendaAnalisis {
  titulo: string;
  descripcion: string;
  entradas: readonly EntradaLeyenda[];
}

const iconosServicios = {
  Hospital: { etiqueta: "Hospitales", color: "#b91c32", icono: "sala-servicio-hospital" },
  Bomberos: { etiqueta: "Bomberos", color: "#c44e0d", icono: "sala-servicio-bomberos" },
};
const bandasAccesibilidad = {
  menos10: { etiqueta: "<10 min", color: "#218579" },
  de10a15: { etiqueta: "10–<15 min", color: "#53b58b" },
  de15a20: { etiqueta: "15–20 min", color: "#d9ad45" },
  mas20: { etiqueta: ">20 min", color: "#c25038" },
  sinRuta: { etiqueta: "Sin ruta", color: "#55427e" },
  sinDato: { etiqueta: "Sin dato", color: "#8492a4" },
};
const bandasSusceptibilidad = {
  bajo: { etiqueta: "Bajo", color: "#527e98" },
  medio: { etiqueta: "Medio", color: "#e0b45a" },
  alto: { etiqueta: "Alto", color: "#ff896b" },
};
const nivelesGi = {
  p95: { etiqueta: "95 %", color: "#e5aa44" },
  p99: { etiqueta: "99 %", color: "#ff6e55" },
};

/** One descriptor per layer, with the same swatches as the map. The caller chooses the active descriptors. */
export const LEYENDAS_ANALISIS_SALA: Readonly<Record<"servicios" | "accesibilidad" | "susceptibilidad" | "concentracion", LeyendaAnalisis>> = {
  servicios: { titulo: "Servicios de emergencia", descripcion: "Los demás tipos del catálogo se muestran como puntos.", entradas: Object.values(iconosServicios) },
  accesibilidad: { titulo: "Minutos a hospitales", descripcion: "Por hexágono, con las restricciones vigentes. Fuera de las celdas informadas no hay dato.", entradas: Object.values(bandasAccesibilidad) },
  susceptibilidad: { titulo: "Índice por tramo", descripcion: "Evaluación multicriterio AHP: es un índice, no es una predicción.", entradas: Object.values(bandasSusceptibilidad) },
  concentracion: { titulo: "Gi*", descripcion: "Significancia bilateral por celda, sin ajuste por comparaciones múltiples. Contorno discontinuo: concentración baja. No indica causa.", entradas: Object.values(nivelesGi) },
};

interface ServicioMapaSala {
  id: string;
  tipo: string;
  nombre: string | null;
  lat: number;
  lon: number;
  direccion?: string | null;
  referenciaZona?: string | null;
  estadoOperativo?: string;
}
interface ResultadoDibujo { nota: string | null }

const PIXEL_RATIO = 2;
const TAMANO_ICONO = 16;
const LLAMA = ["....#....", "....##...", "...###...", "...####..", ".#.#####.", ".######..", ".###.###.", "..#...#..", "...###..."];

function imagenServicio(tipo: keyof typeof iconosServicios) {
  const ancho = TAMANO_ICONO * PIXEL_RATIO;
  const data = new Uint8Array(ancho * ancho * 4);
  const rgb = Number.parseInt(iconosServicios[tipo].color.slice(1), 16);
  const tinta = [rgb >> 16, (rgb >> 8) & 255, rgb & 255, 255];
  for (let y = 0; y < ancho; y++) {
    for (let x = 0; x < ancho; x++) {
      const dx = (x + 0.5) / PIXEL_RATIO - TAMANO_ICONO / 2;
      const dy = (y + 0.5) / PIXEL_RATIO - TAMANO_ICONO / 2;
      const borde = Math.max(Math.abs(dx), Math.abs(dy));
      if (borde > 7) continue;
      const cruz = (Math.abs(dx) < 1.4 || Math.abs(dy) < 1.4) && borde < 4.8;
      const llama = LLAMA[Math.floor(dy + 4.5)]?.[Math.floor(dx + 4.5)] === "#";
      const pixel = (tipo === "Hospital" ? cruz : llama) ? tinta : borde > 6 ? [15, 23, 42, 255] : [255, 248, 237, 255];
      data.set(pixel, (y * ancho + x) * 4);
    }
  }
  return { width: ancho, height: ancho, data };
}

/** Real service categories and names only. Other catalog categories retain their point color supplied by the caller. */
export function dibujarServiciosSala(map: GLMap, servicios: readonly ServicioMapaSala[] | null, coloresPorTipo?: Readonly<Record<string, string>>): ResultadoDibujo {
  const fuente = "analisis-servicios";
  const [puntos, iconos, nombres] = CAPAS_SERVICIOS_SALA;
  const features: GeoJSON.Feature<GeoJSON.Point>[] = (servicios ?? []).map((s) => ({
    type: "Feature", id: s.id, geometry: { type: "Point", coordinates: [s.lon, s.lat] },
    properties: {
      id: s.id, tipo: s.tipo, nombre: s.nombre?.trim() || null,
      direccion: s.direccion, referenciaZona: s.referenciaZona, estadoOperativo: s.estadoOperativo,
      color: coloresPorTipo?.[s.tipo] ?? "#0ea5e9",
      ...(s.tipo === "Hospital" || s.tipo === "Bomberos" ? { icono: iconosServicios[s.tipo].icono } : {}),
    },
  }));
  for (const tipo of ["Hospital", "Bomberos"] as const) {
    const { icono } = iconosServicios[tipo];
    if (!map.hasImage(icono)) map.addImage(icono, imagenServicio(tipo), { pixelRatio: PIXEL_RATIO });
  }
  upsertGeoJson(map, fuente, { type: "FeatureCollection", features }, [{
    id: puntos, type: "circle", filter: ["!", ["has", "icono"]],
    paint: { "circle-radius": ["interpolate", ["linear"], ["zoom"], 10, 3.5, 16, 8], "circle-color": ["get", "color"], "circle-stroke-color": "#0f172a", "circle-stroke-width": 1.5 },
  } as Omit<CircleLayerSpecification, "source">]);
  const simbolos: SymbolLayerSpecification[] = [
    { id: iconos, source: fuente, type: "symbol", filter: ["has", "icono"], layout: { "icon-image": ["get", "icono"], "icon-allow-overlap": true, "icon-ignore-placement": true } },
    {
      id: nombres, source: fuente, type: "symbol", minzoom: 15, filter: ["!=", ["get", "nombre"], null],
      layout: { "text-field": ["get", "nombre"], "text-font": ["Noto Sans Regular"], "text-size": 13, "text-anchor": "left", "text-offset": [0.85, 0], "text-padding": 3 },
      paint: { "text-color": "#f8fafc", "text-halo-color": "#0f172a", "text-halo-width": 1.5 },
    },
  ];
  for (const capa of simbolos) if (!map.getLayer(capa.id)) map.addLayer(capa);
  return { nota: features.length ? null : "No hay servicios de emergencia para mostrar." };
}

const esNumero = (v: unknown): v is number => typeof v === "number" && Number.isFinite(v);
const banda = (feature: GeoJSON.Feature, bandaSala: string | null): GeoJSON.Feature => ({ ...feature, properties: { ...feature.properties, bandaSala } });
const tieneBanda: FilterSpecification = ["!=", ["get", "bandaSala"], null];
function colorBanda(entradas: Readonly<Record<string, EntradaLeyenda>>): NonNullable<FillLayerSpecification["paint"]>["fill-color"] {
  const [primera, ...otras] = Object.entries(entradas);
  const transparente = "rgba(0,0,0,0)";
  if (!primera) return transparente;
  return ["match", ["get", "bandaSala"], primera[0], primera[1].color, ...otras.flatMap(([id, e]) => [id, e.color]), transparente];
}

/** Current hospital accessibility. A null API cost/minute is «Sin ruta» only with a destination on the graph.
 * A missing summary, absent/invalid fields or a computation with no connected hospital do not prove no route. */
export function dibujarAccesibilidadSala(map: GLMap, hexagonos: GeoJSON.FeatureCollection | null, resumen?: { serviciosEnRed: number } | null): ResultadoDibujo {
  const features = (hexagonos ?? emptyFeatureCollection).features.map((f) => {
    const minutos = f.properties?.minutos;
    if (resumen?.serviciosEnRed === 0) return banda(f, "sinDato");
    if (esNumero(minutos) && minutos >= 0) {
      return banda(f, minutos < 10 ? "menos10" : minutos < 15 ? "de10a15" : minutos <= 20 ? "de15a20" : "mas20");
    }
    const sinRuta = (resumen?.serviciosEnRed ?? 0) > 0 && minutos === null && f.properties?.costoMs === null;
    return banda(f, sinRuta ? "sinRuta" : "sinDato");
  });
  upsertGeoJson(map, "analisis-accesibilidad", { type: "FeatureCollection", features }, [
    { id: CAPA_ACCESIBILIDAD, type: "fill", paint: { "fill-color": colorBanda(bandasAccesibilidad), "fill-opacity": 0.48 } },
    { id: "analisis-accesibilidad-outline", type: "line", paint: { "line-color": "#0f172a", "line-width": 0.7, "line-opacity": 0.45 } },
  ]);
  return { nota: resumen?.serviciosEnRed === 0 ? "No hay hospitales conectados a la red para calcular la accesibilidad."
    : features.some((f) => f.properties?.bandaSala !== "sinDato") ? null : "No hay datos de accesibilidad para mostrar." };
}

/** D7 only groups the published class; leave the index, class and other properties intact for feature queries. */
export function dibujarSusceptibilidadSala(map: GLMap, tramos: GeoJSON.FeatureCollection | null): ResultadoDibujo {
  const features = (tramos ?? emptyFeatureCollection).features.map((f) => {
    switch (f.properties?.clase) {
      case "Muy baja": case "Baja": return banda(f, "bajo");
      case "Media": return banda(f, "medio");
      case "Alta": case "Muy alta": return banda(f, "alto");
      default: return banda(f, null);
    }
  });
  upsertGeoJson(map, "analisis-susceptibilidad", { type: "FeatureCollection", features }, [{
    id: CAPA_SUSCEPTIBILIDAD, type: "line", filter: tieneBanda, layout: { "line-cap": "round", "line-join": "round" },
    paint: { "line-color": colorBanda(bandasSusceptibilidad), "line-width": 3.5 },
  } as Omit<LineLayerSpecification, "source">]);
  return { nota: features.some((f) => f.properties?.bandaSala) ? null : "No hay tramos con clase de susceptibilidad para mostrar." };
}

/** Classify returned cells by the backend's two-sided p-value (strict thresholds, like its `p < alfa` filter).
 * A missing cell says nothing about significance; the server may have applied a stricter filter. */
export function dibujarConcentracionSala(map: GLMap, zonas: GeoJSON.FeatureCollection | null): ResultadoDibujo {
  const features = (zonas ?? emptyFeatureCollection).features.flatMap((f) => {
    const { p, z } = f.properties ?? {};
    if (!esNumero(p) || p < 0 || p >= 0.05 || !esNumero(z) || z === 0) return [];
    return [banda(f, p < 0.01 ? "p99" : "p95")];
  });
  const color = colorBanda(nivelesGi);
  upsertGeoJson(map, "analisis-concentracion", { type: "FeatureCollection", features }, [
    { id: CAPA_CONCENTRACION, type: "fill", paint: { "fill-color": color, "fill-opacity": 0.18 } },
    { id: "analisis-concentracion-outline", type: "line", filter: [">", ["get", "z"], 0], paint: { "line-color": color, "line-width": 1.6 } } as Omit<LineLayerSpecification, "source">,
    { id: "analisis-concentracion-outline-baja", type: "line", filter: ["<", ["get", "z"], 0], paint: { "line-color": color, "line-width": 1.6, "line-dasharray": [2, 1.5] } } as Omit<LineLayerSpecification, "source">,
  ]);
  return { nota: features.length ? null : "No hay celdas con significancia Gi* al 95 % o 99 % para mostrar." };
}
