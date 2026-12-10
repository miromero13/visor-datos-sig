import { CloudRain } from "lucide-react";
import { textoNivel } from "@/Application/Services/alertaClima";
import type { EstadoAlertaLluvia } from "@/Presentation/Hooks/useAlertaLluvia";
import { COLOR_NIVEL, estaActiva } from "./nivelLluvia";

/** Compact rain level of the public top bar: the level as the API gives it, amber only while an alert is active. */
export function AlertaLluviaCompacta({ estado }: { estado: EstadoAlertaLluvia }) {
  const { alerta, error } = estado;
  if (!alerta && !error) return null;
  const activa = estaActiva(alerta);
  return (
    <p
      data-alerta-activa={String(activa)}
      className={`m-0 inline-flex h-8 max-w-full items-center gap-2 rounded-full border px-3 text-xs font-medium ${
        activa ? "border-[var(--a-aviso)] text-[var(--a-tinta-aviso)]" : "border-[var(--a-borde-fuerte)] text-[var(--a-texto)]"
      }`}
    >
      <CloudRain size={14} aria-hidden="true" className="shrink-0" />
      {alerta && COLOR_NIVEL[alerta.nivel] && <span aria-hidden="true" className="size-2.5 shrink-0 rounded-full" style={{ background: COLOR_NIVEL[alerta.nivel] }} />}
      <span className="truncate">{alerta ? `Lluvia: ${textoNivel(alerta.nivel)}` : "Lluvia: sin datos ahora"}</span>
    </p>
  );
}
