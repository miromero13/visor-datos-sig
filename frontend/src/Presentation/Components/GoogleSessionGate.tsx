import type { ReactNode } from "react";
import { Button } from "@/Presentation/Components/ui/button";
import { GoogleSignInButton } from "@/Presentation/Components/GoogleSignInButton";
import { useCuentaAlerta } from "@/Presentation/Hooks/useCuentaAlerta";
import { googleClientId } from "@/Infrastructure/Google/googleIdentity";

interface GoogleSessionGateProps {
  /** What the session unlocks, e.g. "para pedir rutas". */
  motivo: string;
  clientId?: string;
  children: ReactNode;
}

/**
 * Shows `children` only with an Alerta Cruceña session (D40: on the public map, routes need Google; the map itself
 * does not). Without a session it offers Google sign-in.
 */
export function GoogleSessionGate({ motivo, clientId = googleClientId(), children }: GoogleSessionGateProps) {
  const { cuenta, loading, error, setError, signInGoogle, logout } = useCuentaAlerta();
  if (loading) return <p role="status" className="text-sm text-slate-500">Verificando sesión…</p>;
  if (cuenta)
    return (
      <div className="grid gap-3">
        <div className="flex items-center justify-between gap-3 text-sm text-slate-600">
          <span>Sesión iniciada como {cuenta.nombre ?? cuenta.email}</span>
          <Button type="button" variant="ghost" size="sm" onClick={() => void logout()}>Cerrar sesión</Button>
        </div>
        {children}
      </div>
    );
  return (
    <div className="grid gap-3">
      <p className="text-sm text-slate-700">Ingresá con Google {motivo}.</p>
      {clientId ? (
        <GoogleSignInButton clientId={clientId} onCredential={(credential) => void signInGoogle(credential)} onError={setError} />
      ) : (
        <p className="text-sm text-slate-500">El inicio de sesión con Google no está disponible por ahora.</p>
      )}
      {error && <p role="alert" className="text-sm text-red-700">{error}</p>}
    </div>
  );
}
