import { useState } from "react";
import { fusionar, type ParDuplicado } from "@/Application/Services/alertaEquipo";
import { BandejaError } from "./BandejaError";
import { BandejaEsqueleto } from "./BandejaEsqueleto";
import { BandejaVacio } from "./BandejaVacio";
import { bandeja } from "./Bandeja/bandejaEstilos";
import type { EnvioDemorado } from "@/Presentation/Hooks/useEnvioDemorado";

interface BandejaDuplicadosProps {
  /** Pairs of `GET /api/incidentes/duplicados` (C3); null while loading. */
  pares: ParDuplicado[] | null;
  error: string;
  onReintentar: () => void;
  onHecho: (mensaje: string) => void;
  /** Delayed send (D2, T58): «Fusionar» goes to the Sala behind the 8 s «Deshacer» notice. Without it, it is sent at once. */
  onProgramar?: (envio: EnvioDemorado) => void;
}

/**
 * «Duplicados» tab (design 01): pending pairs within 400 m and 60 min, as the API groups them (`a` is the newer report,
 * `b` the earlier one), with «Fusionar»: the newer joins the earlier, as the fusion suggestion of the detail does. The
 * grouping is described as it is, by distance and time.
 */
export function BandejaDuplicados({ pares, error, onReintentar, onHecho, onProgramar }: BandejaDuplicadosProps) {
  const [enCurso, setEnCurso] = useState<string | null>(null);
  const [errorFusion, setErrorFusion] = useState("");

  async function fusionarPar({ a, b }: ParDuplicado) {
    const hecho = `Incidente ${a.codigoSeguimiento} fusionado con ${b.codigoSeguimiento}.`;
    if (onProgramar) {
      setErrorFusion("");
      onProgramar({
        idIncidente: a.id, codigo: a.codigoSeguimiento, accion: "fusionar", hecho,
        aviso: `${a.codigoSeguimiento} fusionado con ${b.codigoSeguimiento}. Se envía en 8 s.`,
        enviar: (opciones) => fusionar(a.id, b.id, opciones),
      });
      return;
    }
    setEnCurso(a.id);
    setErrorFusion("");
    try {
      await fusionar(a.id, b.id);
      onHecho(hecho);
    } catch (cause) {
      setErrorFusion(cause instanceof Error && cause.message ? cause.message : "No pudimos fusionar los reportes.");
    } finally {
      setEnCurso(null);
    }
  }

  if (error && !pares) return <BandejaError mensaje={error} onReintentar={onReintentar} />;
  if (!pares) return <BandejaEsqueleto />;
  if (pares.length === 0) return <BandejaVacio titulo="Sin duplicados sugeridos" texto="La agrupación compara reportes a menos de 400 m y 60 min entre sí." />;

  return (
    <>
      {errorFusion && <BandejaError mensaje={errorFusion} onReintentar={onReintentar} />}
      <ul aria-label="Duplicados sugeridos" className="m-0 list-none p-0">
        {pares.map((par) => {
          const { a, b } = par;
          return (
            <li key={`${a.id}-${b.id}`} aria-label={`${a.codigoSeguimiento} y ${b.codigoSeguimiento}`} className={bandeja.filaValidada}>
              <div>
                <span className={bandeja.codigo}>{a.codigoSeguimiento}</span> y <span className={bandeja.codigo}>{b.codigoSeguimiento}</span>
              </div>
              <button
                type="button"
                aria-label={`Fusionar ${a.codigoSeguimiento} en ${b.codigoSeguimiento}`}
                className={`${bandeja.boton} row-span-2 h-8 self-center`}
                aria-busy={enCurso === a.id}
                disabled={enCurso !== null}
                onClick={() => void fusionarPar(par)}
              >
                Fusionar
              </button>
              <div className={bandeja.meta}>{`${a.tipo ?? "Reporte"} · a ${Math.round(par.distanciaM)} m · ${Math.round(par.minutosDiferencia)} min de diferencia`}</div>
            </li>
          );
        })}
      </ul>
    </>
  );
}
