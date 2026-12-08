import { act, fireEvent, render, screen } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { AddressSearch } from "./AddressSearch";
import { ADDRESS_SEARCH_DEBOUNCE_MS } from "@/Infrastructure/Maps/photon";

const fetchMock = vi.fn();
beforeEach(() => {
  vi.useFakeTimers();
  fetchMock.mockReset().mockImplementation(() => Promise.resolve(new Response(JSON.stringify({ features: [
    { type: "Feature", properties: { osm_type: "W", osm_id: 9, name: "Plaza 24 de Septiembre", city: "Santa Cruz de la Sierra" }, geometry: { type: "Point", coordinates: [-63.1821, -17.7833] } },
  ] }), { status: 200 })));
  vi.stubGlobal("fetch", fetchMock);
});
afterEach(() => { vi.useRealTimers(); vi.unstubAllGlobals(); });

describe("AddressSearch", () => {
  it("waits for the user to stop typing before asking Photon once, then selects a result", async () => {
    const onSelect = vi.fn();
    render(<AddressSearch onSelect={onSelect} />);
    const input = screen.getByLabelText("Buscá una dirección");
    for (const value of ["p", "pl", "pla", "plaz", "plaza"]) {
      fireEvent.change(input, { target: { value } });
      await act(async () => { vi.advanceTimersByTime(ADDRESS_SEARCH_DEBOUNCE_MS - 50); });
    }
    expect(fetchMock).not.toHaveBeenCalled();
    await act(async () => { vi.advanceTimersByTime(ADDRESS_SEARCH_DEBOUNCE_MS); });
    expect(fetchMock).toHaveBeenCalledOnce();
    expect(new URL(fetchMock.mock.calls[0][0]).searchParams.get("q")).toBe("plaza");
    await act(async () => { await Promise.resolve(); await Promise.resolve(); });
    fireEvent.click(await vi.waitFor(() => screen.getByRole("option", { name: "Plaza 24 de Septiembre, Santa Cruz de la Sierra" })));
    expect(onSelect).toHaveBeenCalledWith({ id: "W9", label: "Plaza 24 de Septiembre, Santa Cruz de la Sierra", lat: -17.7833, lon: -63.1821 });
  });

  it("does not search with fewer than three characters", async () => {
    render(<AddressSearch onSelect={vi.fn()} />);
    fireEvent.change(screen.getByLabelText("Buscá una dirección"), { target: { value: "ab" } });
    await act(async () => { vi.advanceTimersByTime(ADDRESS_SEARCH_DEBOUNCE_MS * 3); });
    expect(fetchMock).not.toHaveBeenCalled();
  });
});
