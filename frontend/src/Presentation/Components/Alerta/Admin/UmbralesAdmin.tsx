import { useEffect, useState, type FormEvent } from "react";
import {
  NIVELES_CALIBRABLES, guardarUmbrales, obtenerUmbrales, sondearAhora, textoNivel, type CambioUmbral, type UmbralesLluvia,
} from "@/Application/Services/alertaClima";
import { sala } from "@/Presentation/Components/Alerta/Sala/salaStyles";

type Campos = Record<string, { umbralMm: string; ventanaHoras: string; fuente: string; fechaCalibracion: string }>;

const campos = (datos: UmbralesLluvia): Campos =>
  Object.fromEntries(NIVELES_CALIBRABLES.map((nivel) => {
    const u = datos.umbrales.find((item) => item.nivel === nivel);
    return [nivel, { umbralMm: u?.umbralMm == null ? "" : String(u.umbralMm), ventanaHoras: String(u?.ventanaHoras ?? 24), fuente: u?.fuente ?? "", fechaCalibracion: u?.fechaCalibracion ?? "" }];
  }));

/**
 * «Umbrales de lluvia» of the administration (T34, E9.4, D8): the thresholds per level (`GET/PUT /api/admin/clima/umbrales`)
 * and an on-demand Open-Meteo reading (`POST /api/admin/clima/sondear`). They start empty: a threshold needs its historical
 * source, and the API's validation messages are shown as returned. An empty threshold leaves that level uncalibrated.
 */
