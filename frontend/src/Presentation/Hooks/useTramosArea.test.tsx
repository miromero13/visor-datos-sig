import { act, renderHook, waitFor } from "@testing-library/react";
import { afterEach, expect, it, vi } from "vitest";
import type { TramoArea, TramosArea, VistaTramosArea } from "@/Application/Services/alertaTramosArea";
import { useTramosArea } from "./useTramosArea";

const vista: VistaTramosArea = { zoom: 14, bbox: [-63.19, -17.8, -63.17, -17.78] };
const otraVista: VistaTramosArea = { zoom: 14, bbox: [-63.18, -17.8, -63.16, -17.78] };
const tramo: TramoArea = {
  type: "Feature", id: 42,
  geometry: { type: "LineString", coordinates: [[-63.18, -17.8], [-63.17, -17.78]] },
  properties: { idTramo: 42, nombre: null, clase: null, longitudM: null, nivelSusceptibilidad: null, indiceSusceptibilidad: null },
};
const respuesta = (idArchivoGrafo: number) => Response.json({
  data: { type: "FeatureCollection", idInstantanea: 2, idArchivoGrafo, features: [tramo] }, meta: { completo: true },
});
const primerPick = ({ idInstantanea, idArchivoGrafo, features }: TramosArea) => ({ idInstantanea, idArchivoGrafo, tramo: features[0], distanciaPx: 0 });
function red() {
  const fetch = vi.fn<typeof globalThis.fetch>();
  vi.stubGlobal("fetch", fetch);
  return fetch;
}
function pendiente() {
  let resolver!: (value: Response) => void;
  const promesa = new Promise<Response>((resolve) => { resolver = resolve; });
  return { promesa, resolver };
}

afterEach(() => vi.unstubAllGlobals());

it("cancela la vista anterior y nunca publica su respuesta tardía", async () => {
  const primera = pendiente();
  const fetch = red().mockReturnValueOnce(primera.promesa).mockResolvedValueOnce(respuesta(4));
  const { result, rerender } = renderHook(({ vista }) => useTramosArea(vista), { initialProps: { vista } });
  expect(result.current).toMatchObject({ estado: "cargando", area: null });
  const signal = fetch.mock.calls[0][1]?.signal;
  rerender({ vista: otraVista });
  expect(signal?.aborted).toBe(true);
  await waitFor(() => expect(result.current.area?.idArchivoGrafo).toBe(4));
  await act(async () => primera.resolver(respuesta(3)));
  expect(result.current.area?.idArchivoGrafo).toBe(4);
  expect(fetch).toHaveBeenCalledTimes(2);
});

it("limpia el pick durante la transición y no acepta picks de un archivo anterior con el mismo IdTramo", async () => {
  const nueva = pendiente();
  const fetch = red().mockResolvedValueOnce(respuesta(3)).mockReturnValueOnce(nueva.promesa);
  const { result, rerender } = renderHook(({ vista }) => useTramosArea(vista), { initialProps: { vista } });
  await waitFor(() => expect(result.current.estado).toBe("listo"));
  const viejo = primerPick(result.current.area!);
  act(() => result.current.elegir(viejo));
  expect(result.current.pick).toEqual(viejo);
  rerender({ vista: otraVista });
  expect(result.current).toMatchObject({ estado: "cargando", area: null, pick: null });
  await act(async () => nueva.resolver(respuesta(4)));
  act(() => result.current.elegir(viejo));
  expect(result.current.pick).toBeNull();
  const actual = primerPick(result.current.area!);
  act(() => result.current.elegir(actual));
  expect(result.current.pick).toEqual(actual);
  expect(fetch).toHaveBeenCalledTimes(2);
});

it("bajar de zoom cancela sin hacer otra consulta y desmontar cancela la vista activa", () => {
  const fetch = red().mockReturnValue(pendiente().promesa);
  const { result, rerender, unmount } = renderHook(({ vista }) => useTramosArea(vista), { initialProps: { vista } });
  rerender({ vista: { ...vista, zoom: 13.99 } });
  expect(result.current).toMatchObject({ estado: "inactivo", area: null, pick: null });
  expect(fetch.mock.calls[0][1]?.signal?.aborted).toBe(true);
  expect(fetch).toHaveBeenCalledTimes(1);
  rerender({ vista });
  expect(fetch).toHaveBeenCalledTimes(2);
  unmount();
  expect(fetch.mock.calls[1][1]?.signal?.aborted).toBe(true);
});

it("un error deja sin colección ni pick", async () => {
  red().mockResolvedValue(Response.json({ detail: "Sin grafo" }, { status: 503 }));
  const { result } = renderHook(() => useTramosArea(vista));
  await waitFor(() => expect(result.current).toMatchObject({ estado: "error", area: null, pick: null, error: { status: 503, message: "Sin grafo" } }));
});
