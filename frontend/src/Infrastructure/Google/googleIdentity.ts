/** Google Identity Services (GIS) for the web sign-in of Alerta Cruceña (plan §5.3, D40). */
export const GOOGLE_GSI_SRC = "https://accounts.google.com/gsi/client";

export interface GoogleCredentialResponse { credential: string }

export interface GoogleAccountsId {
  initialize(options: {
    client_id: string;
    callback(response: GoogleCredentialResponse): void;
    auto_select?: boolean;
    cancel_on_tap_outside?: boolean;
    context?: "signin" | "signup" | "use";
    ux_mode?: "popup" | "redirect";
  }): void;
  renderButton(parent: HTMLElement, options: { type?: "standard" | "icon"; theme?: "outline" | "filled_blue" | "filled_black"; size?: "large" | "medium" | "small"; text?: "signin_with" | "signup_with" | "continue_with" | "signin"; shape?: "rectangular" | "pill"; locale?: string; width?: number }): void;
  disableAutoSelect(): void;
}

declare global {
  interface Window { google?: { accounts?: { id?: GoogleAccountsId } } }
}

/** OAuth web client ID from `VITE_GOOGLE_CLIENT_ID` (build time). Without it the web shows no Google sign-in. */
export function googleClientId(): string | undefined {
  return import.meta.env.VITE_GOOGLE_CLIENT_ID?.trim() || undefined;
}

let loading: Promise<GoogleAccountsId> | null = null;

/** Loads the GIS script once (only when a sign-in is shown) and resolves with `google.accounts.id`. */
export function loadGoogleIdentity(): Promise<GoogleAccountsId> {
  const ready = window.google?.accounts?.id;
  if (ready) return Promise.resolve(ready);
  if (loading) return loading;
  loading = new Promise<GoogleAccountsId>((resolve, reject) => {
    const script = document.createElement("script");
    script.src = GOOGLE_GSI_SRC;
    script.async = true;
    script.defer = true;
    script.addEventListener("load", () => {
      const id = window.google?.accounts?.id;
      if (id) resolve(id);
      else fail();
    });
    script.addEventListener("error", fail);
    function fail() {
      script.remove();
      loading = null;
      reject(new Error("No pudimos cargar el inicio de sesión con Google."));
    }
    document.head.appendChild(script);
  });
  return loading;
}

/** Test support: forget a previous load. */
export function resetGoogleIdentityLoader() { loading = null; }