export function UmbralesAdmin() {
  const [datos, setDatos] = useState<UmbralesLluvia | null>(null);
  const [valores, setValores] = useState<Campos | null>(null);
  const [errorCarga, setErrorCarga] = useState("");
  const [error, setError] = useState("");
  const [aviso, setAviso] = useState("");
  const [pending, setPending] = useState<"guardar" | "sondear" | null>(null);
  const [lectura, setLectura] = useState("");
  const [errorLectura, setErrorLectura] = useState("");

  useEffect(() => {
    let activo = true;
    obtenerUmbrales()
      .then((resultado) => { if (activo) { setDatos(resultado); setValores(campos(resultado)); } })
      .catch((cause) => { if (activo) setErrorCarga(cause instanceof Error ? cause.message : "No pudimos cargar los umbrales."); });
    return () => { activo = false; };
  }, []);

  const cambiar = (nivel: string, campo: keyof Campos[string], valor: string) =>
    setValores((previos) => previos && { ...previos, [nivel]: { ...previos[nivel], [campo]: valor } });

  async function guardar(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!valores) return;
    setPending("guardar");
    setError("");
    setAviso("");
    const umbrales: CambioUmbral[] = NIVELES_CALIBRABLES.map((nivel) => {
      const v = valores[nivel];
      return {
        nivel,
        umbralMm: v.umbralMm.trim() ? Number(v.umbralMm) : null,
        ventanaHoras: Number(v.ventanaHoras),
        fuente: v.fuente.trim() ? v.fuente.trim() : null,
        fechaCalibracion: v.fechaCalibracion || null,
      };
    });
    try {
      const resultado = await guardarUmbrales(umbrales);
      setDatos(resultado);
      setValores(campos(resultado));
      setAviso("Umbrales guardados.");
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : "No pudimos guardar los umbrales.");
    } finally {
      setPending(null);
    }
  }

  async function sondear() {
    setPending("sondear");
    setLectura("");
    setErrorLectura("");
    try {
      const alerta = await sondearAhora();
      setLectura(`Lectura nueva: ${textoNivel(alerta.nivel)}. ${alerta.mensaje}`);
    } catch (cause) {
      setErrorLectura(cause instanceof Error ? cause.message : "No se pudo consultar Open-Meteo.");
    } finally {
      setPending(null);
    }
  }

  return (
    <div className="grid gap-3">
      <h2 className="m-0 text-lg font-semibold">Umbrales de lluvia</h2>
      <p className={`m-0 text-sm ${sala.muted}`}>
        La alerta usa la precipitación de Open-Meteo y solo aplica a anegamientos (Agua y drenaje). Cada umbral necesita la fuente
        histórica con la que lo calibraste; dejá vacío el umbral de un nivel para que quede sin calibrar. Van en orden creciente:
        Amarilla, Naranja, Roja.
      </p>
      {errorCarga && <p role="alert" className={sala.error}>{errorCarga}</p>}
      {!datos && !errorCarga && <p role="status" className={`m-0 text-sm ${sala.muted}`}>Cargando umbrales…</p>}
      {datos && (
        <p className="m-0 text-sm">
          {datos.calibrado
            ? "Hay umbrales calibrados: la alerta se calcula con ellos en cada lectura de Open-Meteo."
            : "Ningún umbral está calibrado: la alerta pública queda en «Sin umbral calibrado» y no se envían avisos."}
        </p>
      )}
      <p role="status" aria-live="polite" className="m-0 text-sm text-[#5fd4e6] empty:hidden">{aviso}</p>
      {valores && (
        <form aria-label="Umbrales de lluvia" className="grid gap-3" onSubmit={(event) => void guardar(event)}>
          {NIVELES_CALIBRABLES.map((nivel) => {
            const id = `umbral-${nivel}`;
            const v = valores[nivel];
            return (
              <fieldset key={nivel} className={`${sala.panel} m-0 grid gap-2 p-3 text-sm sm:grid-cols-2`}>
                <legend className="px-1 font-semibold">{nivel}</legend>
                <label className="grid gap-1" htmlFor={`${id}-mm`}>
                  <span className="text-xs">Umbral (mm)</span>
                  <input id={`${id}-mm`} type="number" inputMode="decimal" step="0.01" className={sala.control} value={v.umbralMm} onChange={(event) => cambiar(nivel, "umbralMm", event.target.value)} />
                </label>
                <label className="grid gap-1" htmlFor={`${id}-ventana`}>
                  <span className="text-xs">Ventana (horas)</span>
                  <input id={`${id}-ventana`} type="number" inputMode="numeric" step={1} className={sala.control} value={v.ventanaHoras} onChange={(event) => cambiar(nivel, "ventanaHoras", event.target.value)} />
                </label>
                <label className="grid gap-1" htmlFor={`${id}-fuente`}>
                  <span className="text-xs">Fuente histórica</span>
                  <input id={`${id}-fuente`} className={sala.control} value={v.fuente} onChange={(event) => cambiar(nivel, "fuente", event.target.value)} />
                </label>
                <label className="grid gap-1" htmlFor={`${id}-fecha`}>
                  <span className="text-xs">Fecha de calibración</span>
                  <input id={`${id}-fecha`} type="date" className={sala.control} value={v.fechaCalibracion} onChange={(event) => cambiar(nivel, "fechaCalibracion", event.target.value)} />
                </label>
              </fieldset>
            );
          })}
          {error && <p role="alert" className={sala.error}>{error}</p>}
          <button type="submit" className={`${sala.primary} w-fit`} disabled={pending !== null}>{pending === "guardar" ? "Guardando…" : "Guardar umbrales"}</button>
        </form>
      )}
      <div className={`${sala.panel} grid gap-2 p-3 text-sm`}>
        <h3 className={`${sala.label} m-0`}>Lectura de Open-Meteo</h3>
        <p className={`m-0 text-xs ${sala.muted}`}>Pedí una lectura nueva sin esperar el sondeo programado; por ejemplo, después de calibrar los umbrales.</p>
        <button type="button" className={`${sala.secondary} w-fit`} disabled={pending !== null} onClick={() => void sondear()}>{pending === "sondear" ? "Consultando…" : "Consultar Open-Meteo ahora"}</button>
        <p role="status" aria-live="polite" className="m-0 text-sm empty:hidden">{lectura}</p>
        {errorLectura && <p role="alert" className={sala.error}>{errorLectura}</p>}
      </div>
    </div>
  );
}
