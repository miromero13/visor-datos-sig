import { useEffect, useState } from "react";
import type { Map as GLMap } from "maplibre-gl";
import { getAccesibilidadPublica, type RespuestaAccesibilidad } from "@/Application/Services/alertaAnalisis";
import type { TipoServicio } from "@/Application/Services/serviciosEmergencia";
import { dibujarAccesibilidadHexagonos, type ModoAccesibilidad } from "@/Infrastructure/Maps/analisisLayers";
import { formatoEntero, formatoFechaHora } from "./Mesa/mesaFormato";

interface Props {
  map: GLMap | null;
  styleVersion: number;
  oscuro: boolean;
}

/**
 * Public read-only accessibility layer (D8, E9.1, V26) over `GET /api/public/accesibilidad` (no session required).
 * Lazy-loaded from `AlertaMapPage` when the visitor turns the layer on.
 */
export default function PublicAccessibilityPanel({ map, styleVersion, oscuro }: Props) {
  const [servicio, setServicio] = useState<TipoServicio>("Hospital");
  const [modo, setModo] = useState<ModoAccesibilidad>("minutos");
  const [datos, setDatos] = useState<RespuestaAccesibilidad | null>(null);
  const [cargando, setCargando] = useState(false);
  const [error, setError] = useState("");

  useEffect(() => {
    const controller = new AbortController();
    setCargando(true);
    setError("");
    getAccesibilidadPublica(servicio, undefined, controller.signal)
      .then((resp) => { if (!controller.signal.aborted) setDatos(resp); })
      .catch((err: unknown) => {
        if (!controller.signal.aborted) {
          setDatos(null);
          setError(err instanceof Error && err.message ? err.message : "No pudimos cargar la accesibilidad.");
        }
      })
      .finally(() => { if (!controller.signal.aborted) setCargando(false); });
    return () => controller.abort();
  }, [servicio]);

  useEffect(() => {
    if (!map) return;
    dibujarAccesibilidadHexagonos(map, datos?.hexagonos ?? null, modo);
  }, [map, datos, modo, styleVersion]);

  useEffect(() => {
    return () => {
      if (map) dibujarAccesibilidadHexagonos(map, null, "minutos");
    };
  }, [map]);

  const muted = oscuro ? "text-[#b2c0ce]" : "text-slate-600";
  const pill = (activa: boolean) =>
    `rounded-lg border px-2.5 py-1 text-xs font-medium ${
      activa
        ? oscuro ? "border-[#ffd166] bg-[#ffd166] text-[#1d1400]" : "border-slate-900 bg-slate-900 text-white"
        : oscuro ? "border-white/20 text-[#f2f5f8] hover:bg-white/10" : "border-slate-300 bg-white text-slate-700 hover:bg-slate-50"
    }`;

  const celdas = datos?.resumen?.celdas ?? datos?.hexagonos.features.length ?? 0;
  const sinRuta = datos?.resumen?.celdasSinRuta ?? datos?.hexagonos.features.filter((f) => f.properties.costoMs === null).length ?? 0;

  return (
    <div className={`grid gap-2 rounded-xl border p-3 text-xs ${oscuro ? "border-white/15 bg-[#12273b]" : "border-slate-200 bg-slate-50"}`}>
      <div className="flex flex-wrap gap-1.5" role="group" aria-label="Tipo de servicio">
        {(["Hospital", "Bomberos"] as TipoServicio[]).map((tipo) => (
          <button key={tipo} type="button" aria-pressed={servicio === tipo} className={pill(servicio === tipo)} onClick={() => setServicio(tipo)}>
            {tipo === "Hospital" ? "Hospitales" : "Bomberos"}
          </button>
        ))}
        <button type="button" aria-pressed={modo === "minutos"} className={pill(modo === "minutos")} onClick={() => setModo("minutos")}>Minutos</button>
        <button type="button" aria-pressed={modo === "diferencia"} className={pill(modo === "diferencia")} onClick={() => setModo("diferencia")}>Diferencia vs base</button>
      </div>

      {cargando && <p role="status" className={`m-0 ${muted}`}>Cargando accesibilidad…</p>}
      {error && <p role="alert" className="m-0 text-red-600">{error}</p>}

      {datos && !cargando && (
        <>
          <p className="m-0 text-sm font-medium">
            {`${celdas === 1 ? "1 hexágono H3" : `${formatoEntero(celdas)} hexágonos H3`} · sin ruta: ${formatoEntero(sinRuta)}`}
          </p>
          {datos.umbral.poblacionSobreUmbral !== null && datos.umbral.minutos !== null ? (
            <p className="m-0">
              {`Población a más de ${datos.umbral.minutos} min: ${formatoEntero(Math.round(datos.umbral.poblacionSobreUmbral))} · sin ruta: ${formatoEntero(Math.round(datos.umbral.poblacionSinRuta ?? 0))}`}
            </p>
          ) : (
            <p className={`m-0 ${muted}`}>{datos.umbral.nota}</p>
          )}
          <div className={`grid gap-0.5 border-t pt-1.5 text-[11px] ${oscuro ? "border-white/15" : "border-slate-200"} ${muted}`}>
            {datos.fuentes.servicios.fuente && (
              <p className="m-0">{`Servicios: ${datos.fuentes.servicios.fuente}${datos.fuentes.servicios.fecha ? ` (${formatoFechaHora(datos.fuentes.servicios.fecha)})` : ""}`}</p>
            )}
            <p className="m-0">{`Red vial: ${datos.fuentes.red.fuente}${datos.fuentes.red.fecha ? ` (${formatoFechaHora(datos.fuentes.red.fecha)})` : ""}`}</p>
            {datos.fuentes.poblacion && (
              <p className="m-0">{`Población: ${datos.fuentes.poblacion.fuente} (${datos.fuentes.poblacion.fecha})`}</p>
            )}
          </div>
        </>
      )}
    </div>
  );
}
