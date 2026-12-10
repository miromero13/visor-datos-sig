import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { MemoryRouter } from "react-router-dom";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { App } from "@/App";
import { CLAVE_TEMA } from "@/Presentation/Hooks/useTemaAlerta";

/** Alerta administration at `/panel/admin` (T34): entities, incident types, accounts and roles, rain thresholds. Fixtures are test data only. */

type Respuesta = { status: number; body: unknown };
const json = (status: number, body: unknown) => new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });
const yo = (roles: string[]) => ({ id: "c-admin", email: "admin@example.com", nombre: "Admin Uno", roles, estado: "Activa", vinculadaLocal: false });
const tipo = (idTipo: number, codigo: string, nombre: string, restriccionRuteo: string, vigenciaPorDefectoHoras: number | null) =>
  ({ idTipo, codigo, nombre, restriccionRuteo, vigenciaPorDefectoHoras, vigenciaHastaResolver: false, muestraAvisoSeguridad: false });
const catalogo = {
  categorias: [
    { categoria: "AguaDrenaje", nombre: "Agua y drenaje", tipos: [tipo(1, "CalleAnegada", "Calle anegada", "Penalizacion", 12), tipo(2, "SumideroTapado", "Sumidero tapado", "Penalizacion", 24)] },
    { categoria: "TransitoVias", nombre: "Tránsito y vías", tipos: [tipo(5, "CalleBloqueada", "Calle bloqueada", "Bloqueo", 24)] },
  ],
  avisoSeguridad: { texto: "", numerosEmergencia: [], numerosVerificados: false },
};
const entidadA = { idEntidad: 4, nombre: "Entidad A", canalOficialUrl: "https://entidad-a.example.org/reclamos", canalOficialTexto: "Reclamos en línea", verificado: true, fuenteVerificacion: "Sitio oficial", activa: true };
const ana = { id: "c-ana", email: "ana@example.com", nombre: "Ana Rojas", roles: ["Ciudadano", "Validador"], estado: "Activa", vinculadaLocal: false, fechaAlta: "2026-12-01T10:00:00Z", ultimoAcceso: null };
const umbral = (nivel: string, orden: number) => ({ nivel, orden, umbralMm: null, ventanaHoras: 24, fuente: null, fechaCalibracion: null, fechaActualizacion: null, calibrado: false });
const lectura = { nivel: "SinUmbralCalibrado", alertaActiva: false, aplicaA: "AguaDrenaje", mensaje: "Sin umbral calibrado: los umbrales de lluvia todavía no fueron calibrados con eventos históricos.", lluviaObservadaMm: 0, precipitacionMm: 2, precipitacionMaxHorariaMm: 1, umbralMm: null, fuenteUmbral: null, fuente: "Open-Meteo (https://open-meteo.com)", fechaPronostico: "2026-12-09T14:00:00Z", vigenteDesde: null, vigenteHasta: null, desactualizado: false, atribucion: "Open-Meteo" };

