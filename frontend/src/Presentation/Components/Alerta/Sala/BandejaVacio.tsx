import { bandeja } from "./Bandeja/bandejaEstilos";

interface BandejaVacioProps {
  titulo: string;
  texto: string;
  accion?: { etiqueta: string; onClick: () => void };
}

/** Empty state of a tab of the inbox (design 01 `.empty`). */
export function BandejaVacio({ titulo, texto, accion }: BandejaVacioProps) {
  return (
    <div className={bandeja.vacio}>
      <h3>{titulo}</h3>
      <p>{texto}</p>
      {accion && <button type="button" className={bandeja.boton} onClick={accion.onClick}>{accion.etiqueta}</button>}
    </div>
  );
}
