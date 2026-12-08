import { afterEach, describe, expect, it, vi } from "vitest";
import { configureSessionExpiry, getSession } from "./auth";

afterEach(() => {
  vi.unstubAllGlobals();
  window.history.pushState({}, "", "/");
});

describe("water-module session expiry on the Alerta Cruceña panel", () => {
  it("does not send /panel visitors to the water-module login", async () => {
    window.history.pushState({}, "", "/panel");
    const expired = vi.fn();
    configureSessionExpiry(expired);
    vi.stubGlobal("fetch", vi.fn().mockResolvedValue(new Response("{}", { status: 401 })));
    await expect(getSession()).rejects.toThrow();
    expect(expired).not.toHaveBeenCalled();
  });
});
