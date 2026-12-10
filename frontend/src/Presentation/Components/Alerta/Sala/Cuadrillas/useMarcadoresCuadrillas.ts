import { useEffect, useRef } from "react";
import type { Map as GLMap, Marker } from "maplibre-gl";
import { nombreCuadrilla } from "@/Application/Services/alertaCuadrillas";
import type { CuadrillaEnTurnoAhora } from "@/Presentation/Hooks/useCuadrillasEnTurno";
import { etiquetaCuadrilla } from "./inicialesCuadrilla";

type MapLibre = { Marker: new (options?: { element?: HTMLElement; anchor?: "left" }) => Marker };

const ESTADO_TEXTO = { EnRuta: "en ruta", EnTurno: "en turno", SinConexion: "sin conexión" } as const;

/** Look of a marker (design 01 `.crew`): light dot online; dark dot with a dashed grey ring and grey label offline. */
function pintar(el: HTMLElement, c: CuadrillaEnTurnoAhora) {
  const offline = c.estadoAhora === "SinConexion";
  const nombre = nombreCuadrilla(c.nombre);
  el.dataset.estado = c.estadoAhora;
  el.setAttribute("aria-label", `${nombre}, ${ESTADO_TEXTO[c.estadoAhora]}`);
  el.title = `${nombre} · ${ESTADO_TEXTO[c.estadoAhora]}`;
  const [punto, etiqueta] = [el.firstElementChild as HTMLElement, el.lastElementChild as HTMLElement];
  Object.assign(punto.style, {
    width: "11px", height: "11px", borderRadius: "50%", flex: "none", boxSizing: "border-box",
    background: offline ? "#0d1116" : "#e7edf3",
    border: offline ? "1.8px dashed #a2afbc" : "1.8px solid #0d1116",
  });
  etiqueta.textContent = etiquetaCuadrilla(c.codigo, c.nombre);
  Object.assign(etiqueta.style, {
    font: "700 10px ui-monospace, SFMono-Regular, Menlo, monospace", color: offline ? "#a2afbc" : "#e7edf3",
    textShadow: "0 0 3px #0d1116, 0 0 3px #0d1116, 0 0 2px #0d1116",
  });
}

function crearElemento(onElegir: () => void): HTMLElement {
  const el = document.createElement("button");
  el.type = "button";
  el.dataset.cuadrilla = "";
  Object.assign(el.style, { display: "flex", alignItems: "center", gap: "4px", padding: "0", border: "0", background: "none", cursor: "pointer" });
  el.append(document.createElement("span"), document.createElement("span"));
  el.addEventListener("click", (evento) => { evento.stopPropagation(); onElegir(); });
  return el;
}

/**
 * Crews on shift on the Sala map (S30 C7, D1; T58): one HTML marker per crew at its last GPS point, labelled with the
 * initials of its real name, moved on every hub position; dashed when «Sin conexión». Hidden with the «Cuadrillas» layer
 * off and while the timeline replays the past (there is no position history).
 */
export function useMarcadoresCuadrillas({ map, lib, cuadrillas, visible, onElegir }: {
  map: GLMap | null;
  lib: MapLibre | null;
  cuadrillas: CuadrillaEnTurnoAhora[] | null;
  visible: boolean;
  onElegir: (cuadrilla: CuadrillaEnTurnoAhora) => void;
}) {
  const marcadores = useRef(new Map<string, { marker: Marker; el: HTMLElement; actual: CuadrillaEnTurnoAhora }>());
  const elegir = useRef(onElegir);
  elegir.current = onElegir;

  useEffect(() => {
    if (!map || !lib) return;
    const lista = visible ? cuadrillas ?? [] : [];
    const vistas = new Set<string>();
    for (const c of lista) {
      vistas.add(c.idCuenta);
      let entrada = marcadores.current.get(c.idCuenta);
      if (!entrada) {
        const el = crearElemento(() => { const actual = marcadores.current.get(c.idCuenta)?.actual; if (actual) elegir.current(actual); });
        const marker = new lib.Marker({ element: el, anchor: "left" }).setLngLat([c.lon, c.lat]).addTo(map);
        entrada = { marker, el, actual: c };
        marcadores.current.set(c.idCuenta, entrada);
      }
      entrada.actual = c;
      entrada.marker.setLngLat([c.lon, c.lat]);
      pintar(entrada.el, c);
    }
    for (const [id, entrada] of [...marcadores.current]) {
      if (!vistas.has(id)) { entrada.marker.remove(); marcadores.current.delete(id); }
    }
  }, [map, lib, cuadrillas, visible]);

  useEffect(() => () => {
    marcadores.current.forEach((entrada) => entrada.marker.remove());
    marcadores.current.clear();
  }, []);
}
