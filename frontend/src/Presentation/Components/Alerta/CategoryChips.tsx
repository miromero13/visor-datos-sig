import { COLOR_CATEGORIA, COLOR_SIN_CATEGORIA, type CategoriaIncidentes } from "@/Application/Services/alertaPublic";

interface CategoryChipsProps {
  categorias: CategoriaIncidentes[];
  seleccionada: string | null;
  onSeleccionar: (categoria: string | null) => void;
  oscuro?: boolean;
}

/** Category filter of the public map (catalog §3.1 from `/api/public/tipos-incidente`). */
export function CategoryChips({ categorias, seleccionada, onSeleccionar, oscuro = false }: CategoryChipsProps) {
  const base = oscuro
    ? "border-white/20 text-[#f2f5f8] aria-pressed:border-[#ffd166] aria-pressed:bg-[#ffd166] aria-pressed:text-[#1d1400]"
    : "border-slate-300 bg-white text-slate-700 aria-pressed:border-slate-900 aria-pressed:bg-slate-900 aria-pressed:text-white";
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
