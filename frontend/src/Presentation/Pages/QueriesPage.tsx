import { useEffect, useRef, useState } from "react";
import { ChevronDown, ExternalLink, MapPin } from "lucide-react";
import { useNavigate } from "react-router-dom";
import { Skeleton } from "@/Presentation/Components/ui/skeleton";
import { InfoTooltip } from "@/Presentation/Components/ui/info-tooltip";
import { Tooltip } from "@/Presentation/Components/ui/tooltip";
import { AuthenticatedLayout } from "@/Presentation/Layouts/AuthenticatedLayout";
import { ExportMenu } from "@/Presentation/Components/ExportMenu";
import { ReportBuilderDialog } from "@/Presentation/Components/Reports/ReportBuilderDialog";
import { getLayers, getViaTypes, layerFields, searchAllLayers, searchLayer, FIXED_STATE_OPTIONS, DEFAULT_FIXED_STATE_LABELS, getFixedStateColor, type Layer, type LayerId, type SearchResult } from "@/Application/Services/layers";
import { searchStyles } from "./searchStyles";

const allLayers = "all" as const;
type LayerChoice = LayerId | typeof allLayers;
const layerLabels: Record<LayerId, string> = { CodigosFijos: "Códigos fijos", Lotes: "Lotes", Manzanas: "Manzanas", Vias: "Vías" };
const layerFilters: Record<LayerId, string[]> = {
  CodigosFijos: ["Estado", "IdLote"],
  Lotes: ["NroLote", "IdManzana"],
  Manzanas: ["UV", "MZA"],
  Vias: ["Nombre", "TipoVia"],
};
const idColumns: Record<LayerId, string> = { CodigosFijos: "IdCodigo", Lotes: "IdLote", Manzanas: "IdManzana", Vias: "IdVia" };
const PAGE_SIZE = 25;
const filterLabels: Record<string, string> = { Estado: "Estado", IdLote: "Filtrar por número de lote", NroLote: "Filtrar por número de lote", IdManzana: "Filtrar por manzana", UV: "Filtrar por UV", MZA: "Filtrar por manzana", Nombre: "Filtrar por nombre de vía", TipoVia: "Tipo de vía" };

