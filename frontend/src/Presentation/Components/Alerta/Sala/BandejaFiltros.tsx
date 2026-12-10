import { ESTADOS_INCIDENTE, type FiltroBandeja } from "@/Application/Services/alertaEquipo";
import type { CatalogoIncidentes } from "@/Application/Services/alertaPublic";
import { sala } from "./salaStyles";

interface BandejaFiltrosProps {
  filtro: FiltroBandeja;
  catalogo: CatalogoIncidentes | null;
  onCambiar: (filtro: FiltroBandeja) => void;
}

/** Inbox filters: states (several), category and type. */
export function BandejaFiltros({ filtro, catalogo, onCambiar }: BandejaFiltrosProps) {
  const tipos = (catalogo?.categorias ?? []).filter((c) => !filtro.categoria || c.categoria === filtro.categoria).flatMap((c) => c.tipos);
  const alternar = (estado: string) => {
    const estados = filtro.estados.includes(estado) ? filtro.estados.filter((e) => e !== estado) : [...filtro.estados, estado];
    if (estados.length) onCambiar({ ...filtro, estados: ESTADOS_INCIDENTE.filter((e) => estados.includes(e)) });
  };
  return (
    <div className="grid gap-3">
      <div role="group" aria-label="Estados" className="flex flex-wrap gap-1.5">
        {ESTADOS_INCIDENTE.map((estado) => (
          <button
            key={estado}
            type="button"
            aria-pressed={filtro.estados.includes(estado)}
            onClick={() => alternar(estado)}
            className="h-8 rounded-full border border-[var(--a-borde-fuerte)] px-3 text-xs font-medium text-[var(--a-tenue)] aria-pressed:border-[var(--a-acento)] aria-pressed:bg-[var(--a-acento)]/15 aria-pressed:text-[var(--a-texto)]"
          >
            {estado}
          </button>
        ))}
      </div>
      <div className="grid grid-cols-2 gap-2">
        <label className="grid gap-1">
          <span className={sala.label}>Categoría</span>
          <select className={sala.control} value={filtro.categoria ?? ""} onChange={(event) => onCambiar({ ...filtro, categoria: event.target.value || null, idTipo: null })}>
            <option value="">Todas</option>
            {(catalogo?.categorias ?? []).map((c) => <option key={c.categoria} value={c.categoria}>{c.nombre}</option>)}
          </select>
        </label>
        <label className="grid gap-1">
          <span className={sala.label}>Tipo</span>
          <select className={sala.control} value={filtro.idTipo ?? ""} onChange={(event) => onCambiar({ ...filtro, idTipo: event.target.value ? Number(event.target.value) : null })}>
            <option value="">Todos</option>
            {tipos.map((t) => <option key={t.idTipo} value={t.idTipo}>{t.nombre}</option>)}
          </select>
        </label>
      </div>
    </div>
  );
}
