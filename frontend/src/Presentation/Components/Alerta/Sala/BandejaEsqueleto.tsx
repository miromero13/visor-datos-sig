import { bandeja } from "./Bandeja/bandejaEstilos";

const BARRAS = ["mt-[18px] w-2/5", "", "w-[70%]", "h-16", "w-[55%]", "h-[34px]", "h-[34px]"];

/** Skeleton of the inbox while the first page loads (design 01 `.skel`); the shimmer stops with reduced motion. */
export function BandejaEsqueleto() {
  return (
    <div role="status" aria-busy="true" aria-label="Cargando reportes">
      {BARRAS.map((extra, i) => <div key={i} className={`${bandeja.esqueleto} ${extra}`} />)}
    </div>
  );
}