let roles = ["Ciudadano", "Administrador"];
let sinSesion = false;
let entidades: unknown[] = [];
let cuentas: unknown[] = [ana];
let respuestas: Record<string, Respuesta> = {};
const fetchMock = vi.fn(async (input: string, init?: RequestInit) => {
  const url = String(input);
  const method = init?.method ?? "GET";
  const forzada = respuestas[`${method} ${url}`];
  if (forzada) return json(forzada.status, forzada.body);
  if (sinSesion && (url === "/api/cuentas/yo" || url === "/api/auth/alerta/refresh")) return json(401, {});
  if (url === "/api/cuentas/yo") return json(200, { data: { cuenta: yo(roles) } });
  if (url === "/api/public/tipos-incidente") return json(200, { data: catalogo });
  if (url === "/api/admin/entidades" && method === "GET") return json(200, { data: { items: entidades } });
  if (url === "/api/admin/entidades" && method === "POST") return json(201, { data: { idEntidad: 9, ...JSON.parse(String(init!.body)) } });
  if (url.startsWith("/api/admin/entidades/") && method === "PUT") return json(200, { data: { idEntidad: Number(url.split("/").pop()), ...JSON.parse(String(init!.body)) } });
  if (url === "/api/admin/tipos-incidente") return json(200, { data: { items: catalogo.categorias.flatMap((c) => c.tipos.map((t) => ({ ...t, categoria: c.categoria, factorPenalizacion: null, radioPenalizacionM: null }))) } });
  if (url.startsWith("/api/admin/tipos-incidente/")) {
    const body = JSON.parse(String(init!.body));
    return json(200, { data: { ...tipo(2, "SumideroTapado", "Sumidero tapado", "Penalizacion", body.vigenciaPorDefectoHoras ?? 24), categoria: "AguaDrenaje", factorPenalizacion: body.factorPenalizacion ?? null, radioPenalizacionM: body.radioPenalizacionM ?? null } });
  }
  if (url.startsWith("/api/admin/cuentas?")) {
    const rol = new URLSearchParams(url.split("?")[1]).get("rol");
    const items = (cuentas as { roles: string[] }[]).filter((c) => !rol || c.roles.includes(rol));
    return json(200, { data: { items, total: items.length, page: 1, pageSize: 20 } });
  }
  if (url === "/api/admin/cuentas/equipo" && method === "POST") {
    const body = JSON.parse(String(init!.body));
    return json(201, { data: { cuenta: { ...ana, id: "c-marta", email: body.email.toLowerCase(), nombre: body.nombre, roles: body.roles, vinculadaLocal: true } } });
  }
  if (url === "/api/admin/cuentas/c-ana/historial-roles") return json(200, { data: { items: [{ rol: "Ciudadano", accion: "Asignado", asignadoPor: "sistema", fecha: "2026-12-01T14:00:00Z" }, { rol: "Validador", accion: "Asignado", asignadoPor: "c-admin", fecha: "2026-12-02T14:30:00Z" }] } });
  if (url === "/api/admin/cuentas/c-ana/roles") return json(200, { data: { cuenta: { ...ana, roles: JSON.parse(String(init!.body)).roles } } });
  if (url === "/api/admin/cuentas/c-ana/usuario-local") return json(200, { data: { cuenta: { ...ana, vinculadaLocal: true } } });
  if (url === "/api/admin/cuentas/local") return json(201, { data: { cuenta: { ...ana, id: "c-nueva", nombre: "beto.local", email: null, roles: JSON.parse(String(init!.body)).roles, vinculadaLocal: true } } });
  if (url === "/api/admin/clima/umbrales" && method === "GET") return json(200, { data: { calibrado: false, umbrales: [umbral("Amarilla", 1), umbral("Naranja", 2), umbral("Roja", 3)] } });
  if (url === "/api/admin/clima/umbrales" && method === "PUT") return json(200, { data: { calibrado: true, umbrales: [{ ...umbral("Amarilla", 1), umbralMm: 30, fuente: "Registro histórico 2015–2025", fechaCalibracion: "2026-12-01", calibrado: true }, umbral("Naranja", 2), umbral("Roja", 3)] } });
  if (url === "/api/admin/clima/sondear") return json(200, { data: lectura });
  return json(404, {});
});
const enviados = (metodo: string) => fetchMock.mock.calls.filter(([, init]) => init?.method === metodo).map(([url, init]) => [String(url), JSON.parse(String(init!.body))]);
const pedidosAdmin = () => fetchMock.mock.calls.map(([url]) => String(url)).filter((url) => url.startsWith("/api/admin/"));

async function abrirAdmin(pestana?: string) {
  render(<MemoryRouter initialEntries={["/panel/admin"]}><App /></MemoryRouter>);
  await screen.findByRole("heading", { name: "Administración de Alerta Cruceña" });
  if (pestana) fireEvent.click(screen.getByRole("tab", { name: pestana }));
}

