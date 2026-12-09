import { useState } from "react";
import { MousePointerClick, Route as RouteIcon, X } from "lucide-react";
import { AddressSearch } from "@/Presentation/Components/AddressSearch";
import { Button } from "@/Presentation/Components/ui/button";
import { fechaInstantanea, formatoDistancia, formatoDuracion, pedirRuta, type Punto, type ResultadoRuta } from "@/Application/Services/alertaRutas";

export type PuntoElegido = Punto & { label: string };
export type Extremo = "origen" | "destino";

interface RoutePlannerProps {
  origen: PuntoElegido | null;
  destino: PuntoElegido | null;
  eligiendo: Extremo | null;
  onElegirEnMapa: (extremo: Extremo | null) => void;
  onPunto: (extremo: Extremo, punto: PuntoElegido | null) => void;
  resultado: ResultadoRuta | null;
  onResultado: (resultado: ResultadoRuta | null) => void;
}

const motorTexto = { osrm: "OSRM (servidor de mapas)", grafo: "grafo propio de Alerta Cruceña" };

/**
 * Route request of the public map, shown only inside the Google session gate (D40, V33): origin and destination by
 * Photon search or map click, OSRM from the browser and confirmation with `POST /api/rutas` (§5.2).
 */
export function RoutePlanner({ origen, destino, eligiendo, onElegirEnMapa, onPunto, resultado, onResultado }: RoutePlannerProps) {
  const [pending, setPending] = useState(false);
  const [error, setError] = useState("");

  async function calcular() {
    if (!origen || !destino) return;
    setPending(true);
    setError("");
    onResultado(null);
    try {
      onResultado(await pedirRuta(origen, destino));
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : "No pudimos calcular la ruta. Volvé a intentar en unos minutos.");
    } finally {
      setPending(false);
    }
  }

  const extremo = (nombre: Extremo, punto: PuntoElegido | null) => (
    <fieldset className="grid gap-2 rounded-lg border border-slate-200 p-3">
      <legend className="px-1 text-xs font-semibold uppercase tracking-wide text-slate-500">{nombre === "origen" ? "Origen" : "Destino"}</legend>
      {punto ? (
        <p className="m-0 flex items-start justify-between gap-2 text-sm">
          <span>{punto.label}</span>
          <button type="button" className="shrink-0 text-slate-500 hover:text-slate-900" aria-label={`Quitar ${nombre}`} onClick={() => { onPunto(nombre, null); onResultado(null); }}>
            <X size={15} aria-hidden="true" />
          </button>
        </p>
      ) : (
        <AddressSearch onSelect={(address) => { onPunto(nombre, { lat: address.lat, lon: address.lon, label: address.label }); onResultado(null); }} />
      )}
      <Button type="button" variant="outline" size="sm" aria-pressed={eligiendo === nombre} onClick={() => onElegirEnMapa(eligiendo === nombre ? null : nombre)}>
        <MousePointerClick size={14} aria-hidden="true" />
        {eligiendo === nombre ? "Tocá el mapa…" : `Elegir ${nombre} en el mapa`}
      </Button>
    </fieldset>
  );

  const fecha = resultado ? fechaInstantanea(resultado.fechaInstantaneaOsm) : null;
  return (
    <section aria-label="Pedir una ruta" className="grid gap-3">
      {extremo("origen", origen)}
      {extremo("destino", destino)}
      <Button type="button" className="bg-[#2563EB] text-white hover:bg-blue-700" disabled={!origen || !destino || pending} onClick={() => void calcular()}>
        <RouteIcon size={15} aria-hidden="true" />
        {pending ? "Calculando ruta…" : "Calcular ruta"}
      </Button>
      {error && <p role="alert" className="m-0 text-sm text-red-700">{error}</p>}
      {resultado && (
        <div role="status" className="grid gap-1 rounded-lg border border-slate-200 bg-slate-50 p-3 text-sm">
          {resultado.resultado === "Ruta" && (
            <>
              <p className="m-0 font-semibold">{formatoDistancia(resultado.ruta.distanciaM)} · {formatoDuracion(resultado.ruta.duracionS)}</p>
              <p className="m-0">{resultado.motor === "osrm" ? "La ruta no pasa por ningún corte validado." : "Ruta recalculada para evitar los cortes validados."}</p>
            </>
          )}
          {resultado.resultado === "SinRuta" && <p className="m-0 font-semibold">No encontramos una ruta que evite los cortes vigentes. Probá con otro destino o más tarde.</p>}
          {resultado.resultado === "FueraDeRed" && (
            <p className="m-0 font-semibold">
              El {resultado.punto} queda fuera de la red vial que conocemos
              {resultado.nearestCm !== null ? `: la calle más cercana está a ${formatoDistancia(resultado.nearestCm / 100)}.` : ": no hay ninguna calle cerca."} Elegí un punto sobre una calle.
            </p>
          )}
          {!resultado.osrmRespondio && <p className="m-0 text-slate-600">El servidor de rutas no respondió; la calculamos con el grafo propio.</p>}
          <p className="m-0 text-slate-600">Motor: {motorTexto[resultado.motor]}</p>
          {fecha && <p className="m-0 text-slate-600">Red vial: OpenStreetMap del {fecha}.</p>}
          {resultado.resultado === "Ruta" && <p className="m-0 text-xs text-slate-500">Es una ayuda: respetá las señales y a los agentes de tránsito.</p>}
        </div>
      )}
    </section>
  );
}
