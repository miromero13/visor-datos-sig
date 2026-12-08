import { vi } from "vitest";
import { GOOGLE_GSI_SRC } from "@/Infrastructure/Google/googleIdentity";

export interface GoogleMock {
  initialize: ReturnType<typeof vi.fn>;
  renderButton: ReturnType<typeof vi.fn>;
  disableAutoSelect: ReturnType<typeof vi.fn>;
  /** Simulates Google calling back with an ID token after the person chooses an account. */
  signIn(credential: string): void;
}

/** The Google Identity Services script tags currently in the document. */
export function gsiScripts() {
  return Array.from(document.querySelectorAll<HTMLScriptElement>(`script[src="${GOOGLE_GSI_SRC}"]`));
}

/** Installs a fake `window.google.accounts.id` and fires the script's load event, as the real script would. */
export function completeGsiLoad(): GoogleMock {
  const initialize = vi.fn();
  const renderButton = vi.fn((element: HTMLElement) => {
    const button = document.createElement("div");
    button.setAttribute("role", "button");
    button.textContent = "Acceder con Google";
    element.appendChild(button);
  });
  const disableAutoSelect = vi.fn();
  (window as unknown as { google: unknown }).google = { accounts: { id: { initialize, renderButton, disableAutoSelect } } };
  for (const script of gsiScripts()) script.dispatchEvent(new Event("load"));
  return {
    initialize,
    renderButton,
    disableAutoSelect,
    signIn(credential: string) {
      const options = initialize.mock.calls.at(-1)?.[0] as { callback(response: { credential: string }): void };
      options.callback({ credential });
    },
  };
}

export function resetGsi() {
  for (const script of gsiScripts()) script.remove();
  delete (window as unknown as { google?: unknown }).google;
}
