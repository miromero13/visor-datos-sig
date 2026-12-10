import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { CuentaDetalle } from "./CuentaDetalle";
import type { CuentaAdmin } from "@/Application/Services/alertaAdmin";

/** D10 (T68): administrator sets, clears and gets API errors on `codigoCuadrilla` via `PATCH /api/admin/cuentas/{id}`. */

const json = (status: number, body: unknown) => new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });
const yo = { id: "admin-1", email: "admin@example.com", nombre: "Admin", roles: ["Administrador"], estado: "Activa", vinculadaLocal: true };
const cuentaBase = (overrides: Partial<CuentaAdmin> = {}): CuentaAdmin => ({
  id: "cuad-1", email: "norte@example.com", nombre: "Cuadrilla Norte", roles: ["Cuadrilla"], estado: "Activa",
  vinculadaLocal: true, fechaAlta: "2026-12-01T00:00:00Z", ultimoAcceso: null, codigoCuadrilla: null, ...overrides,
});

describe("CuentaDetalle · código de cuadrilla (D10)", () => {
  let fetchMock: ReturnType<typeof vi.fn>;

  beforeEach(() => {
    fetchMock = vi.fn(async (input: string, init?: RequestInit) => {
      const url = String(input);
      if (url.endsWith("/historial-roles")) return json(200, { data: { items: [] }, meta: {} });
      if (init?.method === "PATCH" && url === "/api/admin/cuentas/cuad-1") {
        const body = JSON.parse(String(init.body)) as { codigoCuadrilla: string | null };
        if (body.codigoCuadrilla === "DUP") return json(409, { detail: "Ese código de cuadrilla ya lo usa otra cuenta. Elegí otro." });
        return json(200, { data: { cuenta: cuentaBase({ codigoCuadrilla: body.codigoCuadrilla ? body.codigoCuadrilla.toUpperCase() : null }) }, meta: {} });
      }
      return json(404, {});
    });
    vi.stubGlobal("fetch", fetchMock);
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it("saves, clears and shows API errors for the crew code on a Cuadrilla account", async () => {
    const onActualizada = vi.fn();
    render(<CuentaDetalle cuenta={cuentaBase()} yo={yo} conocidas={[]} onActualizada={onActualizada} />);

    const input = screen.getByLabelText("Código de cuadrilla");
    fireEvent.change(input, { target: { value: "c-02" } });
    fireEvent.click(screen.getByRole("button", { name: "Guardar código" }));

    await waitFor(() => expect(onActualizada).toHaveBeenCalledWith(expect.objectContaining({ codigoCuadrilla: "C-02" })));
    expect(screen.getByRole("status")).toHaveTextContent("Código de cuadrilla de Cuadrilla Norte guardado: C-02.");

    fireEvent.change(input, { target: { value: "DUP" } });
    fireEvent.click(screen.getByRole("button", { name: "Guardar código" }));
    expect(await screen.findByRole("alert")).toHaveTextContent("Ese código de cuadrilla ya lo usa otra cuenta. Elegí otro.");

    fireEvent.change(input, { target: { value: "   " } });
    fireEvent.click(screen.getByRole("button", { name: "Guardar código" }));
    await waitFor(() => expect(onActualizada).toHaveBeenLastCalledWith(expect.objectContaining({ codigoCuadrilla: null })));
    expect(screen.getByRole("status")).toHaveTextContent("Código de cuadrilla de Cuadrilla Norte quitado.");
  });

  it("hides the crew code form on non-Cuadrilla accounts without an existing code", () => {
    render(<CuentaDetalle cuenta={cuentaBase({ roles: ["Validador"], codigoCuadrilla: null })} yo={yo} conocidas={[]} onActualizada={vi.fn()} />);
    expect(screen.queryByLabelText("Código de cuadrilla")).not.toBeInTheDocument();
  });
});
