/** A labelled list of «name: count» chips for the «Métricas» tab (T35). */
export function ConteosMetricas({ titulo, valores }: { titulo: string; valores: [string, number][] }) {
  return (
    <ul aria-label={titulo} className="m-0 flex list-none flex-wrap gap-2 p-0 text-sm">
      {valores.map(([nombre, cantidad]) => (
        <li key={nombre} className="rounded-lg border border-[var(--a-borde)] px-2 py-1">{`${nombre}: ${cantidad}`}</li>
      ))}
    </ul>
  );
}