beforeEach(() => {
  fetchMock.mockClear();
  roles = ["Ciudadano", "Administrador"];
  sinSesion = false;
  entidades = [];
  cuentas = [ana];
  respuestas = {};
  vi.stubGlobal("fetch", fetchMock);
});
afterEach(() => {
  vi.unstubAllGlobals();
  window.localStorage.clear();
});

describe("/panel/admin theme (T43d, S18)", () => {
  it("offers the light/dark toggle in its header and switches the colour variables of the page", async () => {
    window.localStorage.setItem(CLAVE_TEMA, "dark");
    await abrirAdmin();
    const raiz = screen.getByRole("heading", { name: "Administración de Alerta Cruceña" }).closest("[data-tema]") as HTMLElement;
    expect(raiz).toHaveAttribute("data-tema", "dark");
    expect(raiz.style.getPropertyValue("--a-texto")).toBe("#e7edf3");
    const encabezado = screen.getByRole("banner");
    fireEvent.click(within(encabezado).getByRole("button", { name: "Cambiar a modo claro" }));

    expect(raiz).toHaveAttribute("data-tema", "light");
    expect(raiz.style.getPropertyValue("--a-texto")).toBe("#0f172a");
    expect(raiz.style.colorScheme).toBe("light");
    expect(within(encabezado).getByRole("button", { name: "Cambiar a modo oscuro" })).toBeInTheDocument();
    expect(window.localStorage.getItem(CLAVE_TEMA)).toBe("light");
  });
});

describe("/panel/admin role gate", () => {
  it("tells a team member without the Administrador role that the section is not for them, and asks nothing of the admin API", async () => {
    roles = ["Ciudadano", "Validador"];
    render(<MemoryRouter initialEntries={["/panel/admin"]}><App /></MemoryRouter>);
    expect(await screen.findByText("La administración de Alerta Cruceña es solo para personas con rol Administrador. Si la necesitás, pedile el rol a una persona administradora.")).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "Volver a la Sala" })).toHaveAttribute("href", "/panel");
    expect(screen.queryByRole("tab")).not.toBeInTheDocument();
    expect(pedidosAdmin()).toEqual([]);
  });

  it("asks a visitor without a session to sign in", async () => {
    sinSesion = true;
    render(<MemoryRouter initialEntries={["/panel/admin"]}><App /></MemoryRouter>);
    expect(await screen.findByRole("heading", { name: "Panel del equipo" })).toBeInTheDocument();
    expect(pedidosAdmin()).toEqual([]);
  });

  it("gives an administrator the seven sections as tabs", async () => {
    await abrirAdmin();
    expect(screen.getAllByRole("tab").map((t) => t.textContent)).toEqual([
      "Entidades responsables",
      "Tipos de incidente",
      "Servicios y puntos",
      "Categorías de servicio",
      "Cuentas y roles",
      "Umbrales de lluvia",
      "Métricas",
    ]);
    expect(screen.getByRole("link", { name: "Volver a la Sala" })).toHaveAttribute("href", "/panel");
  });
});

