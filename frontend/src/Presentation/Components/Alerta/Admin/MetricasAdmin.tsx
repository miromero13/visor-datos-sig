import { useEffect, useState } from "react";
import { obtenerMetricas, type MedidaHoras, type Metricas } from "@/Application/Services/alertaAdmin";
import { sala } from "@/Presentation/Components/Alerta/Sala/salaStyles";
import { ConteosMetricas as Conteos } from "./ConteosMetricas";

const PERIODOS = [7, 30, 90, 365] as const;
const horas = (valor: number) => `${valor.toLocaleString("es-BO", { maximumFractionDigits: 1 })} h`;
const medida = (m: MedidaHoras) =>
  m.muestras === 0 || m.p50 === null || m.p90 === null ? "Sin datos" : `p50 ${horas(m.p50)} · p90 ${horas(m.p90)} (n = ${m.muestras})`;

/**
 * «Métricas» of the administration (`GET /api/admin/metricas`; T35, D37, D41, PT-46, PT-49): operational counts from our
 * own data (incidents by state, category and type; routes requested; crew orders) and the observed hours until a report is
 * validated, derived or resolved per type, to recalibrate the default durations. No personal data, no third-party
 * analytics. Without data it says so; it never fills in figures.
 */
export function MetricasAdmin() {
  const [dias, setDias] = useState<number>(30);
  const [datos, setDatos] = useState<Metricas | null>(null);
  const [error, setError] = useState("");

  useEffect(() => {
    let vigente = true;
    const hasta = new Date();
    const desde = new Date(hasta.getTime() - dias * 24 * 60 * 60 * 1000);
    setError("");
    setDatos(null);
    obtenerMetricas({ desde: desde.toISOString(), hasta: hasta.toISOString() })
      .then((m) => { if (vigente) setDatos(m); })
      .catch((cause) => { if (vigente) setError(cause instanceof Error ? cause.message : "No pudimos cargar las métricas."); });
    return () => { vigente = false; };
  }, [dias]);

  return (
    <div className="grid gap-4">
      <h2 className="m-0 text-lg font-semibold">Métricas</h2>
      <p className={`m-0 text-sm ${sala.muted}`}>
        Métricas operativas calculadas con datos propios, sin datos personales ni analítica de terceros. p50 es la mediana; p90
        quiere decir que 9 de cada 10 reportes tardaron eso o menos. Usá el tiempo hasta resolver de cada tipo para recalibrar su
        vigencia por defecto en «Tipos de incidente».
      </p>
      <label className="grid max-w-xs gap-1 text-sm" htmlFor="metricas-periodo">
        <span className="text-xs">Período</span>
        <select id="metricas-periodo" className={sala.control} value={dias} onChange={(event) => setDias(Number(event.target.value))}>
          {PERIODOS.map((d) => <option key={d} value={d}>{`Últimos ${d} días`}</option>)}
        </select>
      </label>
      {error && <p role="alert" className={sala.error}>{error}</p>}
      {!datos && !error && <p role="status" className={`m-0 text-sm ${sala.muted}`}>Cargando métricas…</p>}
      {datos && (
        <>
          <section aria-labelledby="metricas-incidentes" className={`${sala.panel} grid gap-2 p-3`}>
            <h3 id="metricas-incidentes" className={`${sala.label} m-0`}>Incidentes</h3>
            <p className="m-0 text-sm">{`Incidentes reportados en el período: ${datos.incidentes.total}`}</p>
            <Conteos titulo="Incidentes por estado" valores={Object.entries(datos.incidentes.porEstado)} />
            <Conteos titulo="Incidentes por categoría" valores={datos.incidentes.porCategoria.map((c) => [c.nombre, c.cantidad])} />
            <div className="overflow-x-auto">
              <table aria-label="Tiempo observado por tipo" className="w-full text-left text-sm">
                <thead>
                  <tr className={sala.muted}>
                    <th scope="col" className="py-1 pr-3 font-medium">Tipo</th>
                    <th scope="col" className="py-1 pr-3 font-medium">Reportes</th>
                    <th scope="col" className="py-1 pr-3 font-medium">Vigencia por defecto</th>
                    <th scope="col" className="py-1 pr-3 font-medium">Hasta validar</th>
                    <th scope="col" className="py-1 pr-3 font-medium">Hasta derivar</th>
                    <th scope="col" className="py-1 pr-3 font-medium">Hasta resolver</th>
                  </tr>
                </thead>
                <tbody>
                  {datos.incidentes.porTipo.map((t) => (
                    <tr key={t.idTipo} className="border-t border-white/10">
                      <td className="py-1 pr-3">{t.nombre}</td>
                      <td className="py-1 pr-3">{t.cantidad}</td>
                      <td className="py-1 pr-3">{horas(t.vigenciaPorDefectoHoras)}</td>
                      <td className="py-1 pr-3">{medida(t.horasHastaValidar)}</td>
                      <td className="py-1 pr-3">{medida(t.horasHastaDerivar)}</td>
                      <td className="py-1 pr-3">{medida(t.horasHastaResolver)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </section>
          <section aria-labelledby="metricas-rutas" className={`${sala.panel} grid gap-2 p-3`}>
            <h3 id="metricas-rutas" className={`${sala.label} m-0`}>Rutas</h3>
            <p className="m-0 text-sm">{`Rutas pedidas en el período: ${datos.rutas.total}`}</p>
            {datos.rutas.items.length === 0
              ? <p className={`m-0 text-sm ${sala.muted}`}>No se pidieron rutas en el período.</p>
              : <Conteos titulo="Rutas pedidas" valores={datos.rutas.items.map((r) => [`${r.canal} · ${r.motor} · ${r.resultado}`, r.cantidad])} />}
          </section>
          <section aria-labelledby="metricas-ordenes" className={`${sala.panel} grid gap-2 p-3`}>
            <h3 id="metricas-ordenes" className={`${sala.label} m-0`}>Órdenes de cuadrilla</h3>
            <p className="m-0 text-sm">{`Órdenes de cuadrilla asignadas en el período: ${datos.ordenesCuadrilla.total}`}</p>
            <Conteos titulo="Órdenes por estado" valores={Object.entries(datos.ordenesCuadrilla.porEstado)} />
            <Conteos titulo="Órdenes por tipo" valores={Object.entries(datos.ordenesCuadrilla.porTipo)} />
          </section>
        </>
      )}
    </div>
  );
}
