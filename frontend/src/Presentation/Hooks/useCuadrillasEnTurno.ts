import { useCallback, useEffect, useMemo, useState } from "react";
import { estadoCuadrillaAhora, listarCuadrillasEnTurno, type CuadrillaEnTurno, type EstadoCuadrillaTurno } from "@/Application/Services/alertaCuadrillas";
import type { EventoOperacion } from "@/Infrastructure/Realtime/operacionHub";

/** How often «Sin conexión» is re-evaluated without a new event (C7: 120 s without a point). */
export const CUADRILLAS_RELOJ_MS = 15_000;

export interface CuadrillaEnTurnoAhora extends CuadrillaEnTurno { estadoAhora: EstadoCuadrillaTurno }

const ordenar = (a: CuadrillaEnTurno, b: CuadrillaEnTurno) =>
  (a.nombre ?? "").localeCompare(b.nombre ?? "", "es") || a.idCuenta.localeCompare(b.idCuenta);
const esCuadrilla = (v: unknown): v is CuadrillaEnTurno =>
  !!v && typeof v === "object" && typeof (v as CuadrillaEnTurno).idCuenta === "string" && typeof (v as CuadrillaEnTurno).lat === "number" && typeof (v as CuadrillaEnTurno).lon === "number";

/**
 * «Cuadrillas en turno» of the Sala (S30 C7, D1; T58): `GET /api/cuadrillas/en-turno` (Validador, Administrador), read
 * again on every `version`, then kept live with the hub (`aplicarEvento`): `PosicionCuadrillaActualizada` moves or adds a
 * crew, `TurnoCuadrillaTerminado` removes it. Only what the API sent; the state turns «Sin conexión» on the clock.
 */
export function useCuadrillasEnTurno({ activo, version }: { activo: boolean; version: number }) {
  const [lista, setLista] = useState<CuadrillaEnTurno[] | null>(null);
  const [error, setError] = useState("");
  const [ahora, setAhora] = useState(() => new Date());

  useEffect(() => {
    if (!activo) return;
    let vigente = true;
    listarCuadrillasEnTurno()
      .then((items) => { if (vigente) { setLista([...items].sort(ordenar)); setError(""); } })
      .catch((causa) => { if (vigente) setError(causa instanceof Error && causa.message ? causa.message : "No pudimos cargar las cuadrillas en turno."); });
    return () => { vigente = false; };
  }, [activo, version]);

  useEffect(() => {
    if (!activo) return;
    const reloj = window.setInterval(() => setAhora(new Date()), CUADRILLAS_RELOJ_MS);
    return () => window.clearInterval(reloj);
  }, [activo]);

  const aplicarEvento = useCallback((nombre: EventoOperacion, payload: unknown) => {
    if (nombre === "PosicionCuadrillaActualizada" && esCuadrilla(payload)) {
      setLista((previas) => [...(previas ?? []).filter((c) => c.idCuenta !== payload.idCuenta), payload].sort(ordenar));
      setAhora(new Date());
    } else if (nombre === "TurnoCuadrillaTerminado") {
      const id = (payload as { idCuenta?: unknown } | null)?.idCuenta;
      if (typeof id === "string") setLista((previas) => previas && previas.filter((c) => c.idCuenta !== id));
    }
  }, []);

  const cuadrillas = useMemo<CuadrillaEnTurnoAhora[] | null>(
    () => (activo && lista ? lista.map((c) => ({ ...c, estadoAhora: estadoCuadrillaAhora(c, ahora) })) : null),
    [activo, lista, ahora],
  );

  return { cuadrillas, error, aplicarEvento };
}