describe("Entidades responsables", () => {
  it("starts empty without suggesting entities and creates one with its official channel", async () => {
    await abrirAdmin();
    expect(await screen.findByText("Todavía no hay entidades responsables cargadas. Cargá cada una con su nombre y su canal oficial: Alerta Cruceña no sugiere entidades ni contactos.")).toBeInTheDocument();
    const form = screen.getByRole("form", { name: "Nueva entidad" });
    for (const campo of within(form).getAllByRole("textbox")) expect(campo).toHaveValue("");
    fireEvent.change(within(form).getByLabelText("Nombre"), { target: { value: "  Entidad B  " } });
    fireEvent.change(within(form).getByLabelText("Enlace del canal oficial (opcional)"), { target: { value: "https://entidad-b.example.org" } });
    fireEvent.click(within(form).getByLabelText("Verificada con una fuente oficial"));
    fireEvent.change(within(form).getByLabelText("Fuente de verificación"), { target: { value: "Gaceta oficial" } });
    fireEvent.click(within(form).getByRole("button", { name: "Crear entidad" }));
    await waitFor(() => expect(enviados("POST")).toEqual([["/api/admin/entidades", { nombre: "Entidad B", canalOficialUrl: "https://entidad-b.example.org", canalOficialTexto: null, verificado: true, fuenteVerificacion: "Gaceta oficial", activa: true }]]));
    expect(await screen.findByText("Entidad «Entidad B» creada.")).toBeInTheDocument();
    expect(within(screen.getByRole("list", { name: "Entidades responsables" })).getByText("Entidad B")).toBeInTheDocument();
  });

  it("lists, edits and deactivates an entity", async () => {
    entidades = [entidadA];
    await abrirAdmin();
    const lista = await screen.findByRole("list", { name: "Entidades responsables" });
    const fila = within(lista).getByRole("listitem");
    expect(within(fila).getByText("Entidad A")).toBeInTheDocument();
    expect(within(fila).getByText("Activa · Verificada (Sitio oficial)")).toBeInTheDocument();
    expect(within(fila).getByRole("link", { name: "Reclamos en línea" })).toHaveAttribute("href", "https://entidad-a.example.org/reclamos");

    fireEvent.click(within(fila).getByRole("button", { name: "Desactivar" }));
    await waitFor(() => expect(enviados("PUT")).toEqual([["/api/admin/entidades/4", { nombre: "Entidad A", canalOficialUrl: "https://entidad-a.example.org/reclamos", canalOficialTexto: "Reclamos en línea", verificado: true, fuenteVerificacion: "Sitio oficial", activa: false }]]));
    expect(await screen.findByText("Entidad «Entidad A» desactivada.")).toBeInTheDocument();
    expect(within(fila).getByText("Inactiva · Verificada (Sitio oficial)")).toBeInTheDocument();

    fireEvent.click(within(fila).getByRole("button", { name: "Editar" }));
    const form = screen.getByRole("form", { name: "Editar entidad Entidad A" });
    expect(within(form).getByLabelText("Nombre")).toHaveValue("Entidad A");
    fireEvent.change(within(form).getByLabelText("Texto del canal oficial (opcional)"), { target: { value: "" } });
    fireEvent.click(within(form).getByRole("button", { name: "Guardar cambios" }));
    await waitFor(() => expect(enviados("PUT")[1]).toEqual(["/api/admin/entidades/4", { nombre: "Entidad A", canalOficialUrl: "https://entidad-a.example.org/reclamos", canalOficialTexto: null, verificado: true, fuenteVerificacion: "Sitio oficial", activa: false }]));
    expect(await screen.findByText("Entidad «Entidad A» guardada.")).toBeInTheDocument();
  });

  it("shows the API validation message as returned", async () => {
    respuestas["POST /api/admin/entidades"] = { status: 400, body: { detail: "Para marcar la entidad como verificada indicá la fuente oficial de verificación." } };
    await abrirAdmin();
    const form = await screen.findByRole("form", { name: "Nueva entidad" });
    fireEvent.change(within(form).getByLabelText("Nombre"), { target: { value: "Entidad C" } });
    fireEvent.click(within(form).getByLabelText("Verificada con una fuente oficial"));
    fireEvent.click(within(form).getByRole("button", { name: "Crear entidad" }));
    expect(await within(form).findByRole("alert")).toHaveTextContent("Para marcar la entidad como verificada indicá la fuente oficial de verificación.");
  });

  it("says so when the list cannot be loaded", async () => {
    respuestas["GET /api/admin/entidades"] = { status: 503, body: { detail: "Los incidentes no están disponibles. Volvé a intentar en unos minutos." } };
    await abrirAdmin();
    expect(await screen.findByRole("alert")).toHaveTextContent("Los incidentes no están disponibles. Volvé a intentar en unos minutos.");
  });
});

