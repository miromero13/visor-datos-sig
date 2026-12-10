/**
 * Short label of a crew on the map and in the list (design 01 shows a short id): the initials of its real name, at most
 * three letters («Cuadrilla Norte» → «CN»). Without a name, «C».
 */
export function inicialesCuadrilla(nombre: string | null | undefined): string {
  const palabras = (nombre ?? "").trim().split(/\s+/).filter((p) => /\p{L}|\d/u.test(p));
  if (!palabras.length) return "C";
  return palabras.slice(0, 3).map((p) => [...p].find((ch) => /\p{L}|\d/u.test(ch))!.toLocaleUpperCase("es")).join("");
}

/** Crew label (D10): the administrator's crew code (e.g. C-02) when set, falling back to initials. */
export function etiquetaCuadrilla(codigo: string | null | undefined, nombre: string | null | undefined): string {
  const limpio = codigo?.trim();
  return limpio || inicialesCuadrilla(nombre);
}
