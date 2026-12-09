import { render, screen } from "@testing-library/react";
import { MemoryRouter } from "react-router-dom";
import { describe, expect, it, vi } from "vitest";
import { AuthenticatedLayout } from "./AuthenticatedLayout";

/** T34 (S5, S11): no invented support contact and no invented user name in the water-module layout. */

vi.mock("@/Presentation/Components/AuthProvider", () => ({ useAuth: () => ({ user: { id: 1, login: "operador1", name: "", roles: ["Operador"] }, logout: vi.fn() }) }));
vi.mock("@/Presentation/Components/Reports/ReportJobsNotice", () => ({ ReportJobsNotice: () => null }));

describe("AuthenticatedLayout (T34)", () => {
  it("has no support link to an invented address and shows the login when the account has no name", () => {
    const { container } = render(<MemoryRouter><AuthenticatedLayout activeItem="Inicio"><p>contenido</p></AuthenticatedLayout></MemoryRouter>);
    expect(screen.getByText("contenido")).toBeInTheDocument();
    expect(screen.queryByText("Soporte y ayuda")).not.toBeInTheDocument();
    expect(container.querySelector('a[href^="mailto:"]')).toBeNull();
    expect(container.innerHTML).not.toMatch(/example\.com/);
    expect(container.innerHTML).not.toMatch(/Lucía/);
    expect(screen.getAllByText("operador1").length).toBeGreaterThan(0);
  });
});