describe("Tipos de incidente", () => {
  it("explains why drainage types cannot be validated yet and saves factor, radius and default duration", async () => {
    await abrirAdmin("Tipos de incidente");
    expect(await screen.findByText(/Canal desbordado y sumidero tapado no se pueden validar hasta que cargues su factor de penalización y su radio/)).toBeInTheDocument();
    const sumidero = screen.getByRole("form", { name: "Tipo Sumidero tapado" });
    expect(within(sumidero).getByLabelText("Vigencia por defecto (horas)")).toHaveValue(24);
    expect(within(sumidero).getByLabelText(/Factor de penalización/)).toHaveValue(null);
    const bloqueada = screen.getByRole("form", { name: "Tipo Calle bloqueada" });
    expect(within(bloqueada).queryByLabelText(/Factor de penalización/)).not.toBeInTheDocument();

    fireEvent.change(within(sumidero).getByLabelText(/Factor de penalización/), { target: { value: "3000" } });
    fireEvent.change(within(sumidero).getByLabelText("Radio de penalización (m)"), { target: { value: "150" } });
    fireEvent.change(within(sumidero).getByLabelText("Vigencia por defecto (horas)"), { target: { value: "12" } });
    fireEvent.click(within(sumidero).getByRole("button", { name: "Guardar tipo" }));
    await waitFor(() => expect(enviados("PUT")).toEqual([["/api/admin/tipos-incidente/2", { factorPenalizacion: 3000, radioPenalizacionM: 150, vigenciaPorDefectoHoras: 12 }]]));
    expect(await within(sumidero).findByText("Guardado: factor 3000 (×3), radio 150 m, vigencia 12 h.")).toBeInTheDocument();
  });

  it("shows the API validation message (factor of 1000 or more) as returned", async () => {
    respuestas["PUT /api/admin/tipos-incidente/2"] = { status: 400, body: { detail: "El factor de penalización va en milésimas y debe ser 1000 o más." } };
    await abrirAdmin("Tipos de incidente");
    const sumidero = await screen.findByRole("form", { name: "Tipo Sumidero tapado" });
    fireEvent.change(within(sumidero).getByLabelText(/Factor de penalización/), { target: { value: "999" } });
    fireEvent.click(within(sumidero).getByRole("button", { name: "Guardar tipo" }));
    expect(await within(sumidero).findByRole("alert")).toHaveTextContent("El factor de penalización va en milésimas y debe ser 1000 o más.");
  });
});

