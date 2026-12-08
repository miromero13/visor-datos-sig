import { useCallback, useEffect, useState } from "react";
import { eliminarCuentaAlerta, getCuentaAlerta, logoutAlerta, signInLocalAlerta, signInWithGoogle, vincularCuentaLocal, type CuentaAlerta } from "@/Application/Services/alertaAuth";

/** Session of an Alerta Cruceña account in the web (independent from the water-module session). */
export function useCuentaAlerta() {
  const [cuenta, setCuenta] = useState<CuentaAlerta | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState("");

  useEffect(() => {
    let active = true;
    getCuentaAlerta()
      .then((current) => { if (active) setCuenta(current); })
      .catch(() => { if (active) setCuenta(null); })
      .finally(() => { if (active) setLoading(false); });
    return () => { active = false; };
  }, []);

  const run = useCallback(async (action: () => Promise<CuentaAlerta | null>) => {
    setError("");
    try {
      setCuenta(await action());
      return true;
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : "No se pudo completar la solicitud. Intentá nuevamente.");
      return false;
    }
  }, []);

  return {
    cuenta,
    loading,
    error,
    setError,
    signInGoogle: (credential: string) => run(() => signInWithGoogle(credential)),
    signInLocal: (login: string, password: string, rememberMe = false) => run(() => signInLocalAlerta(login, password, rememberMe)),
    vincularLocal: (login: string, password: string) => run(() => vincularCuentaLocal(login, password)),
    logout: () => run(async () => { await logoutAlerta(); window.google?.accounts?.id?.disableAutoSelect(); return null; }),
    eliminar: () => run(async () => { await eliminarCuentaAlerta(); return null; }),
  };
}
