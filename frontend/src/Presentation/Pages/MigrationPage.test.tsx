import { render, screen } from "@testing-library/react";
import { MemoryRouter } from "react-router-dom";
import { describe, expect, it, vi } from "vitest";
import { MigrationPage } from "./MigrationPage";
import * as migrations from "@/Application/Services/migrations";

/** T34 (S11): the migration page no longer offers the "solo demostración" fixed-code state simulation. */

vi.mock("@/Presentation/Layouts/AuthenticatedLayout", () => ({ AuthenticatedLayout: ({ children }: { children: React.ReactNode }) => <>{children}</> }));
vi.mock("@/Presentation/Components/AuthProvider", () => ({ useAuth: () => ({ user: { id: 1, login: "admin", name: "Admin", roles: ["Administrador"] } }) }));

describe("MigrationPage without demo simulation (T34)", () => {
  it("shows the real SHP migration steps and no simulation button, section or client call", () => {
    render(<MemoryRouter><MigrationPage /></MemoryRouter>);
    expect(screen.getByRole("heading", { name: /2\. Validar y revisar/ })).toBeInTheDocument();
    expect(screen.queryByText(/Simulación de estados/i)).not.toBeInTheDocument();
    expect(screen.queryByText(/demostración/i)).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /Simular/i })).not.toBeInTheDocument();
    expect("simulateFixedCodeStates" in migrations).toBe(false);
  });
});
