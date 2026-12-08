import { render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { GoogleSignInButton } from "./GoogleSignInButton";
import { resetGoogleIdentityLoader } from "@/Infrastructure/Google/googleIdentity";
import { completeGsiLoad, gsiScripts, resetGsi } from "@/test/googleIdentityMock";

afterEach(() => {
  resetGsi();
  resetGoogleIdentityLoader();
  vi.unstubAllEnvs();
});

describe("GoogleSignInButton", () => {
  it("renders nothing and loads no Google script without a client ID", () => {
    vi.stubEnv("VITE_GOOGLE_CLIENT_ID", "");
    const { container } = render(<GoogleSignInButton clientId={undefined} onCredential={vi.fn()} />);
    expect(container).toBeEmptyDOMElement();
    expect(gsiScripts()).toHaveLength(0);
  });

  it("loads Google Identity Services, renders Google's button and hands over the credential", async () => {
    const onCredential = vi.fn();
    render(<GoogleSignInButton clientId="web-client.apps.googleusercontent.com" onCredential={onCredential} />);
    expect(screen.getByText("Ingresá con Google")).toBeInTheDocument();
    expect(gsiScripts()).toHaveLength(1);

    const google = completeGsiLoad();
    expect(await screen.findByRole("button", { name: "Acceder con Google" })).toBeInTheDocument();
    expect(google.initialize).toHaveBeenCalledWith(expect.objectContaining({ client_id: "web-client.apps.googleusercontent.com", auto_select: false }));
    expect(google.renderButton).toHaveBeenCalledWith(screen.getByTestId("google-signin-button"), expect.objectContaining({ locale: "es-419" }));

    google.signIn("google-id-token");
    expect(onCredential).toHaveBeenCalledWith("google-id-token");
  });

  it("reports when the Google script fails to load", async () => {
    const onError = vi.fn();
    render(<GoogleSignInButton clientId="web-client" onCredential={vi.fn()} onError={onError} />);
    gsiScripts()[0].dispatchEvent(new Event("error"));
    await vi.waitFor(() => expect(onError).toHaveBeenCalledWith("No pudimos cargar el inicio de sesión con Google. Revisá tu conexión y volvé a intentar."));
  });
});
