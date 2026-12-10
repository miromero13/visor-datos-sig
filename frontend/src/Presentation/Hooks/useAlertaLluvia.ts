import { useEffect, useState } from "react";
import { getAlertaLluvia, type AlertaLluvia } from "@/Application/Services/alertaClima";

export interface EstadoAlertaLluvia { alerta: AlertaLluvia | null; error: string }

/** One read of `GET /api/public/clima/alerta` shared by the full notice and its compact form in the top bar. */
export function useAlertaLluvia(): EstadoAlertaLluvia {
  const [alerta, setAlerta] = useState<AlertaLluvia | null>(null);
  const [error, setError] = useState("");

  useEffect(() => {
    const controller = new AbortController();
    getAlertaLluvia(controller.signal)
      .then((data) => { setAlerta(data); setError(""); })
      .catch((cause) => { if (!controller.signal.aborted) setError(cause instanceof Error ? cause.message : "No pudimos cargar la alerta de lluvia."); });
    return () => controller.abort();
  }, []);

  return { alerta, error };
}
