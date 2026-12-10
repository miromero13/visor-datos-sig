import { useEffect, useRef, useState } from "react";
import { House, LoaderCircle, LocateFixed, Maximize, Minimize, Minus, Plus, Rotate3d } from "lucide-react";
import type { Map as GLMap, Marker } from "maplibre-gl";
import type { MapLibreModule } from "@/Infrastructure/Maps/overlays";
import { LIMITES_BOLIVIA } from "@/Infrastructure/Maps/mapServer";
import { SANTA_CRUZ_CENTER } from "@/Infrastructure/Maps/photon";
import { ui } from "./temaAlerta";

/** Pitch of the «Vista inclinada (3D)» toggle (MapLibre's default maxPitch is 60). */
const PITCH_3D = 55;
/** Below this many degrees the map counts as facing north / flat. */
const TOLERANCIA = 0.5;
const BOTON =
  "relative grid size-10 place-items-center rounded-lg text-[var(--a-texto)] hover:bg-[var(--a-hover)] disabled:opacity-40 " +
  "aria-pressed:bg-[var(--a-hover)] aria-pressed:text-[var(--a-acento)] focus-visible:outline focus-visible:outline-2 focus-visible:outline-[var(--a-acento)]";
const AVISO_FUERA = "Tu ubicación está fuera de Bolivia: el mapa solo muestra Bolivia.";
const AVISO_DENEGADA = "Permití la ubicación en tu navegador para usar este botón.";
const AVISO_FALLA = "No pudimos obtener tu ubicación. Probá de nuevo.";

interface Props {
  map: GLMap | null;
  /** MapLibre module of the page (from `useBaseMap`): draws the «Mi ubicación» dot as a DOM marker that survives style swaps. */
  lib: MapLibreModule | null;
  /** Center of «Volver a Santa Cruz»; defaults to `SANTA_CRUZ_CENTER`. */
  centroInicio?: [number, number];
  /** Zoom of «Volver a Santa Cruz»: the page's start zoom. */
  zoomInicio: number;
  /** Shows a message in the page's own announcement area (location problems). */
  onAviso: (texto: string) => void;
  /** Position classes of the page. */
  className?: string;
}

const pantallaCompletaDisponible = () =>
  typeof document !== "undefined" && document.fullscreenEnabled === true && typeof document.documentElement.requestFullscreen === "function";

const dentroDeBolivia = (lon: number, lat: number) => {
  const [[oeste, sur], [este, norte]] = LIMITES_BOLIVIA;
  return lon >= oeste && lon <= este && lat >= sur && lat <= norte;
};

/**
 * Floating map controls shared by the public map, the Sala and the Mesa (T44): zoom, compass «Orientar al norte»,
 * tilted 3D view, «Mi ubicación», full screen and back to Santa Cruz. They replace MapLibre's built-in ones (hidden on
 * each page). Below lg the buttons form two columns so the group fits above the bottom sheet.
 */
