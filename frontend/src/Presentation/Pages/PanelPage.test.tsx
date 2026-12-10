import { fireEvent, render, screen } from "@testing-library/react";
import { MemoryRouter } from "react-router-dom";
import { afterEach, describe, expect, it, vi } from "vitest";
import { PanelPage } from "./PanelPage";
import { resetGoogleIdentityLoader } from "@/Infrastructure/Google/googleIdentity";
import { completeGsiLoad, gsiScripts, resetGsi } from "@/test/googleIdentityMock";
import { CLAVE_TEMA } from "@/Presentation/Hooks/useTemaAlerta";

// The Sala de situación has its own tests (SalaDeSituacion.test.tsx); here it only hosts the account box.
vi.mock("@/Presentation/Components/Alerta/Sala/SalaDeSituacion", () => ({
  SalaDeSituacion: ({ children }: { children: React.ReactNode }) => <div data-testid="sala">{children}</div>,
}));

// Map warm-up (T41d): spied so the session-check fetch sequences below stay untouched.
const precargarMapa = vi.hoisted(() => vi.fn(async (_theme?: string) => undefined));
vi.mock("@/Infrastructure/Maps/mapServer", async (importOriginal) => ({
  ...(await importOriginal<typeof import("@/Infrastructure/Maps/mapServer")>()),
  precargarMapa,
}));

const validador = { id: "c1", email: "luis@example.com", nombre: "Luis", roles: ["Ciudadano", "Validador"], estado: "Activa", vinculadaLocal: false };
const json = (status: number, body: unknown) => new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });

function renderPanel(options: { withGoogle: boolean } = { withGoogle: true }) {
  render(<MemoryRouter><PanelPage googleClientId={options.withGoogle ? "web-client" : undefined} /></MemoryRouter>);
}

afterEach(() => {
  window.localStorage.clear();
  resetGsi();
  resetGoogleIdentityLoader();
  vi.unstubAllGlobals();
  vi.unstubAllEnvs();
});

