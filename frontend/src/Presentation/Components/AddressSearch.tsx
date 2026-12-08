import { useEffect, useId, useState } from "react";
import { MapPin, Search } from "lucide-react";
import { ADDRESS_SEARCH_DEBOUNCE_MS, ADDRESS_SEARCH_MIN_LENGTH, searchAddresses, type AddressResult } from "@/Infrastructure/Maps/photon";

interface AddressSearchProps {
  onSelect: (result: AddressResult) => void;
  className?: string;
}

export function AddressSearch({ onSelect, className = "" }: AddressSearchProps) {
  const inputId = useId();
  const listId = useId();
  const [query, setQuery] = useState("");
  const [results, setResults] = useState<AddressResult[]>([]);
  const [status, setStatus] = useState<"idle" | "loading" | "done" | "error">("idle");
  const [error, setError] = useState("");

  useEffect(() => {
    const q = query.trim();
    if (q.length < ADDRESS_SEARCH_MIN_LENGTH) {
      setResults([]);
      setStatus("idle");
      return;
    }
    const controller = new AbortController();
    const timer = window.setTimeout(() => {
      setStatus("loading");
      searchAddresses(q, controller.signal)
        .then((items) => { if (!controller.signal.aborted) { setResults(items); setStatus("done"); } })
        .catch((cause) => {
          if (controller.signal.aborted || cause?.name === "AbortError") return;
          setError(cause instanceof Error ? cause.message : "No se pudo buscar la dirección.");
          setStatus("error");
        });
    }, ADDRESS_SEARCH_DEBOUNCE_MS);
    return () => { window.clearTimeout(timer); controller.abort(); };
  }, [query]);

  return (
    <div className={`relative ${className}`}>
      <label htmlFor={inputId} className="mb-1.5 block text-xs font-semibold text-slate-600">Buscá una dirección</label>
      <span className="relative block">
        <Search size={15} className="pointer-events-none absolute left-3 top-1/2 -translate-y-1/2 text-slate-400" aria-hidden="true" />
        <input
          id={inputId}
          type="search"
          role="combobox"
          aria-expanded={results.length > 0}
          aria-controls={listId}
          aria-autocomplete="list"
          autoComplete="off"
          value={query}
          onChange={(event) => setQuery(event.target.value)}
          placeholder="Calle, número, barrio o lugar…"
          className="h-10 w-full rounded-lg border border-slate-300 bg-white pl-9 pr-3 text-sm text-slate-900 outline-none transition placeholder:text-slate-400 focus:border-blue-600 focus:ring-2 focus:ring-blue-600/20"
        />
      </span>
      {status === "loading" && <p role="status" className="m-0 mt-1.5 text-xs text-slate-500">Buscando direcciones…</p>}
      {status === "error" && <p role="alert" className="m-0 mt-1.5 text-xs font-medium text-red-700">{error}</p>}
      {status === "done" && results.length === 0 && <p role="status" className="m-0 mt-1.5 text-xs text-slate-500">No encontramos direcciones con ese texto.</p>}
      {results.length > 0 && (
        <ul id={listId} role="listbox" aria-label="Direcciones encontradas" className="m-0 mt-1.5 max-h-64 list-none overflow-y-auto rounded-lg border border-slate-200 bg-white p-1 shadow-sm">
          {results.map((result) => (
            <li
              key={result.id}
              role="option"
              aria-selected={false}
              tabIndex={0}
              onClick={() => { onSelect(result); setResults([]); setStatus("idle"); }}
              onKeyDown={(event) => { if (event.key === "Enter" || event.key === " ") { event.preventDefault(); onSelect(result); setResults([]); setStatus("idle"); } }}
              className="flex cursor-pointer items-start gap-2 rounded-md px-2 py-2 text-xs text-slate-800 hover:bg-slate-50 focus-visible:bg-blue-50 focus-visible:outline-none"
            >
              <MapPin size={14} className="mt-0.5 shrink-0 text-slate-400" aria-hidden="true" />
              <span>{result.label}</span>
            </li>
          ))}
        </ul>
      )}
    </div>
  );
}
