import { describe, expect, it, vi } from "vitest";
import { MOTIVO_WASM_AUSENTE } from "./alertaWasmAusente";

// The package is not built in this test on purpose: `alerta-wasm` resolves to the stand-in vite.config.ts uses then.
vi.mock("alerta-wasm", async () => await import("./alertaWasmAusente"));

describe("cargarAlertaCore without the built package", () => {
  it("rejects with the command that builds it, and tries again on the next call", async () => {
    const { cargarAlertaCore } = await import("./alertaCore");
    await expect(cargarAlertaCore()).rejects.toThrow(MOTIVO_WASM_AUSENTE);
    expect(MOTIVO_WASM_AUSENTE).toContain("npm run wasm");
    const segundo = cargarAlertaCore();
    await expect(segundo).rejects.toThrow(MOTIVO_WASM_AUSENTE);
  });
});
