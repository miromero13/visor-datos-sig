import { afterEach, describe, expect, it } from "vitest";
import { GOOGLE_GSI_SRC, loadGoogleIdentity, resetGoogleIdentityLoader } from "./googleIdentity";
import { completeGsiLoad, gsiScripts, resetGsi } from "@/test/googleIdentityMock";

afterEach(() => {
  resetGsi();
  resetGoogleIdentityLoader();
});

describe("loadGoogleIdentity", () => {
  it("adds the Google Identity Services script once and resolves with google.accounts.id", async () => {
    const first = loadGoogleIdentity();
    const second = loadGoogleIdentity();
    expect(gsiScripts()).toHaveLength(1);
    expect(gsiScripts()[0].src).toBe(GOOGLE_GSI_SRC);
    expect(gsiScripts()[0].async).toBe(true);
    const google = completeGsiLoad();
    await expect(first).resolves.toMatchObject({ initialize: google.initialize });
    await expect(second).resolves.toMatchObject({ initialize: google.initialize });
  });

  it("rejects when the script cannot be loaded and allows a new attempt", async () => {
    const attempt = loadGoogleIdentity();
    gsiScripts()[0].dispatchEvent(new Event("error"));
    await expect(attempt).rejects.toThrow("No pudimos cargar el inicio de sesión con Google.");
    expect(gsiScripts()).toHaveLength(0);
    void loadGoogleIdentity().catch(() => undefined);
    expect(gsiScripts()).toHaveLength(1);
  });
});
