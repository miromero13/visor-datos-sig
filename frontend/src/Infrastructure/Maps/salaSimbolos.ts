import type { Map as GLMap } from "maplibre-gl";

/**
 * Incident symbols of the Sala map (design 01 `SHAPE`, T54): a shape per incident type and a fill per state, drawn in
 * code into RGBA images for MapLibre (`addImage`); no external sprite, nothing outside maps.devhooh.com and the API.
 * ○ Calle anegada · □ Sumidero tapado · ◇ Canal desbordado · △ Calle bloqueada · any other type: ○.
 */

export const FORMAS_SIMBOLO = ["circulo", "cuadrado", "rombo", "triangulo"] as const;
export type FormaSimbolo = (typeof FORMAS_SIMBOLO)[number];
export const VARIANTES_SIMBOLO = ["pendiente", "validado", "derivado", "cerrado"] as const;
export type VarianteSimbolo = (typeof VARIANTES_SIMBOLO)[number];

/** Pixel ratio of the generated images: crisp on high-density screens, scaled down by MapLibre on others. */
export const PIXEL_RATIO_SIMBOLO = 2;
/** Logical size of every icon (px): room for the largest shape plus antialiasing. */
const TAMANO_LOGICO = 18;

/** Design 01: pending = map background with accent outline; validated = block red; derived = violet; closed = grey. */
export const COLORES_SIMBOLO: Record<VarianteSimbolo, { relleno: string; borde: string | null }> = {
  pendiente: { relleno: "#0d1116", borde: "#5fd4e6" },
  validado: { relleno: "#ff6b6b", borde: "#2a0b0b" },
  derivado: { relleno: "#b28dff", borde: "#1d1230" },
  cerrado: { relleno: "#6b7885", borde: null },
};

/** Shape radius (logical px): pending reports are slightly larger, like the artboard (5 vs 4.4). */
const RADIO: Record<VarianteSimbolo, number> = { pendiente: 6, validado: 5.5, derivado: 5.5, cerrado: 5 };
const GROSOR_BORDE = 1.6;

const clave = (texto: string) => texto.normalize("NFD").replace(/[\u0300-\u036f]/g, "").toLowerCase().replace(/[^a-z0-9]/g, "");
const FORMA_POR_TIPO: Record<string, FormaSimbolo> = {
  calleanegada: "circulo",
  sumiderotapado: "cuadrado",
  canaldesbordado: "rombo",
  callebloqueada: "triangulo",
};

/** Shape of an incident type, by display name («Calle anegada») or code («CalleAnegada»); circle for anything else. */
export function formaIncidente(tipo: string | null | undefined): FormaSimbolo {
  return FORMA_POR_TIPO[clave(tipo ?? "")] ?? "circulo";
}

/** Fill of an incident state: outlined while pending, filled once validated or derived, grey when closed. */
export function varianteIncidente(estado: string): VarianteSimbolo {
  if (estado === "Pendiente") return "pendiente";
  if (estado === "Validado") return "validado";
  if (estado === "Derivado") return "derivado";
  return "cerrado";
}

export const idSimbolo = (forma: FormaSimbolo, variante: VarianteSimbolo) => `sala-simbolo-${forma}-${variante}`;

type Vertice = [number, number];
/** Vertices (logical px, y down, clockwise on screen) of the polygon shapes for radius r. */
function vertices(forma: Exclude<FormaSimbolo, "circulo">, r: number): Vertice[] {
  if (forma === "cuadrado") { const h = r * 0.9; return [[-h, -h], [h, -h], [h, h], [-h, h]]; }
  if (forma === "rombo") { const h = r * 1.25; return [[0, -h], [h, 0], [0, h], [-h, 0]]; }
  return [[0, -r * 1.2], [r * 1.1, r * 0.9], [-r * 1.1, r * 0.9]];
}

/** Signed distance to a convex polygon (positive inside): exact inside, a close bound outside (enough for antialiasing). */
function distanciaPoligono(v: Vertice[], x: number, y: number): number {
  let d = Infinity;
  for (let i = 0; i < v.length; i++) {
    const [ax, ay] = v[i];
    const [bx, by] = v[(i + 1) % v.length];
    const ex = bx - ax, ey = by - ay;
    const largo = Math.hypot(ex, ey);
    // Inward normal of a clockwise (screen) polygon edge.
    const nx = -ey / largo, ny = ex / largo;
    d = Math.min(d, (x - ax) * nx + (y - ay) * ny);
  }
  return d;
}

const rgb = (hex: string): [number, number, number] => [1, 3, 5].map((i) => parseInt(hex.slice(i, i + 2), 16)) as [number, number, number];
const recortar = (v: number) => Math.min(1, Math.max(0, v));

export interface ImagenSimbolo { width: number; height: number; data: Uint8Array }

/** RGBA image (unpremultiplied) of a shape in a variant, with a one-pixel antialiased edge and its stroke inside the shape. */
export function imagenSimbolo(forma: FormaSimbolo, variante: VarianteSimbolo, pixelRatio = PIXEL_RATIO_SIMBOLO): ImagenSimbolo {
  const lado = TAMANO_LOGICO * pixelRatio;
  const data = new Uint8Array(lado * lado * 4);
  const r = RADIO[variante];
  const { relleno, borde } = COLORES_SIMBOLO[variante];
  const cRelleno = rgb(relleno);
  const cBorde = borde ? rgb(borde) : cRelleno;
  const grosor = borde ? GROSOR_BORDE * pixelRatio : 0;
  const poligono = forma === "circulo" ? null : vertices(forma, r);
  for (let py = 0; py < lado; py++) {
    for (let px = 0; px < lado; px++) {
      // Pixel center in logical px from the icon center.
      const x = (px + 0.5) / pixelRatio - TAMANO_LOGICO / 2;
      const y = (py + 0.5) / pixelRatio - TAMANO_LOGICO / 2;
      const dLogico = poligono ? distanciaPoligono(poligono, x, y) : r - Math.hypot(x, y);
      const d = dLogico * pixelRatio;
      const cobertura = recortar(d + 0.5);
      if (cobertura === 0) continue;
      const interior = borde ? recortar(d - grosor + 0.5) : 1;
      const i = (py * lado + px) * 4;
      for (let c = 0; c < 3; c++) data[i + c] = Math.round(cBorde[c] + (cRelleno[c] - cBorde[c]) * interior);
      data[i + 3] = Math.round(cobertura * 255);
    }
  }
  return { width: lado, height: lado, data };
}

/** Adds every shape × variant image the symbol layers use, once per style (styles drop images when they change). */
export function registrarSimbolosSala(map: GLMap): void {
  if (typeof map.addImage !== "function" || typeof map.hasImage !== "function") return;
  for (const forma of FORMAS_SIMBOLO) {
    for (const variante of VARIANTES_SIMBOLO) {
      const id = idSimbolo(forma, variante);
      if (!map.hasImage(id)) map.addImage(id, imagenSimbolo(forma, variante), { pixelRatio: PIXEL_RATIO_SIMBOLO });
    }
  }
}
