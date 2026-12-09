import { render, screen } from "@testing-library/react";
import { MemoryRouter } from "react-router-dom";
import { describe, expect, it } from "vitest";
// @ts-expect-error Node built-ins are available in Vitest's Node environment.
import { readFileSync } from "node:fs";
import { App } from "@/App";
import { parseMarkdown } from "@/Presentation/Legal/markdown";

declare const process: { cwd(): string };
const read = (path: string) => readFileSync(`${process.cwd()}/${path}`, "utf8") as string;

describe("Alerta Cruceña legal drafts", () => {
  it("keeps the web copies identical to docs/fair/legal", () => {
    for (const name of ["aviso-de-privacidad.md", "condiciones-de-uso.md"])
      expect(read(`src/Presentation/Legal/${name}`), name).toBe(read(`../docs/fair/legal/${name}`));
  });

  it("renders the privacy notice at /privacidad as an unreviewed draft, with its retention table", () => {
    render(<MemoryRouter initialEntries={["/privacidad"]}><App /></MemoryRouter>);
    expect(screen.getByRole("heading", { level: 1, name: "Aviso de privacidad de Alerta Cruceña" })).toBeInTheDocument();
    expect(screen.getByRole("note")).toHaveTextContent("Borrador sin revisión legal.");
    expect(screen.getByText(/Borrador del equipo, sin revisión legal/)).toBeInTheDocument();
    expect(screen.getByRole("columnheader", { name: "Plazo" })).toBeInTheDocument();
    expect(screen.getByRole("cell", { name: "90 días; después se borran." })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /Volver al mapa/ })).toHaveAttribute("href", "/");
  });

  it("renders the terms at /condiciones", () => {
    render(<MemoryRouter initialEntries={["/condiciones"]}><App /></MemoryRouter>);
    expect(screen.getByRole("heading", { level: 1, name: "Condiciones de uso de Alerta Cruceña" })).toBeInTheDocument();
    expect(screen.getByText("Alerta Cruceña no es un servicio de emergencias.")).toBeInTheDocument();
  });

  it("parses the Markdown subset without HTML", () => {
    expect(parseMarkdown("## Título\n\n- uno\n  sigue\n- **dos** `x`\n\n<b>texto</b> [enlace](https://example.org)")).toEqual([
      { kind: "heading", level: 2, content: [{ kind: "text", text: "Título" }] },
      { kind: "list", items: [[{ kind: "text", text: "uno sigue" }], [{ kind: "strong", text: "dos" }, { kind: "text", text: " " }, { kind: "code", text: "x" }]] },
      { kind: "paragraph", content: [{ kind: "text", text: "<b>texto</b> " }, { kind: "link", text: "enlace", href: "https://example.org" }] },
    ]);
  });
});