export function QueriesPage() {
  const [layers, setLayers] = useState<Layer[]>([]);
  const [layerId, setLayerId] = useState<LayerChoice>(allLayers);
  const [viaTypes, setViaTypes] = useState<string[]>([]);
  const [query, setQuery] = useState("");
  const [filters, setFilters] = useState<Record<string, string>>({});
  const [items, setItems] = useState<SearchResult[]>([]);
  const [total, setTotal] = useState(0);
  const [page, setPage] = useState(1);
  const [searched, setSearched] = useState(false);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState("");
  const [exportError, setExportError] = useState("");
  const [builderOpen, setBuilderOpen] = useState(false);
  const requestId = useRef(0);
  const navigate = useNavigate();
  const fields = layerId === allLayers ? [] : layerFields[layerId];
  const filtersForLayer = layerId === allLayers ? [] : layerFilters[layerId];
  const exportRequest = layerId === allLayers || total === 0 ? null : { layer: layerId, q: query, filters, columns: [idColumns[layerId], ...fields], page, pageSize: PAGE_SIZE };

  useEffect(() => {
    getLayers()
      .then(setLayers)
      .catch((e) => setError(e instanceof Error ? e.message : "No se pudieron cargar las capas."));
    getViaTypes()
      .then(setViaTypes)
      .catch((e) => setError(e instanceof Error ? e.message : "No se pudieron cargar los tipos de vía."));
  }, []);

  useEffect(() => {
    const currentRequest = ++requestId.current;
    const timer = window.setTimeout(async () => {
      setLoading(true);
      setError("");
      try {
        const result = layerId === allLayers ? await searchAllLayers(query, page) : await searchLayer(layerId, query, filters, page);
        if (currentRequest !== requestId.current) return;
        setItems(result.data.items);
        setTotal(result.data.total);
        setSearched(true);
      } catch (e) {
        if (currentRequest === requestId.current) setError(e instanceof Error ? e.message : "No se pudo realizar la búsqueda.");
      } finally {
        if (currentRequest === requestId.current) setLoading(false);
      }
    }, 300);
    return () => window.clearTimeout(timer);
  }, [layerId, query, filters, page]);

  const chooseLayer = (value: LayerChoice) => {
    setLayerId(value);
    setQuery("");
    setFilters({});
    setItems([]);
    setPage(1);
    setSearched(false);
  };
  const updateFilter = (field: string, value: string) => {
    setFilters((previous) => ({ ...previous, [field]: value }));
    setPage(1);
  };
  const getGoogleMapsUrl = (item: SearchResult) => {
    if (!item.geometry) return null;
    try {
      const geo = item.geometry;
      let lat: number | null = null;
      let lng: number | null = null;

      if (geo.type === "Point" && Array.isArray(geo.coordinates) && geo.coordinates.length >= 2) {
        lng = Number(geo.coordinates[0]);
        lat = Number(geo.coordinates[1]);
      } else if (geo.type === "Polygon" && Array.isArray(geo.coordinates?.[0])) {
        const ring = geo.coordinates[0] as Array<[number, number]>;
        if (ring.length > 0) {
          let minX = ring[0][0];
          let maxX = ring[0][0];
          let minY = ring[0][1];
          let maxY = ring[0][1];
          for (const pt of ring) {
            if (pt[0] < minX) minX = pt[0];
            if (pt[0] > maxX) maxX = pt[0];
            if (pt[1] < minY) minY = pt[1];
            if (pt[1] > maxY) maxY = pt[1];
          }
          lng = (minX + maxX) / 2;
          lat = (minY + maxY) / 2;
        }
      } else if (geo.type === "LineString" && Array.isArray(geo.coordinates)) {
        const line = geo.coordinates as Array<[number, number]>;
        if (line.length > 0) {
          const mid = line[Math.floor(line.length / 2)];
          lng = mid[0];
          lat = mid[1];
        }
      }

      if (lat == null || lng == null || !Number.isFinite(lat) || !Number.isFinite(lng)) return null;
      if (Math.abs(lat) > 90 || Math.abs(lng) > 180) return null;
      return `https://www.google.com/maps/search/?api=1&query=${encodeURIComponent(`${lat},${lng}`)}`;
    } catch {
      return null;
    }
  };

  const openOnMap = (item: SearchResult) => {
    const targetLayer = item.layer ?? (layerId === allLayers ? undefined : layerId);
    if (targetLayer) navigate(`/map?layer=${encodeURIComponent(targetLayer)}&id=${encodeURIComponent(String(item.id))}`);
  };

  return (
    <AuthenticatedLayout activeItem="Consultas">
      <main className={searchStyles.page}>
        <header className={`${searchStyles.heading} flex items-center justify-between gap-4`}>
          <div className="flex flex-col gap-1">
            <h1 className="text-xl font-bold tracking-tight text-slate-900 sm:text-2xl">Consultas y filtros</h1>
            <p className="m-0 text-xs text-slate-500">Buscá entidades territoriales y consultá sus atributos en tiempo real.</p>
          </div>
          <div className="shrink-0">
            <ExportMenu request={exportRequest} disabledReason={layerId === allLayers ? "Elegí una capa para exportar sus resultados." : "No hay resultados para exportar."} onError={setExportError} onCustomReport={() => setBuilderOpen(true)} />
          </div>
        </header>
        <section className={searchStyles.panel} aria-label="Búsqueda de elementos">
          <div>
            <div className="flex items-center gap-2">
              <h2 className="text-sm font-semibold text-slate-900 tracking-tight">Filtros de búsqueda</h2>
              <InfoTooltip text="Seleccioná una capa e ingresá términos de búsqueda para filtrar la base de datos." />
            </div>
          </div>
          <div className={searchStyles.controls}>
            <label>
              <span className="flex items-center gap-1.5">
                Capa
                <InfoTooltip text="Elegí una capa específica o buscá simultáneamente en todo el catastro municipal." />
              </span>
              <span className="relative block">
                <select className="block h-9.5 w-full cursor-pointer appearance-none rounded-lg border border-slate-200 bg-white px-3 pr-9 text-xs font-medium text-slate-800 shadow-2xs outline-none transition hover:border-slate-300 focus:border-blue-600 focus:ring-3 focus:ring-blue-600/15 [&>option]:cursor-pointer" value={layerId} onChange={(e) => chooseLayer(e.target.value as LayerChoice)} aria-label="Capa de búsqueda">
                  <option value={allLayers}>Todas las capas</option>
                  {layers.map((layer) => (
                    <option key={layer.id} value={layer.id}>
                      {layer.label}
                    </option>
                  ))}
                </select>
                <ChevronDown className="pointer-events-none absolute right-3 top-1/2 -translate-y-1/2 text-slate-400" size={15} aria-hidden="true" />
              </span>
            </label>
            <label className={searchStyles.query}>
              <span className="flex items-center gap-1.5">
                Buscar por código, nombre, lote o vía
                <InfoTooltip text="Búsqueda por coincidencia de texto en identificadores, propietarios o direcciones." />
              </span>
              <input
                className="h-9.5 rounded-lg border border-slate-200 bg-white px-3 text-xs shadow-2xs outline-none transition hover:border-slate-300 focus:border-blue-600 focus:ring-3 focus:ring-blue-600/15"
                value={query}
                onChange={(e) => {
                  setQuery(e.target.value);
                  setPage(1);
                }}
                placeholder="Ingresá texto para buscar…"
              />
            </label>
            {filtersForLayer.map((field) => (
              <label key={field}>
                {filterLabels[field] ?? field}
                {field === "Estado" ? (
                  <span className="relative block">
                    <select className="block h-9.5 w-full cursor-pointer appearance-none rounded-lg border border-slate-200 bg-white px-3 pr-9 text-xs font-medium text-slate-800 shadow-2xs outline-none transition hover:border-slate-300 focus:border-blue-600 focus:ring-3 focus:ring-blue-600/15 [&>option]:cursor-pointer" value={filters[field] ?? ""} onChange={(e) => updateFilter(field, e.target.value)}>
                      <option value="">Todos los estados</option>
                      {FIXED_STATE_OPTIONS.map((state) => (
                        <option key={state.value} value={state.value}>
                          {state.label}
                        </option>
                      ))}
                    </select>
                    <ChevronDown className="pointer-events-none absolute right-3 top-1/2 -translate-y-1/2 text-slate-400" size={15} aria-hidden="true" />
                  </span>
                ) : field === "TipoVia" ? (
                  <span className="relative block">
                    <select className="block h-9.5 w-full cursor-pointer appearance-none rounded-lg border border-slate-200 bg-white px-3 pr-9 text-xs font-medium text-slate-800 shadow-2xs outline-none transition hover:border-slate-300 focus:border-blue-600 focus:ring-3 focus:ring-blue-600/15 [&>option]:cursor-pointer" value={filters[field] ?? ""} onChange={(e) => updateFilter(field, e.target.value)}>
                      <option value="">Todos</option>
                      {viaTypes.map((value) => (
                        <option key={value} value={value}>
                          {value}
                        </option>
                      ))}
                    </select>
                    <ChevronDown className="pointer-events-none absolute right-3 top-1/2 -translate-y-1/2 text-slate-400" size={15} aria-hidden="true" />
                  </span>
                ) : (
                  <input className="h-9.5 rounded-lg border border-slate-200 bg-white px-3 text-xs shadow-2xs outline-none transition hover:border-slate-300 focus:border-blue-600 focus:ring-3 focus:ring-blue-600/15" inputMode={field === "IdLote" || field === "IdManzana" || field === "NroLote" ? "numeric" : "text"} value={filters[field] ?? ""} onChange={(e) => updateFilter(field, e.target.value)} />
                )}
              </label>
            ))}
          </div>

          {error && (
            <p className={searchStyles.alert} role="alert">
              {error}
            </p>
          )}

          {exportError && (
            <p className={searchStyles.alert} role="alert">
              {exportError}
            </p>
          )}

          {loading && (
            <div role="status" aria-label="Buscando resultados" className="flex flex-1 flex-col min-h-0 pt-2">
              <div className={searchStyles.tableWrap}>
                <table className={searchStyles.table}>
                  <thead>
                    <tr>
                      {layerId === allLayers && <th className="col-shrink">Capa</th>}
                      <th className="col-id">ID</th>
                      {layerId === allLayers ? <th>Atributos</th> : fields.map((field) => <th key={field}>{field}</th>)}
                      <th className="col-actions">Acción</th>
                    </tr>
                  </thead>
                  <tbody>
                    {[1, 2, 3, 4, 5, 6, 7].map((row) => (
                      <tr key={`skeleton-${row}`}>
                        {layerId === allLayers && (
                          <td className="col-shrink">
                            <Skeleton className="h-4 w-20 rounded-md" />
                          </td>
                        )}
                        <td className="col-id">
                          <Skeleton className="h-4 w-12 rounded-sm" />
                        </td>
                        <td>
                          <Skeleton className="h-4 w-48 rounded-sm" />
                        </td>
                        <td className="col-actions">
                          <Skeleton className="ml-auto h-6 w-36 rounded-md" />
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
              <div className="flex shrink-0 items-center justify-between border-t border-slate-100 pt-3">
                <Skeleton className="h-4 w-36" />
                <Skeleton className="h-8 w-44 rounded-md" />
              </div>
            </div>
          )}

          {searched && !loading && !error && (
            <>
              {items.length === 0 ? (
                <div className="flex flex-1 items-center justify-center rounded-xl border border-dashed border-slate-200 p-8 text-center">
                  <p className="text-sm text-slate-500">No se encontraron resultados para los criterios seleccionados.</p>
                </div>
              ) : (
                <div className="flex flex-1 flex-col min-h-0 pt-2">
                  <div className={searchStyles.tableWrap}>
                    <table className={searchStyles.table}>
                      <thead>
                        <tr>
                          {layerId === allLayers && <th className="col-shrink">Capa</th>}
                          <th className="col-id">ID</th>
                          {layerId === allLayers ? <th>Atributos</th> : fields.map((field) => <th key={field}>{field}</th>)}
                          <th className="col-actions">Acción</th>
                        </tr>
                      </thead>
                      <tbody>
                        {items.map((item, index) => {
                          const itemLayer = item.layer ?? (layerId === allLayers ? undefined : layerId);
                          const displayFields = fields.length
                            ? fields
                            : itemLayer === "Manzanas"
                              ? ["UV", "MZA"]
                              : Object.keys(item.properties)
                                  .filter((key) => !key.startsWith("Id") && key !== "OBJECTID")
                                  .slice(0, 3);
                          return (
                            <tr key={`${itemLayer}-${item.id}-${index}`}>
                              {layerId === allLayers && (
                                <td className="col-shrink">
                                  <span className="inline-flex items-center rounded-md border border-slate-200 bg-slate-50 px-2 py-0.5 text-[11px] font-medium text-slate-700">{itemLayer ? layerLabels[itemLayer] : "—"}</span>
                                </td>
                              )}
                              <td className="col-id font-mono text-xs text-slate-500">{item.id}</td>
                              {layerId === allLayers ? (
                                <td className="text-slate-600">
                                  {displayFields
                                    .map((field) => {
                                      const val = item.properties[field];
                                      if (val == null) return "";
                                      if (field === "Estado" && itemLayer === "CodigosFijos") {
                                        const num = Number(val);
                                        return `Estado: ${DEFAULT_FIXED_STATE_LABELS[num] ?? num}`;
                                      }
                                      return `${field}: ${String(val)}`;
                                    })
                                    .filter(Boolean)
                                    .join(" · ") || "—"}
                                </td>
                              ) : (
                                displayFields.map((field) => {
                                  const val = item.properties[field];
                                  if (val == null)
                                    return (
                                      <td key={field} className="text-slate-400">
                                        —
                                      </td>
                                    );
                                  if (field === "Estado" && itemLayer === "CodigosFijos") {
                                    const num = Number(val);
                                    const label = DEFAULT_FIXED_STATE_LABELS[num] ?? `Estado ${num}`;
                                    const color = getFixedStateColor(num);
                                    return (
                                      <td key={field}>
                                        <span
                                          className="inline-flex items-center gap-1.5 rounded-full px-2.5 py-0.5 text-[11px] font-semibold tracking-wide border"
                                          style={{
                                            backgroundColor: `${color}15`,
                                            borderColor: `${color}35`,
                                            color: color,
                                          }}
                                        >
                                          <span className="size-1.5 rounded-full" style={{ backgroundColor: color }} aria-hidden="true" />
                                          {label}
                                        </span>
                                      </td>
                                    );
                                  }
                                  return (
                                    <td key={field} className="text-slate-700">
                                      {String(val)}
                                    </td>
                                  );
                                })
                              )}
                              <td className="col-actions">
                                <div className="inline-flex items-center justify-end gap-1.5">
                                  {getGoogleMapsUrl(item) && (
                                    <Tooltip content="Abrir en Google Maps" side="top">
                                      <a
                                        href={getGoogleMapsUrl(item)!}
                                        target="_blank"
                                        rel="noopener noreferrer"
                                        className="inline-flex items-center gap-1.5 rounded-md border border-slate-200 bg-white px-2 py-1 text-[11px] font-medium text-slate-700 shadow-2xs no-underline transition-colors hover:border-slate-300 hover:bg-slate-50 hover:text-slate-900"
                                      >
                                        <span>Google Maps</span>
                                        <ExternalLink size={12} className="text-slate-400" aria-hidden="true" />
                                      </a>
                                    </Tooltip>
                                  )}
                                  <Tooltip content="Ver en mapa interactivo" side="top">
                                    <button className={searchStyles.mapLink} type="button" onClick={() => openOnMap(item)}>
                                      <MapPin size={13} aria-hidden="true" />
                                      Ver en mapa
                                    </button>
                                  </Tooltip>
                                </div>
                              </td>
                            </tr>
                          );
                        })}
                      </tbody>
                    </table>
                  </div>

                  <div className="flex shrink-0 flex-wrap items-center justify-between gap-3 border-t border-slate-100 pt-3">
                    <p className="m-0 text-xs font-medium text-slate-500">
                      <span className="font-semibold text-slate-900">{total.toLocaleString("es-AR")}</span> resultados encontrados
                    </p>

                    <nav className="flex items-center gap-2" aria-label="Paginación de resultados">
                      <button type="button" className="inline-flex h-8 items-center justify-center rounded-md border border-slate-200 bg-white px-3 text-xs font-medium text-slate-700 shadow-2xs transition-colors hover:bg-slate-50 hover:text-slate-900 disabled:pointer-events-none disabled:opacity-40" disabled={page <= 1 || loading} onClick={() => setPage((value) => value - 1)}>
                        Anterior
                      </button>
                      <span className="px-2 text-xs font-medium text-slate-600">
                        Página <span className="font-semibold text-slate-900">{page}</span> de <span className="font-semibold text-slate-900">{Math.max(1, Math.ceil(total / PAGE_SIZE))}</span>
                      </span>
                      <button type="button" className="inline-flex h-8 items-center justify-center rounded-md border border-slate-200 bg-white px-3 text-xs font-medium text-slate-700 shadow-2xs transition-colors hover:bg-slate-50 hover:text-slate-900 disabled:pointer-events-none disabled:opacity-40" disabled={page * PAGE_SIZE >= total || loading} onClick={() => setPage((value) => value + 1)}>
                        Siguiente
                      </button>
                    </nav>
                  </div>
                </div>
              )}
            </>
          )}
        </section>
        <ReportBuilderDialog
          open={builderOpen}
          onOpenChange={setBuilderOpen}
          initial={{
            layer: layerId === allLayers ? undefined : layerId,
            q: query,
            filters,
          }}
        />
      </main>
    </AuthenticatedLayout>
  );
}
