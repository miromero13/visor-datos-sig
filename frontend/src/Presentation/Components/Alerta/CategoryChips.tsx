import { COLOR_CATEGORIA, COLOR_SIN_CATEGORIA, type CategoriaIncidentes } from "@/Application/Services/alertaPublic";

interface CategoryChipsProps {
  categorias: CategoriaIncidentes[];
  seleccionada: string | null;
  onSeleccionar: (categoria: string | null) => void;
}

/** Category filter of the public map (catalog §3.1 from `/api/public/tipos-incidente`). */
export function CategoryChips({ categorias, seleccionada, onSeleccionar }: CategoryChipsProps) {
  // Theme tokens (`estiloTema` on the page root); the dot keeps the category colour of the map.
  const base =
    "border-[var(--a-borde-fuerte)] bg-[var(--a-control)] text-[var(--a-texto)] hover:bg-[var(--a-hover)] " +
    "aria-pressed:border-[var(--a-acento)] aria-pressed:bg-[var(--a-acento)] aria-pressed:text-[var(--a-tinta-acento)]";
  const chip = `inline-flex min-h-9 items-center gap-2 rounded-full border px-3 text-sm font-medium transition ${base}`;
  return (
    <div role="group" aria-label="Filtrar por categoría" className="flex flex-wrap gap-2">
      <button type="button" className={chip} aria-pressed={seleccionada === null} onClick={() => onSeleccionar(null)}>Todas</button>
      {categorias.map((categoria) => (
        <button key={categoria.categoria} type="button" className={chip} aria-pressed={seleccionada === categoria.categoria} onClick={() => onSeleccionar(categoria.categoria)}>
          <span aria-hidden="true" className="size-2.5 rounded-full" style={{ background: COLOR_CATEGORIA[categoria.categoria] ?? COLOR_SIN_CATEGORIA }} />
          {categoria.nombre}
        </button>
      ))}
    </div>
  );
}