export function ControlesMapaAlerta({ map, lib, centroInicio, zoomInicio, onAviso, className = "" }: Props) {
  const [bearing, setBearing] = useState(0);
  const [pitch, setPitch] = useState(0);
  const [ubicando, setUbicando] = useState(false);
  const [completa, setCompleta] = useState(() => typeof document !== "undefined" && !!document.fullscreenElement);
  const [hayPantallaCompleta] = useState(pantallaCompletaDisponible);
  const marcador = useRef<Marker | null>(null);
  const punto = useRef<HTMLDivElement | null>(null);
  const avisoRef = useRef(onAviso);
  avisoRef.current = onAviso;

  // Compass and 3D toggle follow the real camera, also when the user rotates or tilts with the mouse or fingers.
  useEffect(() => {
    if (!map) return;
    const leer = () => { setBearing(map.getBearing()); setPitch(map.getPitch()); };
    leer();
    map.on("rotate", leer);
    map.on("pitch", leer);
    return () => { map.off("rotate", leer); map.off("pitch", leer); };
  }, [map]);

  useEffect(() => {
    if (!hayPantallaCompleta) return;
    const cambio = () => setCompleta(!!document.fullscreenElement);
    document.addEventListener("fullscreenchange", cambio);
    return () => document.removeEventListener("fullscreenchange", cambio);
  }, [hayPantallaCompleta]);

  // The dot belongs to this map: drop it when the map changes or the controls unmount.
  useEffect(() => () => { marcador.current?.remove(); marcador.current = null; punto.current = null; }, [map]);

  const girada = Math.abs(bearing) > TOLERANCIA || pitch > TOLERANCIA;
  const inclinada = pitch > TOLERANCIA;

  const ubicar = () => {
    if (!map || ubicando) return;
    const geo = typeof navigator !== "undefined" ? navigator.geolocation : undefined;
    if (!geo) { avisoRef.current(AVISO_FALLA); return; }
    setUbicando(true);
    geo.getCurrentPosition(
      ({ coords }) => {
        setUbicando(false);
        const { longitude: lon, latitude: lat, accuracy } = coords;
        if (!dentroDeBolivia(lon, lat)) { avisoRef.current(AVISO_FUERA); return; }
        map.flyTo({ center: [lon, lat], zoom: 16 });
        if (!lib) return;
        if (!marcador.current || !punto.current) {
          const elemento = document.createElement("div");
          elemento.setAttribute("role", "img");
          elemento.className =
            "size-4 rounded-full border-2 border-white bg-[var(--a-acento)] shadow-[0_0_0_6px_color-mix(in_srgb,var(--a-acento)_30%,transparent)]";
          punto.current = elemento;
          marcador.current = new lib.Marker({ element: elemento }).setLngLat([lon, lat]).addTo(map);
        } else {
          marcador.current.setLngLat([lon, lat]);
        }
        const texto = `Tu ubicación (precisión de ${Math.round(accuracy)} m)`;
        punto.current.setAttribute("aria-label", texto);
        punto.current.setAttribute("title", texto);
      },
      (error) => {
        setUbicando(false);
        avisoRef.current(error.code === 1 ? AVISO_DENEGADA : AVISO_FALLA);
      },
      { enableHighAccuracy: true, timeout: 10_000, maximumAge: 0 },
    );
  };

  const alternarPantallaCompleta = () => {
    const accion = document.fullscreenElement ? document.exitFullscreen() : document.documentElement.requestFullscreen();
    void accion?.catch?.(() => { /* the browser refused; the button keeps following fullscreenchange */ });
  };

  const titulo = (nombre: string) => ({ "aria-label": nombre, title: nombre });

  return (
    <div role="group" aria-label="Controles del mapa" className={`${ui.vidrio} grid grid-cols-2 gap-1 p-1 lg:flex lg:flex-col ${className}`}>
      <button type="button" {...titulo("Acercar")} className={BOTON} disabled={!map} onClick={() => map?.zoomIn()}>
        <Plus size={18} aria-hidden="true" />
      </button>
      <button type="button" {...titulo("Alejar")} className={BOTON} disabled={!map} onClick={() => map?.zoomOut()}>
        <Minus size={18} aria-hidden="true" />
      </button>
      <button
        type="button"
        {...titulo("Orientar al norte")}
        aria-pressed={girada}
        className={BOTON}
        disabled={!map}
        onClick={() => map?.easeTo({ bearing: 0, pitch: 0 })}
      >
        <svg data-aguja="" width="20" height="20" viewBox="0 0 20 20" aria-hidden="true" style={{ transform: `rotate(${-bearing}deg)` }} className="transition-transform duration-75 motion-reduce:transition-none">
          <path d="M10 2 L13.5 10 H6.5 Z" fill="var(--a-peligro)" />
          <path d="M10 18 L6.5 10 H13.5 Z" fill="currentColor" fillOpacity=".55" />
        </svg>
      </button>
      <button
        type="button"
        {...titulo("Vista inclinada (3D)")}
        aria-pressed={inclinada}
        className={BOTON}
        disabled={!map}
        onClick={() => map?.easeTo({ pitch: inclinada ? 0 : PITCH_3D })}
      >
        <Rotate3d size={18} aria-hidden="true" />
      </button>
      <button type="button" {...titulo("Mi ubicación")} aria-busy={ubicando} className={BOTON} disabled={!map} onClick={ubicar}>
        {ubicando
          ? <LoaderCircle size={18} aria-hidden="true" className="animate-spin motion-reduce:animate-none" />
          : <LocateFixed size={18} aria-hidden="true" />}
      </button>
      {hayPantallaCompleta && (
        <button type="button" {...titulo("Pantalla completa")} aria-pressed={completa} className={BOTON} disabled={!map} onClick={alternarPantallaCompleta}>
          {completa ? <Minimize size={18} aria-hidden="true" /> : <Maximize size={18} aria-hidden="true" />}
        </button>
      )}
      <button
        type="button"
        {...titulo("Volver a Santa Cruz")}
        className={BOTON}
        disabled={!map}
        onClick={() => map?.easeTo({ center: centroInicio ?? [SANTA_CRUZ_CENTER.lon, SANTA_CRUZ_CENTER.lat], zoom: zoomInicio })}
      >
        <House size={18} aria-hidden="true" />
      </button>
    </div>
  );
}
