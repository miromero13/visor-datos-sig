import { useEffect, useRef } from "react";
import { googleClientId, loadGoogleIdentity } from "@/Infrastructure/Google/googleIdentity";

interface GoogleSignInButtonProps {
  /** OAuth web client ID; defaults to `VITE_GOOGLE_CLIENT_ID`. Without it nothing is rendered or loaded. */
  clientId?: string;
  onCredential(credential: string): void;
  onError?(message: string): void;
}

/** Google's own sign-in button (Google Identity Services); the GIS script loads only when this is shown. */
export function GoogleSignInButton({ clientId = googleClientId(), onCredential, onError }: GoogleSignInButtonProps) {
  const container = useRef<HTMLDivElement>(null);
  const handlers = useRef({ onCredential, onError });
  handlers.current = { onCredential, onError };

  useEffect(() => {
    if (!clientId) return;
    let active = true;
    loadGoogleIdentity()
      .then((id) => {
        if (!active || !container.current) return;
        id.initialize({
          client_id: clientId,
          callback: (response) => handlers.current.onCredential(response.credential),
          auto_select: false,
          cancel_on_tap_outside: true,
          context: "signin",
          ux_mode: "popup",
        });
        container.current.replaceChildren();
        id.renderButton(container.current, { type: "standard", theme: "outline", size: "large", text: "signin_with", shape: "pill", locale: "es-419" });
      })
      .catch(() => {
        if (active) handlers.current.onError?.("No pudimos cargar el inicio de sesión con Google. Revisá tu conexión y volvé a intentar.");
      });
    return () => { active = false; };
  }, [clientId]);

  if (!clientId) return null;
  return (
    <div className="grid gap-2">
      <p className="text-sm font-medium text-slate-700">Ingresá con Google</p>
      <div ref={container} data-testid="google-signin-button" className="min-h-10" />
    </div>
  );
}
