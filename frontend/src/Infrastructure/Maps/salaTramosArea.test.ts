import { describe, expect, it, vi } from "vitest";
import type { Map as GLMap } from "maplibre-gl";
import type { TramoArea, TramosArea } from "@/Application/Services/alertaTramosArea";
import { actualizarCapaTramosArea, buscarTramosEnPixel, CAPA_TRAMOS_AREA, FUENTE_TRAMOS_AREA } from "./salaTramosArea";

const tramo = (id: number, coordinates: [number, number][], nombre = "Avenida real"): TramoArea => ({
  type: "Feature", id,
  geometry: { type: "LineString", coordinates },
  properties: { idTramo: id, nombre, clase: null, longitudM: null, nivelSusceptibilidad: null, indiceSusceptibilidad: null },
});
const area = (features: TramoArea[], idArchivoGrafo = 3): TramosArea => ({ type: "FeatureCollection", idInstantanea: 2, idArchivoGrafo, features });
const recto = (id: number, y: number) => tramo(id, [[-20, y], [20, y]]);
type Candidato = { id: number; layer: { id: string }; properties: Record<string, unknown> };
interface DatosFuente { features: { id: number; properties: Record<string, unknown> }[] }
function mapa() {
  let zoom = 14;
  let listo = true;
  let teselasListas = true;
  const base = { id: "base-roads", paint: { "line-color": "#123456" } };
  const reportes = { id: "sala-incidentes", paint: { "circle-opacity": 1 } };
  const layers = new Map<string, unknown>([[base.id, base], [reportes.id, reportes]]);
  const sources = new Map<string, unknown>();
  let datos: DatosFuente;
  const query = vi.fn<() => Candidato[]>();
  const setData = vi.fn((nuevo: DatosFuente) => { datos = nuevo; });
  const map = {
    getStyle: () => listo ? { version: 8 } : undefined,
    isStyleLoaded: () => listo && teselasListas,
    getZoom: () => zoom, getLayer: (id: string) => layers.get(id),
    getSource: (id: string) => sources.get(id),
    addLayer: vi.fn((layer: { id: string }) => { layers.set(layer.id, layer); }),
    addSource: vi.fn((id: string, { data }: { data: DatosFuente }) => { datos = data; sources.set(id, { setData }); }),
    removeLayer: vi.fn((id: string) => { layers.delete(id); }),
    removeSource: vi.fn((id: string) => { sources.delete(id); }),
    queryRenderedFeatures: query,
    project: ([x, y]: [number, number]) => ({ x, y }),
  };
  const gl = map as unknown as GLMap;
  const candidatos = () => datos.features.map(({ id, properties }) => ({ id, properties, layer: { id: CAPA_TRAMOS_AREA } }));
  return {
    gl, map, query, setData, layers, base, reportes, candidatos, sources,
    zoom: (z: number) => { zoom = z; }, listo: (l: boolean) => { listo = l; }, teselasPendientes: () => { teselasListas = false; },
  };
}

describe("capa de hit de tramos de la Sala", () => {
  it("agrega, actualiza y limpia únicamente su propia capa y fuente; es invisible y comienza a zoom 14", () => {
    const { gl, map, layers, base, reportes, setData } = mapa();
    actualizarCapaTramosArea(gl, area([recto(4, 0)]));
    expect(map.addLayer).toHaveBeenCalledExactlyOnceWith(expect.objectContaining({
      id: CAPA_TRAMOS_AREA, type: "line", source: FUENTE_TRAMOS_AREA, minzoom: 14, paint: expect.objectContaining({ "line-opacity": 0 }),
    }));
    actualizarCapaTramosArea(gl, area([recto(3, 4)]));
    expect(map.addSource).toHaveBeenCalledTimes(1);
    expect(setData).toHaveBeenCalledTimes(1);
    actualizarCapaTramosArea(gl, null);
    expect(map.removeLayer).toHaveBeenCalledExactlyOnceWith(CAPA_TRAMOS_AREA);
    expect(map.removeSource).toHaveBeenCalledExactlyOnceWith(FUENTE_TRAMOS_AREA);
    expect([...layers.values()]).toEqual([base, reportes]);
  });

  it("usa IdTramo real y distancia al segmento proyectado, no al vértice ni el orden de render; devuelve alternativas únicas", () => {
    const { gl, query, candidatos } = mapa();
    const tramos = [recto(40, 6), recto(17, 20), recto(88, -1), recto(5, 1)];
    actualizarCapaTramosArea(gl, area(tramos));
    const [a, fuera, b, c] = candidatos();
    query.mockReturnValue([a, fuera, b, b, c, { ...a, id: 3, properties: { ...a.properties, idTramo: 3 } }, { ...c, layer: { id: "base-roads" } }]);
    const hits = buscarTramosEnPixel(gl, { x: 0, y: 0 });
    expect(query).toHaveBeenCalledExactlyOnceWith([[-8, -8], [8, 8]], { layers: [CAPA_TRAMOS_AREA] });
    expect(hits).toEqual([tramos[3], tramos[2], tramos[0]].map((tramo, i) => ({
      tramo, distanciaPx: [1, 1, 6][i], idInstantanea: 2, idArchivoGrafo: 3,
    })));
  });

  it("comprueba líneas curvas, extremos y vértices repetidos, usando toda la geometría original", () => {
    const { gl, query, candidatos } = mapa();
    const esquina = tramo(50, [[-20, 0], [-20, 0], [0, 0], [0, 20]]);
    actualizarCapaTramosArea(gl, area([esquina]));
    query.mockReturnValue(candidatos());
    expect(buscarTramosEnPixel(gl, { x: 4, y: 24 })[0]).toMatchObject({ distanciaPx: Math.hypot(4, 4), tramo: esquina });
    expect(buscarTramosEnPixel(gl, { x: -10, y: 10 })).toEqual([]);
  });

  it("ignora resultados de tiles del archivo anterior incluso si reutilizan el IdTramo", () => {
    const { gl, query, candidatos } = mapa();
    actualizarCapaTramosArea(gl, area([recto(9, 0)]));
    query.mockReturnValue(candidatos());
    expect(buscarTramosEnPixel(gl, { x: 0, y: 0 })).toHaveLength(1);
    actualizarCapaTramosArea(gl, area([recto(9, 1)], 4));
    expect(buscarTramosEnPixel(gl, { x: 0, y: 0 })).toEqual([]);
    query.mockReturnValue(candidatos());
    expect(buscarTramosEnPixel(gl, { x: 0, y: 0 })[0]).toMatchObject({ idArchivoGrafo: 4, distanciaPx: 1 });
  });

  it("no busca sin capa o debajo del umbral y puede reinstalarse después de un cambio de estilo aun con teselas pendientes", () => {
    const { gl, map, query, layers, sources, zoom, listo, teselasPendientes } = mapa();
    const datos = area([recto(9, 0)]);
    listo(false);
    actualizarCapaTramosArea(gl, datos);
    expect(map.addLayer).not.toHaveBeenCalled();
    expect(buscarTramosEnPixel(gl, { x: 0, y: 0 })).toEqual([]);
    listo(true);
    actualizarCapaTramosArea(gl, datos);
    zoom(13.99);
    expect(buscarTramosEnPixel(gl, { x: 0, y: 0 })).toEqual([]);
    expect(query).not.toHaveBeenCalled();
    zoom(14);
    layers.delete(CAPA_TRAMOS_AREA);
    sources.delete(FUENTE_TRAMOS_AREA);
    teselasPendientes();
    actualizarCapaTramosArea(gl, datos);
    expect(map.addLayer).toHaveBeenCalledTimes(2);
  });
});
