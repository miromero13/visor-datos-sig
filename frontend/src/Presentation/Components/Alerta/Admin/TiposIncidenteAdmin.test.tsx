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

  it("shows the saved priority and explains the order, with blank inputs for null and omitted values", async () => {
    fetchMock.mockResolvedValueOnce(json(200, { data: { items: [tipos[0], { ...tipos[1], prioridad: null }, { ...tipos[2], prioridad: 1 }] } }));
    render(<TiposIncidenteAdmin />);
    const bloqueada = await screen.findByRole("form", { name: "Tipo Calle bloqueada" });
    const prioridad = within(bloqueada).getByLabelText("Prioridad");
    expect(prioridad).toHaveValue("1");
    expect(prioridad).toHaveAccessibleDescription("El 1 es el más urgente. Dejá el campo vacío para quitar la prioridad; los tipos sin prioridad van al final.");
    expect(within(bloqueada).getByText("Guardado: vigencia 24 h, prioridad 1.")).toBeInTheDocument();
    for (const nombre of ["Tipo Canal desbordado", "Tipo Sumidero tapado"]) {
      expect(within(screen.getByRole("form", { name: nombre })).getByLabelText("Prioridad")).toHaveValue("");
    }
    expect(puts()).toEqual([]);
  });

  it.each([1, 2147483647])("sets priority %i as an integer and does not write it again", async (valor) => {
    render(<TiposIncidenteAdmin />);
    const sumidero = within(await screen.findByRole("form", { name: "Tipo Sumidero tapado" }));
    const prioridad = sumidero.getByLabelText("Prioridad");
    fireEvent.change(prioridad, { target: { value: String(valor) } });
    fireEvent.click(sumidero.getByRole("button", { name: "Guardar tipo" }));
    expect(await sumidero.findByRole("status")).toHaveTextContent(`Guardado: factor 3000 (×3), radio 150 m, vigencia 12 h, prioridad ${valor}.`);
    expect(prioridad).toHaveValue(String(valor));
    expect(puts()).toEqual([["/api/admin/tipos-incidente/2", { prioridad: valor }]]);

    fireEvent.change(prioridad, { target: { value: `0${valor}` } });
    fireEvent.click(sumidero.getByRole("button", { name: "Guardar tipo" }));
    expect(sumidero.getByRole("alert")).toHaveTextContent("Indicá al menos un valor para cambiar.");
    expect(puts()).toEqual([["/api/admin/tipos-incidente/2", { prioridad: valor }]]);
  });

  it("clears an assigned priority with null and leaves an already unassigned one alone", async () => {
    fetchMock.mockResolvedValueOnce(json(200, { data: { items: [{ ...tipos[0], prioridad: 2 }] } }));
    render(<TiposIncidenteAdmin />);
    const sumidero = within(await screen.findByRole("form", { name: "Tipo Sumidero tapado" }));
    const prioridad = sumidero.getByLabelText("Prioridad");
    fireEvent.change(prioridad, { target: { value: "" } });
    fireEvent.click(sumidero.getByRole("button", { name: "Guardar tipo" }));
    expect(await sumidero.findByRole("status")).toHaveTextContent("Guardado: factor 3000 (×3), radio 150 m, vigencia 12 h, prioridad sin asignar.");
    expect(prioridad).toHaveValue("");
    expect(puts()).toEqual([["/api/admin/tipos-incidente/2", { prioridad: null }]]);

    fireEvent.click(sumidero.getByRole("button", { name: "Guardar tipo" }));
    expect(sumidero.getByRole("alert")).toHaveTextContent("Indicá al menos un valor para cambiar.");
    expect(puts()).toEqual([["/api/admin/tipos-incidente/2", { prioridad: null }]]);
  });

  it.each(["0", "2147483648", "1.5", "-", "abc"])("rejects invalid priority %s without saving any changes", async (valor) => {
    fetchMock.mockResolvedValueOnce(json(200, { data: { items: [{ ...tipos[0], prioridad: 2 }] } }));
    render(<TiposIncidenteAdmin />);
    const sumidero = within(await screen.findByRole("form", { name: "Tipo Sumidero tapado" }));
    const prioridad = sumidero.getByLabelText("Prioridad");
    fireEvent.change(prioridad, { target: { value: valor } });
    fireEvent.change(sumidero.getByLabelText("Vigencia por defecto (horas)"), { target: { value: "15" } });
    fireEvent.click(sumidero.getByRole("button", { name: "Guardar tipo" }));
    expect(sumidero.getByRole("alert")).toHaveTextContent("Indicá una prioridad entera del 1 al 2147483647.");
    expect(prioridad).toBeInvalid();
    expect(sumidero.getByText("Guardado: factor 3000 (×3), radio 150 m, vigencia 12 h, prioridad 2.")).toBeInTheDocument();
    expect(puts()).toEqual([]);
  });

  it("keeps the legacy update body and API validation when priority is not returned", async () => {
    render(<TiposIncidenteAdmin />);
    const sumidero = within(await screen.findByRole("form", { name: "Tipo Sumidero tapado" }));
    const factor = sumidero.getByLabelText(/Factor de penalización/);
    const vigencia = sumidero.getByLabelText("Vigencia por defecto (horas)");
    const guardar = sumidero.getByRole("button", { name: "Guardar tipo" });
    const mensaje = "El factor de penalización va en milésimas y debe ser 1000 o más.";
    fetchMock.mockResolvedValueOnce(json(400, { detail: mensaje }));
    fireEvent.change(factor, { target: { value: "999" } });
    fireEvent.click(guardar);
    expect(await sumidero.findByRole("alert")).toHaveTextContent(mensaje);
    expect(sumidero.getByText("Guardado: factor 3000 (×3), radio 150 m, vigencia 12 h.")).toBeInTheDocument();

    fireEvent.change(factor, { target: { value: "4000" } });
    fireEvent.change(vigencia, { target: { value: "15" } });
    fireEvent.click(guardar);
    expect(await sumidero.findByRole("status")).toHaveTextContent("Guardado: factor 4000 (×4), radio 150 m, vigencia 15 h.");
    expect(puts()).toEqual([
      ["/api/admin/tipos-incidente/2", { factorPenalizacion: 999 }],
      ["/api/admin/tipos-incidente/2", { factorPenalizacion: 4000, vigenciaPorDefectoHoras: 15 }],
    ]);
  });

  it("shows the saved «Genera orden de cuadrilla» switch next to the priority (T74)", async () => {
    fetchMock.mockResolvedValueOnce(json(200, { data: { items: [{ ...tipos[0], prioridad: null, generaOrdenCuadrilla: true }, { ...tipos[2], prioridad: 1, generaOrdenCuadrilla: false }] } }));
    render(<TiposIncidenteAdmin />);
    const sumidero = within(await screen.findByRole("form", { name: "Tipo Sumidero tapado" }));
    const interruptor = sumidero.getByRole("checkbox", { name: "Genera orden de cuadrilla" });
    expect(interruptor).toBeChecked();
    expect(interruptor).toHaveAccessibleDescription("Si está activado, la Sala ofrece «Crear orden de cuadrilla» en los incidentes validados de este tipo.");
    expect(sumidero.getByText("Guardado: factor 3000 (×3), radio 150 m, vigencia 12 h, prioridad sin asignar, genera orden de cuadrilla.")).toBeInTheDocument();
    const bloqueada = within(screen.getByRole("form", { name: "Tipo Calle bloqueada" }));
    expect(bloqueada.getByRole("checkbox", { name: "Genera orden de cuadrilla" })).not.toBeChecked();
    expect(bloqueada.getByText("Guardado: vigencia 24 h, prioridad 1, no genera orden de cuadrilla.")).toBeInTheDocument();
    expect(puts()).toEqual([]);
  });

  it("sends the switch only when it changes, alone or with the priority (T74)", async () => {
    fetchMock.mockResolvedValueOnce(json(200, { data: { items: [{ ...tipos[0], generaOrdenCuadrilla: true }] } }));
    render(<TiposIncidenteAdmin />);
    const sumidero = within(await screen.findByRole("form", { name: "Tipo Sumidero tapado" }));
    const interruptor = sumidero.getByRole("checkbox", { name: "Genera orden de cuadrilla" });
    const guardar = sumidero.getByRole("button", { name: "Guardar tipo" });
    fireEvent.click(interruptor);
    fireEvent.click(guardar);
    expect(await sumidero.findByRole("status")).toHaveTextContent("Guardado: factor 3000 (×3), radio 150 m, vigencia 12 h, no genera orden de cuadrilla.");
    expect(interruptor).not.toBeChecked();
    expect(puts()).toEqual([["/api/admin/tipos-incidente/2", { generaOrdenCuadrilla: false }]]);

    // Unchanged: nothing is sent.
    fireEvent.click(guardar);
    expect(sumidero.getByRole("alert")).toHaveTextContent("Indicá al menos un valor para cambiar.");
    expect(puts()).toHaveLength(1);

    fireEvent.click(interruptor);
    fireEvent.change(sumidero.getByLabelText("Prioridad"), { target: { value: "2" } });
    fireEvent.click(guardar);
    expect(await sumidero.findByRole("status")).toHaveTextContent("Guardado: factor 3000 (×3), radio 150 m, vigencia 12 h, prioridad 2, genera orden de cuadrilla.");
    expect(puts()[1]).toEqual(["/api/admin/tipos-incidente/2", { prioridad: 2, generaOrdenCuadrilla: true }]);
  });

  it("hides the switch when the API does not return it (T74)", async () => {
    render(<TiposIncidenteAdmin />);
    const sumidero = within(await screen.findByRole("form", { name: "Tipo Sumidero tapado" }));
    expect(sumidero.queryByRole("checkbox", { name: "Genera orden de cuadrilla" })).not.toBeInTheDocument();
  });

  it("shows the API message when the types cannot be read", async () => {
    fetchMock.mockImplementationOnce(async () => json(403, { detail: "Tu cuenta no tiene permiso para esta acción." }));
    render(<TiposIncidenteAdmin />);
    expect(await screen.findByRole("alert")).toHaveTextContent("Tu cuenta no tiene permiso para esta acción.");
    expect(screen.queryByRole("form")).not.toBeInTheDocument();
  });
});
