import { render, screen } from "@testing-library/react";
import { MemoryRouter } from "react-router-dom";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { App } from "./App";
import { esHostDePortada, hostsDePortada } from "@/Application/Services/hostRouting";

vi.mock("maplibre-gl", async () => (await import("@/test/maplibreMock")).maplibreMock);
vi.stubGlobal("ResizeObserver", class { observe = vi.fn(); disconnect = vi.fn(); });

const landing = /información geográfica, vista con contexto/i;
const renderAt = (path: string, hostname: string) =>
  render(<MemoryRouter initialEntries={[path]}><App hostname={hostname} /></MemoryRouter>);

beforeEach(() => {
  vi.stubGlobal("fetch", vi.fn(async () => new Response(JSON.stringify({}), { status: 401 })));
});
afterEach(() => vi.unstubAllGlobals());

describe("hostname routing (T12c)", () => {
  it("sig.devhooh.com keeps the VisorDatosSIG landing at /", () => {
    renderAt("/", "sig.devhooh.com");
    expect(screen.getByRole("heading", { name: landing })).toBeInTheDocument();
    expect(screen.queryByRole("heading", { name: "Alerta Cruceña", level: 1 })).not.toBeInTheDocument();
  });

  it("sig.devhooh.com shows the landing for unknown paths", () => {
    renderAt("/no-existe", "sig.devhooh.com");
    expect(screen.getByRole("heading", { name: landing })).toBeInTheDocument();
  });

  it("any host starting with sig. gets the landing at /", () => {
    renderAt("/", "sig.example.org");
    expect(screen.getByRole("heading", { name: landing })).toBeInTheDocument();
  });

  it.each(["alerta.devhooh.com", "localhost", "127.0.0.1", "design-sig.devhooh.com"])("%s gets the Alerta public map at /", (host) => {
    renderAt("/", host);
    expect(screen.getByRole("heading", { name: "Alerta Cruceña", level: 1 })).toBeInTheDocument();
    expect(screen.queryByRole("heading", { name: landing })).not.toBeInTheDocument();
  });

  it.each(["sig.devhooh.com", "alerta.devhooh.com", "localhost"])("/sig keeps the landing on %s", (host) => {
    renderAt("/sig", host);
    expect(screen.getByRole("heading", { name: landing })).toBeInTheDocument();
  });

  it("alerta.devhooh.com keeps the landing for unknown paths (unchanged)", () => {
    renderAt("/no-existe", "alerta.devhooh.com");
    expect(screen.getByRole("heading", { name: landing })).toBeInTheDocument();
  });

  it("sig.devhooh.com still opens the team panel", async () => {
    renderAt("/panel", "sig.devhooh.com");
    expect(await screen.findByRole("heading", { name: "Panel del equipo" })).toBeInTheDocument();
  });
});

describe("landing hosts configuration (VITE_SIG_LANDING_HOSTS)", () => {
  it("defaults to sig.devhooh.com plus any sig.* host", () => {
    expect(hostsDePortada(undefined)).toEqual(["sig.devhooh.com", "sig.*"]);
    expect(hostsDePortada("")).toEqual(["sig.devhooh.com", "sig.*"]);
  });

  it("parses a comma-separated list, trimming and lower-casing", () => {
    expect(hostsDePortada(" SIG.devhooh.com , portada.example.org ,, ")).toEqual(["sig.devhooh.com", "portada.example.org"]);
  });

  it("matches exact hosts and prefix wildcards, case-insensitively", () => {
    const hosts = ["portada.example.org", "sig.*"];
    expect(esHostDePortada("portada.example.org", hosts)).toBe(true);
    expect(esHostDePortada("PORTADA.example.org", hosts)).toBe(true);
    expect(esHostDePortada("sig.devhooh.com", hosts)).toBe(true);
    expect(esHostDePortada("otra.portada.example.org", hosts)).toBe(false);
    expect(esHostDePortada("alerta.devhooh.com", hosts)).toBe(false);
    expect(esHostDePortada("sig", hosts)).toBe(false);
  });

  it("a configured list without sig.* only matches its hosts", () => {
    expect(esHostDePortada("sig.devhooh.com", ["portada.example.org"])).toBe(false);
  });
});
