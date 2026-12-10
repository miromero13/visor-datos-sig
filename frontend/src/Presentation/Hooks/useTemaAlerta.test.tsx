import { act, fireEvent, render, renderHook, screen } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { CLAVE_TEMA, useTemaAlerta } from "./useTemaAlerta";
import { BotonTema } from "@/Presentation/Components/Alerta/BotonTema";
import { estiloTema, estiloMapaDe } from "@/Presentation/Components/Alerta/temaAlerta";

/** Light/dark mode of the Alerta pages (T42, S18). */
function sistema(claro: boolean | null) {
  if (claro === null) { vi.stubGlobal("matchMedia", undefined); return; }
  vi.stubGlobal("matchMedia", (q: string) => ({ matches: q.includes("light") ? claro : !claro, media: q, addEventListener: vi.fn(), removeEventListener: vi.fn() }));
}

beforeEach(() => window.localStorage.clear());
afterEach(() => vi.unstubAllGlobals());

describe("useTemaAlerta (T42, S18)", () => {
  it("follows the system preference when nothing was chosen", () => {
    sistema(true);
    expect(renderHook(() => useTemaAlerta()).result.current.tema).toBe("light");
  });

  it("uses dark when the system preference cannot be read", () => {
    sistema(null);
    expect(renderHook(() => useTemaAlerta()).result.current.tema).toBe("dark");
  });

  it("prefers the saved choice over the system", () => {
    sistema(true);
    window.localStorage.setItem(CLAVE_TEMA, "dark");
    expect(renderHook(() => useTemaAlerta()).result.current.tema).toBe("dark");
  });

  it("toggles, remembers the choice and updates every consumer", () => {
    sistema(false);
    const a = renderHook(() => useTemaAlerta());
    const b = renderHook(() => useTemaAlerta());
    act(() => a.result.current.alternar());
    expect(a.result.current.tema).toBe("light");
    expect(b.result.current.tema).toBe("light");
    expect(window.localStorage.getItem(CLAVE_TEMA)).toBe("light");
  });
});

describe("BotonTema (T42, S18)", () => {
  it("names the mode it switches to and flips it", () => {
    sistema(false);
    render(<BotonTema />);
    const boton = screen.getByRole("button", { name: "Cambiar a modo claro" });
    expect(boton).toHaveAttribute("aria-pressed", "true");
    fireEvent.click(boton);
    expect(screen.getByRole("button", { name: "Cambiar a modo oscuro" })).toHaveAttribute("aria-pressed", "false");
  });
});

describe("temaAlerta tokens (T42, S18)", () => {
  it("sets the colour variables and color-scheme of each theme, and maps the theme to a self-hosted style", () => {
    expect(estiloTema("dark")).toMatchObject({ "--a-texto": "#e7edf3", colorScheme: "dark" });
    expect(estiloTema("light")).toMatchObject({ "--a-texto": "#0f172a", colorScheme: "light" });
    expect(estiloMapaDe("dark")).toBe("dark");
    expect(estiloMapaDe("light")).toBe("bright");
  });
});
