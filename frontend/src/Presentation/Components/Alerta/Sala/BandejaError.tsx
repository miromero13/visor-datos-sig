import { bandeja } from "./Bandeja/bandejaEstilos";

/** Inline error of a tab with «Reintentar» (design 01 `.inline-err`). */
export function BandejaError({ mensaje, onReintentar }: { mensaje: string; onReintentar: () => void }) {
  return (
    <div role="alert" className={`${bandeja.errorEnLinea} mx-3.5`}>
      <p>{mensaje}</p>
      <button type="button" className={bandeja.boton} onClick={onReintentar}>Reintentar</button>
    </div>
  );
}
