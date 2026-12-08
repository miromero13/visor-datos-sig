import { fireEvent, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { GoogleSessionGate } from "./GoogleSessionGate";
import { resetGoogleIdentityLoader } from "@/Infrastructure/Google/googleIdentity";
import { completeGsiLoad, resetGsi } from "@/test/googleIdentityMock";

const cuenta = { id: "c1", email: "ana@example.com", nombre: "Ana Pérez", roles: ["Ciudadano"], estado: "Activa", vinculadaLocal: false };
const json = (status: number, body: unknown) => new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });

afterEach(() => {
  resetGsi();
  resetGoogleIdentityLoader();
  vi.unstubAllGlobals();
  vi.unstubAllEnvs();
});

describe("GoogleSessionGate (rutas en el mapa público, D40)", () => {
  it("hides the route option without a session and shows it after signing in with Google", async () => {
    const fetchMock = vi.fn()
      .mockResolvedValueOnce(json(401, {}))
      .mockResolvedValueOnce(json(401, {}))
      .mockResolvedValueOnce(json(200, { data: { cuenta, accessToken: "a", refreshToken: "r" } }));
    vi.stubGlobal("fetch", fetchMock);
    render(<GoogleSessionGate clientId="web-client" motivo="para pedir rutas"><button>Pedir ruta</button></GoogleSessionGate>);

    expect(await screen.findByText("Ingresá con Google para pedir rutas.")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Pedir ruta" })).not.toBeInTheDocument();

    const google = completeGsiLoad();
    await screen.findByRole("button", { name: "Acceder con Google" });
    google.signIn("google-id-token");

    expect(await screen.findByText("Sesión iniciada como Ana Pérez")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Pedir ruta" })).toBeInTheDocument();
    const [url, init] = fetchMock.mock.calls[2];
    expect(url).toBe("/api/auth/google");
    expect(JSON.parse(init.body)).toEqual({ idToken: "google-id-token", rememberMe: false });
  });

  it("shows the API error when Google sign-in is rejected", async () => {
    vi.stubGlobal("fetch", vi.fn()
      .mockResolvedValueOnce(json(401, {}))
      .mockResolvedValueOnce(json(401, {}))
      .mockResolvedValueOnce(json(401, { detail: "Tu correo de Google no está verificado. Verificalo en tu cuenta de Google y volvé a intentar." })));
    render(<GoogleSessionGate clientId="web-client" motivo="para pedir rutas"><button>Pedir ruta</button></GoogleSessionGate>);
    await screen.findByText("Ingresá con Google para pedir rutas.");
    const google = completeGsiLoad();
    await screen.findByRole("button", { name: "Acceder con Google" });
    google.signIn("token");
    expect(await screen.findByRole("alert")).toHaveTextContent("Tu correo de Google no está verificado.");
    expect(screen.queryByRole("button", { name: "Pedir ruta" })).not.toBeInTheDocument();
  });

  it("keeps an existing session and lets the person sign out", async () => {
    const fetchMock = vi.fn().mockResolvedValueOnce(json(200, { data: { cuenta } })).mockResolvedValueOnce(new Response(null, { status: 204 }));
    vi.stubGlobal("fetch", fetchMock);
    render(<GoogleSessionGate clientId="web-client" motivo="para pedir rutas"><button>Pedir ruta</button></GoogleSessionGate>);
    expect(await screen.findByRole("button", { name: "Pedir ruta" })).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Cerrar sesión" }));
    expect(await screen.findByText("Ingresá con Google para pedir rutas.")).toBeInTheDocument();
    expect(fetchMock.mock.calls[1][0]).toBe("/api/auth/alerta/logout");
  });

  it("says Google sign-in is unavailable when no client ID is configured", async () => {
    vi.stubGlobal("fetch", vi.fn().mockResolvedValue(json(401, {})));
    vi.stubEnv("VITE_GOOGLE_CLIENT_ID", "");
    render(<GoogleSessionGate clientId={undefined} motivo="para pedir rutas"><button>Pedir ruta</button></GoogleSessionGate>);
    expect(await screen.findByText("El inicio de sesión con Google no está disponible por ahora.")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Pedir ruta" })).not.toBeInTheDocument();
  });
});
