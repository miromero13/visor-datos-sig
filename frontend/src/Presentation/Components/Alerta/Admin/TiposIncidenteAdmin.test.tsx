import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { TiposIncidenteAdmin } from "./TiposIncidenteAdmin";

/** «Tipos de incidente» with the saved values of `GET /api/admin/tipos-incidente` (T35). Fixtures are test data only. */

const json = (status: number, body: unknown) => new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });
const tipo = (idTipo: number, codigo: string, nombre: string, categoria: string, restriccionRuteo: string, factor: number | null, radio: number | null, vigencia: number, hastaResolver = false) =>
  ({ idTipo, codigo, categoria, nombre, restriccionRuteo, factorPenalizacion: factor, radioPenalizacionM: radio, vigenciaPorDefectoHoras: vigencia, vigenciaHastaResolver: hastaResolver, muestraAvisoSeguridad: false });
const tipos = [
  tipo(2, "SumideroTapado", "Sumidero tapado", "AguaDrenaje", "Penalizacion", 3000, 150, 12),
  tipo(3, "CanalDesbordado", "Canal desbordado", "AguaDrenaje", "Penalizacion", null, null, 12),
  tipo(5, "CalleBloqueada", "Calle bloqueada", "TransitoVias", "Bloqueo", null, null, 24, true),
];

let fetchMock: ReturnType<typeof vi.fn>;
const puts = () => fetchMock.mock.calls.filter(([, init]) => init?.method === "PUT").map(([url, init]) => [String(url), JSON.parse(String(init.body))]);

beforeEach(() => {
  fetchMock = vi.fn(async (input: string, init?: RequestInit) => {
    const url = String(input);
    if (url === "/api/admin/tipos-incidente" && (init?.method ?? "GET") === "GET") return json(200, { data: { items: tipos } });
    if (url.startsWith("/api/admin/tipos-incidente/") && init?.method === "PUT") {
      const actual = tipos.find((t) => t.idTipo === Number(url.split("/").pop()))!;
      return json(200, { data: { ...actual, ...JSON.parse(String(init.body)) } });
    }
    return json(404, {});
  });
  vi.stubGlobal("fetch", fetchMock);
});
afterEach(() => vi.unstubAllGlobals());

describe("TiposIncidenteAdmin", () => {
  it("reads the administration endpoint and shows every saved value by category", async () => {
    render(<TiposIncidenteAdmin />);
    const sumidero = await screen.findByRole("form", { name: "Tipo Sumidero tapado" });
    expect(fetchMock.mock.calls.map(([u]) => String(u))).toEqual(["/api/admin/tipos-incidente"]);
    expect(screen.getByRole("heading", { name: "Agua y drenaje" })).toBeInTheDocument();
    expect(screen.getByRole("heading", { name: "Tránsito y vías" })).toBeInTheDocument();
    expect(screen.queryByRole("heading", { name: "Riesgo" })).not.toBeInTheDocument();
    expect(within(sumidero).getByLabelText("Vigencia por defecto (horas)")).toHaveValue(12);
    expect(within(sumidero).getByLabelText(/Factor de penalización/)).toHaveValue(3000);
    expect(within(sumidero).getByLabelText("Radio de penalización (m)")).toHaveValue(150);
    expect(within(sumidero).getByText("Guardado: factor 3000 (×3), radio 150 m, vigencia 12 h.")).toBeInTheDocument();
    const canal = screen.getByRole("form", { name: "Tipo Canal desbordado" });
    expect(within(canal).getByLabelText(/Factor de penalización/)).toHaveValue(null);
    expect(within(canal).getByText("Guardado: factor sin cargar, radio sin cargar, vigencia 12 h.")).toBeInTheDocument();
    const bloqueada = screen.getByRole("form", { name: "Tipo Calle bloqueada" });
    expect(within(bloqueada).queryByLabelText(/Factor de penalización/)).not.toBeInTheDocument();
    expect(within(bloqueada).getByText(/puede quedar vigente hasta que se resuelva/)).toBeInTheDocument();
  });

  it("sends only the changed fields and shows what the API saved", async () => {
    render(<TiposIncidenteAdmin />);
    const sumidero = await screen.findByRole("form", { name: "Tipo Sumidero tapado" });
    fireEvent.change(within(sumidero).getByLabelText("Radio de penalización (m)"), { target: { value: "200" } });
    fireEvent.click(within(sumidero).getByRole("button", { name: "Guardar tipo" }));
    await waitFor(() => expect(puts()).toEqual([["/api/admin/tipos-incidente/2", { radioPenalizacionM: 200 }]]));
    expect(await within(sumidero).findByText("Guardado: factor 3000 (×3), radio 200 m, vigencia 12 h.")).toBeInTheDocument();

    // The saved value is the new reference: saving again without changes sends nothing.
    fireEvent.click(within(sumidero).getByRole("button", { name: "Guardar tipo" }));
    expect(await within(sumidero).findByRole("alert")).toHaveTextContent("Indicá al menos un valor para cambiar.");
    expect(puts()).toHaveLength(1);
  });

  it("does not send an emptied field (the API keeps the saved value)", async () => {
    render(<TiposIncidenteAdmin />);
    const sumidero = await screen.findByRole("form", { name: "Tipo Sumidero tapado" });
    fireEvent.change(within(sumidero).getByLabelText(/Factor de penalización/), { target: { value: "" } });
    fireEvent.click(within(sumidero).getByRole("button", { name: "Guardar tipo" }));
    expect(await within(sumidero).findByRole("alert")).toHaveTextContent("Indicá al menos un valor para cambiar.");
    expect(puts()).toEqual([]);
  });

  it("shows the API message when the types cannot be read", async () => {
    fetchMock.mockImplementationOnce(async () => json(403, { detail: "Tu cuenta no tiene permiso para esta acción." }));
    render(<TiposIncidenteAdmin />);
    expect(await screen.findByRole("alert")).toHaveTextContent("Tu cuenta no tiene permiso para esta acción.");
    expect(screen.queryByRole("form")).not.toBeInTheDocument();
  });
});