describe("PanelPage (/panel)", () => {
  it("warms up the dark map-server style while the session check is still running", async () => {
    precargarMapa.mockClear();
    window.localStorage.setItem(CLAVE_TEMA, "dark");
    let resolveSession: (response: Response) => void = () => undefined;
    vi.stubGlobal("fetch", vi.fn(() => new Promise<Response>((resolve) => { resolveSession = resolve; })));
    renderPanel({ withGoogle: false });

    expect(screen.getByRole("status")).toHaveTextContent("Verificando sesión…");
    expect(precargarMapa).toHaveBeenCalledTimes(1);
    expect(precargarMapa).toHaveBeenCalledWith("dark");
    resolveSession(json(200, { data: { cuenta: validador } }));
    expect(await screen.findByTestId("sala")).toBeInTheDocument();
    expect(precargarMapa).toHaveBeenCalledTimes(1);
  });

  it("warms up the bright map-server style in light mode while the session check is still running (T43d, S18)", async () => {
    precargarMapa.mockClear();
    window.localStorage.setItem(CLAVE_TEMA, "light");
    let resolveSession: (response: Response) => void = () => undefined;
    vi.stubGlobal("fetch", vi.fn(() => new Promise<Response>((resolve) => { resolveSession = resolve; })));
    renderPanel({ withGoogle: false });

    expect(screen.getByRole("status")).toHaveTextContent("Verificando sesión…");
    expect(precargarMapa).toHaveBeenCalledTimes(1);
    expect(precargarMapa).toHaveBeenCalledWith("bright");
    resolveSession(json(200, { data: { cuenta: validador } }));
    expect(await screen.findByTestId("sala")).toBeInTheDocument();
    expect(precargarMapa).toHaveBeenCalledTimes(1);
  });

  it("shows the login in the saved light theme and switches it to dark (T43d, S18)", async () => {
    precargarMapa.mockClear();
    window.localStorage.setItem(CLAVE_TEMA, "light");
    vi.stubGlobal("fetch", vi.fn().mockResolvedValueOnce(json(401, {})).mockResolvedValueOnce(json(401, {})));
    renderPanel({ withGoogle: false });

    expect(await screen.findByRole("button", { name: "Ingresar con cuenta local" })).toBeInTheDocument();
    const raiz = screen.getByRole("main");
    expect(raiz.style.getPropertyValue("--a-texto")).toBe("#0f172a");
    expect(raiz.style.colorScheme).toBe("light");
    fireEvent.click(screen.getByRole("button", { name: "Cambiar a modo oscuro" }));

    expect(screen.getByRole("button", { name: "Cambiar a modo claro" })).toBeInTheDocument();
    expect(screen.getByRole("main").style.getPropertyValue("--a-texto")).toBe("#e7edf3");
    expect(screen.getByRole("main").style.colorScheme).toBe("dark");
    expect(window.localStorage.getItem(CLAVE_TEMA)).toBe("dark");
    expect(precargarMapa).toHaveBeenLastCalledWith("dark");
  });

  it("offers Google and the local team account and signs in with the local account", async () => {
    const fetchMock = vi.fn()
      .mockResolvedValueOnce(json(401, {}))
      .mockResolvedValueOnce(json(401, {}))
      .mockResolvedValueOnce(json(200, { data: { cuenta: { ...validador, vinculadaLocal: true } } }));
    vi.stubGlobal("fetch", fetchMock);
    renderPanel();

    expect(await screen.findByText("Ingresá con Google")).toBeInTheDocument();
    expect(gsiScripts()).toHaveLength(1);
    fireEvent.change(screen.getByLabelText("Usuario"), { target: { value: "luis" } });
    fireEvent.change(screen.getByLabelText("Contraseña"), { target: { value: "clave-local" } });
    fireEvent.click(screen.getByRole("button", { name: "Ingresar con cuenta local" }));

    expect(await screen.findByText("Sesión iniciada como Luis")).toBeInTheDocument();
    expect(screen.getByText("Roles: Ciudadano, Validador")).toBeInTheDocument();
    const [url, init] = fetchMock.mock.calls[2];
    expect(url).toBe("/api/auth/alerta/local");
    expect(JSON.parse(init.body)).toEqual({ login: "luis", password: "clave-local", rememberMe: false });
  });

  it("signs in with Google and lets a team member link the local account", async () => {
    const fetchMock = vi.fn()
      .mockResolvedValueOnce(json(401, {}))
      .mockResolvedValueOnce(json(401, {}))
      .mockResolvedValueOnce(json(200, { data: { cuenta: validador } }))
      .mockResolvedValueOnce(json(200, { data: { cuenta: { ...validador, vinculadaLocal: true } } }));
    vi.stubGlobal("fetch", fetchMock);
    renderPanel();
    await screen.findByText("Ingresá con Google");
    const google = completeGsiLoad();
    await screen.findByRole("button", { name: "Acceder con Google" });
    google.signIn("google-id-token");

    expect(await screen.findByText("Sesión iniciada como Luis")).toBeInTheDocument();
    fireEvent.change(screen.getByLabelText("Usuario local"), { target: { value: "luis" } });
    fireEvent.change(screen.getByLabelText("Contraseña local"), { target: { value: "clave-local" } });
    fireEvent.click(screen.getByRole("button", { name: "Vincular cuenta local" }));

    expect(await screen.findByText("Tu cuenta local está vinculada: entrás con Google o con tu usuario local y tenés los mismos roles.")).toBeInTheDocument();
    expect(fetchMock.mock.calls[3][0]).toBe("/api/cuentas/yo/vincular-local");
  });

  it("shows the local sign-in error without a session", async () => {
    vi.stubGlobal("fetch", vi.fn()
      .mockResolvedValueOnce(json(401, {}))
      .mockResolvedValueOnce(json(401, {}))
      .mockResolvedValueOnce(json(403, { detail: "Tu cuenta local todavía no está vinculada a Alerta Cruceña. Ingresá con Google y vinculala desde tu cuenta, o pedile a una persona administradora que la vincule." })));
    vi.stubEnv("VITE_GOOGLE_CLIENT_ID", "");
    renderPanel({ withGoogle: false });
    expect(await screen.findByRole("button", { name: "Ingresar con cuenta local" })).toBeInTheDocument();
    expect(screen.queryByText("Ingresá con Google")).not.toBeInTheDocument();
    fireEvent.change(screen.getByLabelText("Usuario"), { target: { value: "luis" } });
    fireEvent.change(screen.getByLabelText("Contraseña"), { target: { value: "clave-local" } });
    fireEvent.click(screen.getByRole("button", { name: "Ingresar con cuenta local" }));
    expect(await screen.findByRole("alert")).toHaveTextContent("Tu cuenta local todavía no está vinculada a Alerta Cruceña.");
    expect(screen.queryByText(/Sesión iniciada como/)).not.toBeInTheDocument();
  });

  it("tells a team member without Google how to enter with the local account", async () => {
    vi.stubGlobal("fetch", vi.fn().mockResolvedValueOnce(json(401, {})).mockResolvedValueOnce(json(401, {})));
    renderPanel({ withGoogle: false });
    expect(await screen.findByText("Ingresá con tu cuenta local del equipo")).toBeInTheDocument();
    expect(screen.getByText("¿No tenés cuenta de Google? Pedile a una persona administradora que vincule tu usuario local; después entrás acá con tu usuario y contraseña.")).toBeInTheDocument();
  });

  it("shows the throttling message after too many failed local attempts", async () => {
    vi.stubGlobal("fetch", vi.fn()
      .mockResolvedValueOnce(json(401, {}))
      .mockResolvedValueOnce(json(401, {}))
      .mockResolvedValueOnce(json(429, { detail: "Demasiados intentos fallidos de inicio de sesión. Esperá unos minutos y volvé a intentar." })));
    renderPanel({ withGoogle: false });
    fireEvent.change(await screen.findByLabelText("Usuario"), { target: { value: "luis" } });
    fireEvent.change(screen.getByLabelText("Contraseña"), { target: { value: "otra" } });
    fireEvent.click(screen.getByRole("button", { name: "Ingresar con cuenta local" }));
    expect(await screen.findByRole("alert")).toHaveTextContent("Demasiados intentos fallidos de inicio de sesión. Esperá unos minutos y volvé a intentar.");
    expect((screen.getByLabelText("Contraseña") as HTMLInputElement).value).toBe("otra");
  });

  it("deletes the account only after confirmation", async () => {
    const fetchMock = vi.fn()
      .mockResolvedValueOnce(json(200, { data: { cuenta: { ...validador, roles: ["Ciudadano"] } } }))
      .mockResolvedValueOnce(new Response(null, { status: 204 }));
    vi.stubGlobal("fetch", fetchMock);
    renderPanel();
    fireEvent.click(await screen.findByRole("button", { name: "Eliminar mi cuenta" }));
    expect(fetchMock).toHaveBeenCalledTimes(1);
    expect(screen.getByText(/Se borran tus lugares guardados y tus dispositivos/)).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Sí, eliminar mi cuenta" }));
    expect(await screen.findByText("Tu cuenta fue eliminada.")).toBeInTheDocument();
    expect(fetchMock.mock.calls[1][0]).toBe("/api/cuentas/yo");
    expect(fetchMock.mock.calls[1][1].method).toBe("DELETE");
  });
});