describe("Cuentas y roles", () => {
  it("searches accounts, shows the role history and changes the roles", async () => {
    await abrirAdmin("Cuentas y roles");
    fireEvent.change(await screen.findByLabelText("Buscar por nombre o correo"), { target: { value: "ana" } });
    fireEvent.click(screen.getByRole("button", { name: "Buscar" }));
    await waitFor(() => expect(fetchMock.mock.calls.map(([u]) => String(u))).toContain("/api/admin/cuentas?q=ana&page=1&pageSize=20"));
    const lista = screen.getByRole("list", { name: "Cuentas" });
    fireEvent.click(within(lista).getByRole("button", { name: /Ana Rojas/ }));
    const detalle = await screen.findByRole("region", { name: "Cuenta Ana Rojas" });
    const historial = await within(detalle).findByRole("list", { name: "Historial de roles" });
    expect(within(historial).getAllByRole("listitem").map((li) => li.textContent)).toEqual([
      "01/12/2026 10:00 · Asignado Ciudadano · por el sistema",
      "02/12/2026 10:30 · Asignado Validador · por Admin Uno (vos)",
    ]);
    expect(within(detalle).getByLabelText("Validador")).toBeChecked();
    fireEvent.click(within(detalle).getByLabelText("Validador"));
    fireEvent.click(within(detalle).getByLabelText("Cuadrilla"));
    fireEvent.click(within(detalle).getByRole("button", { name: "Guardar roles" }));
    await waitFor(() => expect(enviados("PUT")).toEqual([["/api/admin/cuentas/c-ana/roles", { roles: ["Ciudadano", "Cuadrilla"] }]]));
    expect(await screen.findByText("Roles de Ana Rojas guardados: Ciudadano, Cuadrilla.")).toBeInTheDocument();
  });

  it("shows the last-administrator guard message as returned", async () => {
    respuestas["PUT /api/admin/cuentas/c-ana/roles"] = { status: 409, body: { detail: "No puede quedar Alerta Cruceña sin una persona administradora activa. Asigná el rol Administrador a otra cuenta antes de quitarlo." } };
    await abrirAdmin("Cuentas y roles");
    fireEvent.click(within(await screen.findByRole("list", { name: "Cuentas" })).getByRole("button", { name: /Ana Rojas/ }));
    const detalle = await screen.findByRole("region", { name: "Cuenta Ana Rojas" });
    fireEvent.click(within(detalle).getByRole("button", { name: "Guardar roles" }));
    expect(await within(detalle).findByRole("alert")).toHaveTextContent("No puede quedar Alerta Cruceña sin una persona administradora activa. Asigná el rol Administrador a otra cuenta antes de quitarlo.");
  });

  it("links a local user to an account and creates a local team account", async () => {
    await abrirAdmin("Cuentas y roles");
    fireEvent.click(within(await screen.findByRole("list", { name: "Cuentas" })).getByRole("button", { name: /Ana Rojas/ }));
    const detalle = await screen.findByRole("region", { name: "Cuenta Ana Rojas" });
    const vincular = within(detalle).getByRole("form", { name: "Vincular usuario local" });
    fireEvent.change(within(vincular).getByLabelText("Usuario local"), { target: { value: " ana.local " } });
    fireEvent.click(within(vincular).getByRole("button", { name: "Vincular usuario local" }));
    await waitFor(() => expect(enviados("PUT")).toEqual([["/api/admin/cuentas/c-ana/usuario-local", { login: "ana.local" }]]));
    expect(await within(detalle).findByText("Cuenta local vinculada: entra con Google o con su usuario local.")).toBeInTheDocument();

    const crear = screen.getByRole("form", { name: "Crear cuenta local del equipo" });
    expect(within(crear).queryByLabelText("Ciudadano")).not.toBeInTheDocument();
    fireEvent.change(within(crear).getByLabelText("Usuario local"), { target: { value: "beto.local" } });
    fireEvent.click(within(crear).getByLabelText("Cuadrilla"));
    fireEvent.click(within(crear).getByRole("button", { name: "Crear cuenta local" }));
    await waitFor(() => expect(enviados("POST")).toEqual([["/api/admin/cuentas/local", { login: "beto.local", roles: ["Cuadrilla"] }]]));
    expect(await screen.findByText("Cuenta local de beto.local creada con los roles Cuadrilla.")).toBeInTheDocument();
  });

  it("shows the API message when a local user does not exist", async () => {
    respuestas["POST /api/admin/cuentas/local"] = { status: 404, body: { detail: "No existe un usuario local activo con ese nombre." } };
    await abrirAdmin("Cuentas y roles");
    const crear = await screen.findByRole("form", { name: "Crear cuenta local del equipo" });
    fireEvent.change(within(crear).getByLabelText("Usuario local"), { target: { value: "nadie" } });
    fireEvent.click(within(crear).getByLabelText("Validador"));
    fireEvent.click(within(crear).getByRole("button", { name: "Crear cuenta local" }));
    expect(await within(crear).findByRole("alert")).toHaveTextContent("No existe un usuario local activo con ese nombre.");
  });
});

