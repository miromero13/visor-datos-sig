import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { ServiciosAdmin } from "./ServiciosAdmin";
import { CategoriasServicioAdmin } from "./CategoriasServicioAdmin";

const json = (status: number, body: unknown) =>
  new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });

const tiposFixture = [
  { codigo: "Hospital", nombre: "Hospitales y centros de salud", descripcion: "Hospitales", icono: "hospital", colorHex: "#e11d48", enAccesibilidad: true, tagOsmQuery: '["amenity"="hospital"]', orden: 10, activo: true, esSistema: true, cantidad: 1 },
  { codigo: "Hidrante", nombre: "Hidrantes de agua", descripcion: "Hidrantes", icono: "droplet", colorHex: "#0284c7", enAccesibilidad: false, tagOsmQuery: '["emergency"="fire_hydrant"]', orden: 50, activo: true, esSistema: true, cantidad: 0 },
];

describe("ServiciosAdmin y CategoriasServicioAdmin", () => {
  let fetchMock: ReturnType<typeof vi.fn>;

  beforeEach(() => {
    fetchMock = vi.fn(async (input: string, init?: RequestInit) => {
      const url = String(input);
      const method = init?.method ?? "GET";
      if (url === "/api/admin/tipos-servicio" && method === "GET") return json(200, { data: { items: tiposFixture } });
      if (url === "/api/admin/tipos-servicio" && method === "POST") return json(201, { data: JSON.parse(String(init!.body)) });
      if (url.startsWith("/api/admin/servicios") && method === "GET") {
        return json(200, {
          data: {
            items: [
              { id: "1", idNumero: 1, tipo: "Hospital", nombre: "Hospital Japonés", lat: -17.78, lon: -63.16, direccion: "Av. Japón esq. 3.º Anillo", referenciaZona: "Zona Este", estadoOperativo: "Operativo", origen: "Manual", verificadoManual: true, activo: true, fuente: "Manual", fecha: "2026-12-09T00:00:00Z", osm: null },
            ],
            resumen: { total: 1, activos: 1, verificadosManuales: 1, conDireccion: 1 },
          },
        });
      }
      if (url === "/api/admin/servicios/geocodificar-inversa" && method === "POST") {
        return json(200, { data: { direccion: "Av. Cristo Redentor #210", referenciaZona: "Zona Norte", displayName: "Av. Cristo Redentor, Santa Cruz", enCache: false } });
      }
      if (url === "/api/admin/servicios" && method === "POST") {
        return json(201, { data: { id: "2", idNumero: 2, ...JSON.parse(String(init!.body)) } });
      }
      if (url === "/api/admin/servicios/sincronizar/previsualizar" && method === "POST") {
        return json(200, {
          data: {
            resumen: { totalConsultados: 2, nuevos: 1, actualizables: 0, protegidosManuales: 1, sinCambios: 0 },
            fuente: "OSM Overpass",
            consultadoEn: "2026-12-09T23:00:00Z",
            items: [
              { accion: "Nuevo", motivo: "Nuevo punto", osmTipo: "N", osmId: 777, tipo: "Hidrante", nombre: "Hidrante Plaza", lat: -17.783, lon: -63.182, direccion: "Calle Libertad", referenciaZona: "Centro", telefono: null, horario: null, metadatosJson: null, idExistente: null },
              { accion: "ProtegidoManual", motivo: "Verificado manualmente", osmTipo: "N", osmId: 888, tipo: "Hospital", nombre: "Hospital Japonés", lat: -17.78, lon: -63.16, direccion: "Otra", referenciaZona: null, telefono: null, horario: null, metadatosJson: null, idExistente: 1 },
            ],
          },
        });
      }
      if (url === "/api/admin/servicios/sincronizar/aplicar" && method === "POST") {
        return json(200, { data: { insertados: 1, actualizados: 0, omitidosProtegidos: 0 } });
      }
      return json(404, {});
    });
    vi.stubGlobal("fetch", fetchMock);
  });

  afterEach(() => vi.unstubAllGlobals());

  it("creates a manual service with reverse-geocoded address", async () => {
    render(<ServiciosAdmin />);
    expect(await screen.findByText("Hospital Japonés")).toBeInTheDocument();

    fireEvent.click(screen.getByRole("button", { name: "+ Agregar manual" }));
    fireEvent.change(screen.getByLabelText("Categoría del servicio"), { target: { value: "Hidrante" } });
    fireEvent.change(screen.getByPlaceholderText(/Hospital Japonés/i), { target: { value: "Hidrante 2do Anillo" } });
    fireEvent.click(screen.getByRole("button", { name: /Autocompletar dirección/i }));

    await waitFor(() => {
      expect(screen.getByDisplayValue("Av. Cristo Redentor #210")).toBeInTheDocument();
    });

    fireEvent.click(screen.getByRole("button", { name: "Crear punto en el mapa" }));

    await waitFor(() => {
      const post = fetchMock.mock.calls.find(([u, i]) => u === "/api/admin/servicios" && i?.method === "POST");
      expect(post).toBeDefined();
      const body = JSON.parse(String(post![1].body));
      expect(body.tipo).toBe("Hidrante");
      expect(body.direccion).toBe("Av. Cristo Redentor #210");
      expect(body.verificadoManual).toBe(true);
    });
  });

  it("previews OSM sync keeping manual records protected and imports only selected items", async () => {
    render(<ServiciosAdmin />);
    await screen.findByText("Hospital Japonés");

    fireEvent.click(screen.getByRole("button", { name: "Sincronizar desde OpenStreetMap" }));
    fireEvent.click(screen.getByRole("button", { name: "Consultar y previsualizar" }));

    expect(await screen.findByText("Hidrante Plaza")).toBeInTheDocument();
    expect(screen.getByText(/Protegidos manuales:/)).toBeInTheDocument();

    fireEvent.click(screen.getByRole("button", { name: "Importar 1 seleccionados" }));

    await waitFor(() => {
      const apply = fetchMock.mock.calls.find(([u, i]) => u === "/api/admin/servicios/sincronizar/aplicar" && i?.method === "POST");
      expect(apply).toBeDefined();
      const body = JSON.parse(String(apply![1].body));
      expect(body.items).toHaveLength(1);
      expect(body.items[0].osmId).toBe(777);
    });
  });

  it("creates a custom service category", async () => {
    render(<CategoriasServicioAdmin />);
    expect(await screen.findByText("Hospitales y centros de salud")).toBeInTheDocument();

    fireEvent.click(screen.getByRole("button", { name: "+ Nueva categoría" }));
    fireEvent.change(screen.getByPlaceholderText("Ej. Helipuerto"), { target: { value: "Helipuerto" } });
    fireEvent.change(screen.getByPlaceholderText("Ej. Helipuertos de emergencia"), { target: { value: "Helipuertos SCZ" } });
    fireEvent.click(screen.getByRole("button", { name: "Crear categoría" }));

    await waitFor(() => {
      const post = fetchMock.mock.calls.find(([u, i]) => u === "/api/admin/tipos-servicio" && i?.method === "POST");
      expect(post).toBeDefined();
      expect(JSON.parse(String(post![1].body)).codigo).toBe("Helipuerto");
    });
  });
});
