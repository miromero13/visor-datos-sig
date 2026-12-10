import { describe, expect, it, vi } from "vitest";
import {
  COLORES_SIMBOLO,
  FORMAS_SIMBOLO,
  PIXEL_RATIO_SIMBOLO,
  VARIANTES_SIMBOLO,
  formaIncidente,
  idSimbolo,
  imagenSimbolo,
  registrarSimbolosSala,
  varianteIncidente,
} from "./salaSimbolos";
import type { Map as GLMap } from "maplibre-gl";

/** Map symbols per incident type of the Sala (T54, S29; design 01 `SHAPE`): icons drawn in code, no external sprite. */

const hex = (rgba: ArrayLike<number>) => `#${[0, 1, 2].map((i) => rgba[i].toString(16).padStart(2, "0")).join("")}`;
/** RGBA of the pixel at logical offset (dx, dy) from the icon center. */
function pixel(img: { width: number; data: Uint8Array }, dx: number, dy: number) {
  const x = Math.floor(img.width / 2 + dx * PIXEL_RATIO_SIMBOLO);
  const y = Math.floor(img.width / 2 + dy * PIXEL_RATIO_SIMBOLO);
  const i = (y * img.width + x) * 4;
  return img.data.slice(i, i + 4);
}
const opaco = (p: ArrayLike<number>) => p[3] === 255;
const vacio = (p: ArrayLike<number>) => p[3] === 0;

describe("formaIncidente", () => {
  it("gives each incident type its shape, by display name or by code, accent and case insensitive", () => {
    expect(formaIncidente("Calle anegada")).toBe("circulo");
    expect(formaIncidente("Sumidero tapado")).toBe("cuadrado");
    expect(formaIncidente("Canal desbordado")).toBe("rombo");
    expect(formaIncidente("Calle bloqueada")).toBe("triangulo");
    expect(formaIncidente("CalleAnegada")).toBe("circulo");
    expect(formaIncidente("SumideroTapado")).toBe("cuadrado");
    expect(formaIncidente("CANAL DESBORDADO")).toBe("rombo");
    expect(formaIncidente("calle-bloqueada")).toBe("triangulo");
  });

  it("falls back to a circle for any other or missing type", () => {
    expect(formaIncidente("Semáforo apagado")).toBe("circulo");
    expect(formaIncidente(null)).toBe("circulo");
    expect(formaIncidente(undefined)).toBe("circulo");
    expect(formaIncidente("")).toBe("circulo");
  });
});

describe("varianteIncidente", () => {
  it("outlines a pending report and fills the others by state", () => {
    expect(varianteIncidente("Pendiente")).toBe("pendiente");
    expect(varianteIncidente("Validado")).toBe("validado");
    expect(varianteIncidente("Derivado")).toBe("derivado");
    expect(["Resuelto", "Rechazado", "Expirado", "Fusionado", "otro"].map(varianteIncidente)).toEqual(["cerrado", "cerrado", "cerrado", "cerrado", "cerrado"]);
  });
});

describe("imagenSimbolo", () => {
  it("is a square RGBA image at the symbol pixel ratio", () => {
    const img = imagenSimbolo("circulo", "pendiente");
    expect(img.width).toBe(img.height);
    expect(img.width).toBe(18 * PIXEL_RATIO_SIMBOLO);
    expect(img.data).toBeInstanceOf(Uint8Array);
    expect(img.data.length).toBe(img.width * img.height * 4);
  });

  it("fills the center with the variant fill and the edge with its stroke; corners stay transparent", () => {
    const pendiente = imagenSimbolo("circulo", "pendiente");
    expect(hex(pixel(pendiente, 0, 0))).toBe(COLORES_SIMBOLO.pendiente.relleno);
    expect(opaco(pixel(pendiente, 0, 0))).toBe(true);
    expect(hex(pixel(pendiente, 5.4, 0))).toBe(COLORES_SIMBOLO.pendiente.borde);
    expect(vacio(pixel(pendiente, -8.5, -8.5))).toBe(true);
    const validado = imagenSimbolo("circulo", "validado");
    expect(hex(pixel(validado, 0, 0))).toBe(COLORES_SIMBOLO.validado.relleno);
    expect(COLORES_SIMBOLO.pendiente.borde).toBe("#5fd4e6");
    expect(COLORES_SIMBOLO.validado.relleno).toBe("#ff6b6b");
  });

  it("draws a different silhouette for each shape", () => {
    const dentro = (forma: Parameters<typeof imagenSimbolo>[0], dx: number, dy: number) => !vacio(pixel(imagenSimbolo(forma, "validado"), dx, dy));
    // A point near the corner of the square is outside the circle and the diamond.
    expect(dentro("cuadrado", 4.4, 4.4)).toBe(true);
    expect(dentro("circulo", 4.4, 4.4)).toBe(false);
    expect(dentro("rombo", 4.4, 4.4)).toBe(false);
    // The diamond reaches further along the axes than the square.
    expect(dentro("rombo", 6.4, 0)).toBe(true);
    expect(dentro("cuadrado", 6.4, 0)).toBe(false);
    // The triangle points up: its apex is inside, the same distance below the center is not.
    expect(dentro("triangulo", 0, -5.5)).toBe(true);
    expect(dentro("triangulo", 0, 5.5)).toBe(false);
  });
});

describe("registrarSimbolosSala", () => {
  it("adds every shape × variant once, at the symbol pixel ratio", () => {
    const imagenes = new Set<string>();
    const map = {
      hasImage: vi.fn((id: string) => imagenes.has(id)),
      addImage: vi.fn((id: string, _imagen: unknown, _opciones: unknown) => { imagenes.add(id); }),
    };
    registrarSimbolosSala(map as unknown as GLMap);
    expect(map.addImage).toHaveBeenCalledTimes(FORMAS_SIMBOLO.length * VARIANTES_SIMBOLO.length);
    expect(imagenes.has(idSimbolo("triangulo", "pendiente"))).toBe(true);
    expect(idSimbolo("rombo", "validado")).toBe("sala-simbolo-rombo-validado");
    expect(map.addImage.mock.calls[0][2]).toEqual({ pixelRatio: PIXEL_RATIO_SIMBOLO });
    registrarSimbolosSala(map as unknown as GLMap);
    expect(map.addImage).toHaveBeenCalledTimes(FORMAS_SIMBOLO.length * VARIANTES_SIMBOLO.length);
  });

  it("does nothing on a map without image support", () => {
    expect(() => registrarSimbolosSala({} as GLMap)).not.toThrow();
  });
});