describe("Nuevo integrante del equipo y filtro por rol (T51)", () => {
  const beto = { ...ana, id: "c-beto", email: "beto@example.com", nombre: "Beto Cuadrilla", roles: ["Ciudadano", "Cuadrilla"] };

  it("filters the accounts by role, «Cuadrillas» included", async () => {
    cuentas = [ana, beto];
    await abrirAdmin("Cuentas y roles");
    const lista = await screen.findByRole("list", { name: "Cuentas" });
    expect(within(lista).getAllByRole("button")).toHaveLength(2);
    const filtro = screen.getByLabelText("Filtrar por rol");
    expect(within(filtro).getAllByRole("option").map((o) => o.textContent)).toEqual(["Todas las cuentas", "Cuadrillas", "Validadores", "Administradores", "Ciudadanos"]);
    fireEvent.change(filtro, { target: { value: "Cuadrilla" } });
    await waitFor(() => expect(fetchMock.mock.calls.map(([u]) => String(u))).toContain("/api/admin/cuentas?rol=Cuadrilla&page=1&pageSize=20"));
    await waitFor(() => expect(within(screen.getByRole("list", { name: "Cuentas" })).getAllByRole("button")).toHaveLength(1));
    expect(within(screen.getByRole("list", { name: "Cuentas" })).getByRole("button", { name: /Beto Cuadrilla/ })).toBeInTheDocument();
  });

  it("creates a team member with Cuadrilla by default and tells how they enter", async () => {
    await abrirAdmin("Cuentas y roles");
    const form = await screen.findByRole("form", { name: "Nuevo integrante del equipo" });
    expect(within(form).getByText(/con ese usuario y contraseña, o con Google usando el mismo correo/)).toBeInTheDocument();
    expect(within(form).getByLabelText("Cuadrilla")).toBeChecked();
    expect(within(form).getByLabelText("Validador")).not.toBeChecked();
    expect(within(form).queryByLabelText("Ciudadano")).not.toBeInTheDocument();
    expect(within(form).getByLabelText("Contraseña inicial")).toHaveAttribute("type", "password");
    fireEvent.change(within(form).getByLabelText("Correo"), { target: { value: "Marta.Rios@example.com" } });
    fireEvent.change(within(form).getByLabelText("Nombre y apellido"), { target: { value: "Marta Ríos" } });
    fireEvent.change(within(form).getByLabelText("Contraseña inicial"), { target: { value: "Cuadrilla-Segura-2026!" } });
    const listados = fetchMock.mock.calls.filter(([u]) => String(u).startsWith("/api/admin/cuentas?")).length;
    fireEvent.click(within(form).getByRole("button", { name: "Crear integrante" }));
    await waitFor(() => expect(enviados("POST")).toEqual([["/api/admin/cuentas/equipo", { email: "Marta.Rios@example.com", nombre: "Marta Ríos", password: "Cuadrilla-Segura-2026!", roles: ["Cuadrilla"] }]]));
    expect(await screen.findByText("Listo: Marta Ríos (Cuadrilla) ya puede entrar con el usuario marta.rios@example.com y la contraseña inicial, o con Google usando marta.rios@example.com.")).toBeInTheDocument();
    expect(within(form).getByLabelText("Contraseña inicial")).toHaveValue("");
    expect(within(form).getByLabelText("Correo")).toHaveValue("");
    await waitFor(() => expect(fetchMock.mock.calls.filter(([u]) => String(u).startsWith("/api/admin/cuentas?")).length).toBe(listados + 1));
  });

  it("sends an explicit local user and roles, and shows the API refusal as returned", async () => {
    respuestas["POST /api/admin/cuentas/equipo"] = { status: 409, body: { detail: "Ya existe un usuario local con ese nombre de usuario. Elegí otro o vinculá ese usuario a una cuenta existente." } };
    await abrirAdmin("Cuentas y roles");
    const form = await screen.findByRole("form", { name: "Nuevo integrante del equipo" });
    fireEvent.change(within(form).getByLabelText("Correo"), { target: { value: "beto@example.com" } });
    fireEvent.change(within(form).getByLabelText("Nombre y apellido"), { target: { value: "Beto" } });
    fireEvent.change(within(form).getByLabelText("Usuario local (opcional)"), { target: { value: "beto.local" } });
    fireEvent.change(within(form).getByLabelText("Contraseña inicial"), { target: { value: "Cuadrilla-Segura-2026!" } });
    fireEvent.click(within(form).getByLabelText("Validador"));
    fireEvent.click(within(form).getByRole("button", { name: "Crear integrante" }));
    await waitFor(() => expect(enviados("POST")).toEqual([["/api/admin/cuentas/equipo", { email: "beto@example.com", nombre: "Beto", login: "beto.local", password: "Cuadrilla-Segura-2026!", roles: ["Validador", "Cuadrilla"] }]]));
    expect(await within(form).findByRole("alert")).toHaveTextContent("Ya existe un usuario local con ese nombre de usuario. Elegí otro o vinculá ese usuario a una cuenta existente.");
    expect(within(form).getByLabelText("Contraseña inicial")).toHaveValue("Cuadrilla-Segura-2026!");
  });
});

