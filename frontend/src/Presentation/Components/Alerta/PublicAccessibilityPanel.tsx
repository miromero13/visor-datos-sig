import { useEffect, useState } from "react";
import type { Map as GLMap } from "maplibre-gl";
import {
  getAccesibilidadPublica,
  getTiposServicioPublicos,
  type RespuestaAccesibilidad,
  type TipoServicioCatalogoApi,
} from "@/Application/Services/alertaAnalisis";
import type { TipoServicio } from "@/Application/Services/serviciosEmergencia";
import { dibujarAccesibilidadHexagonos, type ModoAccesibilidad } from "@/Infrastructure/Maps/analisisLayers";
import { formatoEntero, formatoFechaHora } from "./Mesa/mesaFormato";

interface Props {
  map: GLMap | null;
  styleVersion: number;
}

const TIPOS_ACC_FALLBACK: Array<{ codigo: TipoServicio; nombre: string }> = [
  { codigo: "Hospital", nombre: "Hospitales" },
  { codigo: "Bomberos", nombre: "Bomberos" },
];

/**
 * Public read-only accessibility layer (D8, E9.1, V26) over `GET /api/public/accesibilidad` (no session required).
 * Lazy-loaded from `AlertaMapPage` when the visitor turns the layer on.
 */
export default function PublicAccessibilityPanel({ map, styleVersion }: Props) {
  const [tiposAcc, setTiposAcc] = useState<Array<{ codigo: TipoServicio; nombre: string }>>(TIPOS_ACC_FALLBACK);
  const [servicio, setServicio] = useState<TipoServicio>("Hospital");
  const [modo, setModo] = useState<ModoAccesibilidad>("minutos");
  const [datos, setDatos] = useState<RespuestaAccesibilidad | null>(null);
  const [cargando, setCargando] = useState(false);
  const [error, setError] = useState("");

  useEffect(() => {
    const controller = new AbortController();
    getTiposServicioPublicos(controller.signal)
      .then((items: TipoServicioCatalogoApi[]) => {
        if (controller.signal.aborted) return;
        const accesibles = items.filter((t) => t.activo && t.enAccesibilidad).map((t) => ({ codigo: t.codigo, nombre: t.nombre }));
        if (accesibles.length > 0) setTiposAcc(accesibles);
      })
      .catch(() => { /* keep fallback */ });
    return () => controller.abort();
  }, []);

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

  const muted = "text-[var(--a-tenue)]";
  const pill = (activa: boolean) =>
    `rounded-lg border px-2.5 py-1 text-xs font-medium ${
      activa
        ? "border-[var(--a-acento)] bg-[var(--a-acento)] text-[var(--a-tinta-acento)]"
        : "border-[var(--a-borde-fuerte)] bg-[var(--a-control)] text-[var(--a-texto)] hover:bg-[var(--a-hover)]"
    }`;

  const celdas = datos?.resumen?.celdas ?? datos?.hexagonos.features.length ?? 0;
  const sinRuta = datos?.resumen?.celdasSinRuta ?? datos?.hexagonos.features.filter((f) => f.properties.costoMs === null).length ?? 0;

  return (
    <div className="grid gap-2 rounded-xl border border-[var(--a-borde)] bg-[var(--a-panel)] p-3 text-xs text-[var(--a-texto)]">
      <div className="flex flex-wrap gap-1.5" role="group" aria-label="Tipo de servicio">
        {tiposAcc.map((tipo) => (
          <button key={tipo.codigo} type="button" aria-pressed={servicio === tipo.codigo} className={pill(servicio === tipo.codigo)} onClick={() => setServicio(tipo.codigo)}>
            {tipo.nombre}
          </button>
        ))}
        <button type="button" aria-pressed={modo === "minutos"} className={pill(modo === "minutos")} onClick={() => setModo("minutos")}>Minutos</button>
        <button type="button" aria-pressed={modo === "diferencia"} className={pill(modo === "diferencia")} onClick={() => setModo("diferencia")}>Diferencia vs base</button>
      </div>

      {cargando && <p role="status" className={`m-0 ${muted}`}>Cargando accesibilidad…</p>}
      {error && <p role="alert" className="m-0 text-[var(--a-tinta-peligro)]">{error}</p>}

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
          <div className={`grid gap-0.5 border-t border-[var(--a-borde)] pt-1.5 text-[11px] ${muted}`}>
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