describe("Umbrales de lluvia", () => {
  it("shows the uncalibrated state and saves a threshold with its source", async () => {
    await abrirAdmin("Umbrales de lluvia");
    expect(await screen.findByText("Ningún umbral está calibrado: la alerta pública queda en «Sin umbral calibrado» y no se envían avisos.")).toBeInTheDocument();
    const form = screen.getByRole("form", { name: "Umbrales de lluvia" });
    const amarilla = within(form).getByRole("group", { name: "Amarilla" });
    expect(within(amarilla).getByLabelText("Umbral (mm)")).toHaveValue(null);
    fireEvent.change(within(amarilla).getByLabelText("Umbral (mm)"), { target: { value: "30" } });
    fireEvent.change(within(amarilla).getByLabelText("Fuente histórica"), { target: { value: "Registro histórico 2015–2025" } });
    fireEvent.change(within(amarilla).getByLabelText("Fecha de calibración"), { target: { value: "2026-12-01" } });
    fireEvent.click(within(form).getByRole("button", { name: "Guardar umbrales" }));
    await waitFor(() => expect(enviados("PUT")).toEqual([["/api/admin/clima/umbrales", { umbrales: [
      { nivel: "Amarilla", umbralMm: 30, ventanaHoras: 24, fuente: "Registro histórico 2015–2025", fechaCalibracion: "2026-12-01" },
      { nivel: "Naranja", umbralMm: null, ventanaHoras: 24, fuente: null, fechaCalibracion: null },
      { nivel: "Roja", umbralMm: null, ventanaHoras: 24, fuente: null, fechaCalibracion: null },
    ] }]]));
    expect(await screen.findByText("Umbrales guardados.")).toBeInTheDocument();
    expect(screen.getByText("Hay umbrales calibrados: la alerta se calcula con ellos en cada lectura de Open-Meteo.")).toBeInTheDocument();
  });

  it("shows the API message when a threshold has no source", async () => {
    respuestas["PUT /api/admin/clima/umbrales"] = { status: 400, body: { detail: "Indicá la fuente histórica del umbral para el nivel Amarilla (no se permiten umbrales sin fuente)." } };
    await abrirAdmin("Umbrales de lluvia");
    const form = await screen.findByRole("form", { name: "Umbrales de lluvia" });
    fireEvent.change(within(within(form).getByRole("group", { name: "Amarilla" })).getByLabelText("Umbral (mm)"), { target: { value: "30" } });
    fireEvent.click(within(form).getByRole("button", { name: "Guardar umbrales" }));
    expect(await within(form).findByRole("alert")).toHaveTextContent("Indicá la fuente histórica del umbral para el nivel Amarilla (no se permiten umbrales sin fuente).");
  });

  it("polls Open-Meteo on demand and shows the new reading, or the API error", async () => {
    await abrirAdmin("Umbrales de lluvia");
    fireEvent.click(await screen.findByRole("button", { name: "Consultar Open-Meteo ahora" }));
    expect(await screen.findByText("Lectura nueva: Sin umbral calibrado. Sin umbral calibrado: los umbrales de lluvia todavía no fueron calibrados con eventos históricos.")).toBeInTheDocument();
    respuestas["POST /api/admin/clima/sondear"] = { status: 502, body: { detail: "No se pudo consultar Open-Meteo en este momento. Volvé a intentar en unos minutos." } };
    fireEvent.click(screen.getByRole("button", { name: "Consultar Open-Meteo ahora" }));
    expect(await screen.findByText("No se pudo consultar Open-Meteo en este momento. Volvé a intentar en unos minutos.")).toBeInTheDocument();
  });
});
