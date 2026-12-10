import { useCallback, useEffect, useMemo, useState } from "react";
import {
  actualizarServicioAdmin,
  aplicarSyncServiciosAdmin,
  cambiarActivoServicioAdmin,
  crearServicioAdmin,
  geocodificarInversaAdmin,
  getServiciosAdmin,
  getTiposServicioAdmin,
  previsualizarSyncServiciosAdmin,
  type EstadoOperativoServicio,
  type ItemPrevisualizacionSyncApi,
  type RespuestaPrevisualizacionSyncApi,
  type ServicioPublicoApi,
  type TipoServicioCatalogoApi,
} from "@/Application/Services/alertaAnalisis";
import { SANTA_CRUZ_CENTER } from "@/Infrastructure/Maps/photon";
import { ui } from "@/Presentation/Components/Alerta/temaAlerta";
import { MiniMapaPicker } from "./MiniMapaPicker";

const ESTADOS: Array<{ valor: EstadoOperativoServicio; etiqueta: string }> = [
  { valor: "Operativo", etiqueta: "Operativo" },
  { valor: "Parcial", etiqueta: "Parcial" },
  { valor: "FueraDeServicio", etiqueta: "Fuera de servicio" },
  { valor: "PorVerificar", etiqueta: "Por verificar" },
];

const PAGE_SIZE = 40;

interface FormState {
  idEditando: number | null;
  tipo: string;
  nombre: string;
  lat: string;
  lon: string;
  direccion: string;
  referenciaZona: string;
  telefono: string;
  horario: string;
  estadoOperativo: EstadoOperativoServicio;
  notas: string;
  verificadoManual: boolean;
}

const formInicial = (tipoDefault = "Hospital"): FormState => ({
  idEditando: null,
  tipo: tipoDefault,
  nombre: "",
  lat: String(SANTA_CRUZ_CENTER.lat),
  lon: String(SANTA_CRUZ_CENTER.lon),
  direccion: "",
  referenciaZona: "",
  telefono: "",
  horario: "",
  estadoOperativo: "Operativo",
  notas: "",
  verificadoManual: true,
});

/**
 * Manual CRUD + public API (OpenStreetMap Overpass / Nominatim) sync for Santa Cruz critical services & POIs.
 */
export function ServiciosAdmin() {
  const [tipos, setTipos] = useState<TipoServicioCatalogoApi[]>([]);
  const [items, setItems] = useState<ServicioPublicoApi[]>([]);
  const [resumen, setResumen] = useState({ total: 0, activos: 0, verificadosManuales: 0, conDireccion: 0 });
  const [cargando, setCargando] = useState(true);
  const [error, setError] = useState("");
  const [anuncio, setAnuncio] = useState("");

  // Filters
  const [filtroTipo, setFiltroTipo] = useState("");
  const [filtroEstado, setFiltroEstado] = useState("");
  const [filtroOrigen, setFiltroOrigen] = useState("");
  const [busqueda, setBusqueda] = useState("");
  const [limite, setLimite] = useState(PAGE_SIZE);

  // Manual editor
  const [editorAbierto, setEditorAbierto] = useState(false);
  const [mostrarMapaPicker, setMostrarMapaPicker] = useState(false);
  const [form, setForm] = useState<FormState>(() => formInicial());
  const [guardando, setGuardando] = useState(false);
  const [geocodificando, setGeocodificando] = useState(false);

  // Overpass Sync wizard
  const [syncAbierto, setSyncAbierto] = useState(false);
  const [syncPreset, setSyncPreset] = useState<"gran-santa-cruz" | "santa-cruz">("gran-santa-cruz");
  const [syncTipos, setSyncTipos] = useState<string[]>([]);
  const [consultandoSync, setConsultandoSync] = useState(false);
  const [aplicandoSync, setAplicandoSync] = useState(false);
  const [preview, setPreview] = useState<RespuestaPrevisualizacionSyncApi | null>(null);
  const [seleccionSync, setSeleccionSync] = useState<Record<string, boolean>>({});

  const cargar = useCallback(async () => {
    setCargando(true);
    setError("");
    try {
      const [cat, lista] = await Promise.all([
        getTiposServicioAdmin(),
        getServiciosAdmin({
          tipo: filtroTipo || undefined,
          estado: filtroEstado || undefined,
          origen: filtroOrigen || undefined,
          q: busqueda.trim() || undefined,
          incluirInactivos: true,
        }),
      ]);
      setTipos(cat);
      setItems(lista.items);
      setResumen(lista.resumen);
      setSyncTipos((prev) => (prev.length > 0 ? prev : cat.filter((t) => t.activo && t.tagOsmQuery).map((t) => t.codigo)));
    } catch (err) {
      setError(err instanceof Error && err.message ? err.message : "No pudimos cargar los servicios.");
    } finally {
      setCargando(false);
    }
  }, [filtroTipo, filtroEstado, filtroOrigen, busqueda]);

  useEffect(() => {
    void cargar();
  }, [cargar]);

  const tiposPorCodigo = useMemo(() => {
    const mapa = new Map<string, TipoServicioCatalogoApi>();
    for (const t of tipos) mapa.set(t.codigo, t);
    return mapa;
  }, [tipos]);

  const abrirNuevo = () => {
    setForm(formInicial(tipos.find((t) => t.activo)?.codigo ?? "Hospital"));
    setEditorAbierto(true);
    setSyncAbierto(false);
    setMostrarMapaPicker(false);
    setAnuncio("");
    setError("");
  };

  const abrirEdicion = (s: ServicioPublicoApi) => {
    setForm({
      idEditando: s.idNumero ?? Number(s.id),
      tipo: s.tipo,
      nombre: s.nombre ?? "",
      lat: String(s.lat),
      lon: String(s.lon),
      direccion: s.direccion ?? "",
      referenciaZona: s.referenciaZona ?? "",
      telefono: s.telefono ?? "",
      horario: s.horario ?? "",
      estadoOperativo: s.estadoOperativo ?? "PorVerificar",
      notas: s.notas ?? "",
      verificadoManual: true,
    });
    setEditorAbierto(true);
    setSyncAbierto(false);
    setMostrarMapaPicker(false);
    setAnuncio("");
    setError("");
  };

  const autocompletarDireccion = async () => {
    const lat = Number(form.lat);
    const lon = Number(form.lon);
    if (!Number.isFinite(lat) || !Number.isFinite(lon)) {
      setError("Indicá latitud y longitud válidas antes de buscar la dirección.");
      return;
    }
    setGeocodificando(true);
    setError("");
    try {
      const res = await geocodificarInversaAdmin(lat, lon);
      if (res) {
        setForm((prev) => ({
          ...prev,
          direccion: res.direccion ?? prev.direccion,
          referenciaZona: res.referenciaZona ?? prev.referenciaZona,
        }));
        setAnuncio(res.direccion ? `Dirección encontrada: ${res.direccion}` : "No se encontró calle exacta; podés completarla a mano.");
      }
    } catch (err) {
      setError(err instanceof Error && err.message ? err.message : "No pudimos consultar la dirección.");
    } finally {
      setGeocodificando(false);
    }
  };

  const guardarManual = async (e: React.FormEvent) => {
    e.preventDefault();
    const lat = Number(form.lat);
    const lon = Number(form.lon);
    if (!form.nombre.trim() || !Number.isFinite(lat) || !Number.isFinite(lon)) {
      setError("Completá el nombre y coordenadas válidas.");
      return;
    }
    setGuardando(true);
    setError("");
    setAnuncio("");
    const payload = {
      tipo: form.tipo,
      nombre: form.nombre.trim(),
      lat,
      lon,
      direccion: form.direccion.trim() || null,
      referenciaZona: form.referenciaZona.trim() || null,
      telefono: form.telefono.trim() || null,
      horario: form.horario.trim() || null,
      estadoOperativo: form.estadoOperativo,
      notas: form.notas.trim() || null,
      verificadoManual: form.verificadoManual,
    };
    try {
      if (form.idEditando !== null) {
        await actualizarServicioAdmin(form.idEditando, payload);
        setAnuncio(`Actualizamos «${payload.nombre}» con su dirección y datos.`);
      } else {
        await crearServicioAdmin(payload);
        setAnuncio(`Agregamos «${payload.nombre}» al mapa.`);
      }
      setEditorAbierto(false);
      await cargar();
    } catch (err) {
      setError(err instanceof Error && err.message ? err.message : "No pudimos guardar el servicio.");
    } finally {
      setGuardando(false);
    }
  };

  const toggleActivo = async (s: ServicioPublicoApi) => {
    const id = s.idNumero ?? Number(s.id);
    try {
      await cambiarActivoServicioAdmin(id, !(s.activo ?? true));
      setAnuncio((s.activo ?? true) ? `Desactivamos «${s.nombre ?? s.tipo}».` : `Reactivamos «${s.nombre ?? s.tipo}».`);
      await cargar();
    } catch (err) {
      setError(err instanceof Error && err.message ? err.message : "No pudimos cambiar el estado.");
    }
  };

  const consultarSync = async () => {
    if (syncTipos.length === 0) {
      setError("Elegí al menos una categoría para consultar en OpenStreetMap.");
      return;
    }
    setConsultandoSync(true);
    setError("");
    setAnuncio("");
    setPreview(null);
    try {
      const resp = await previsualizarSyncServiciosAdmin({ tipos: syncTipos, preset: syncPreset });
      setPreview(resp);
      const sel: Record<string, boolean> = {};
      for (const it of resp.items) {
        if (it.accion === "Nuevo" || it.accion === "Actualizable") {
          sel[`${it.osmTipo}:${it.osmId}`] = true;
        }
      }
      setSeleccionSync(sel);
    } catch (err) {
      setError(err instanceof Error && err.message ? err.message : "No pudimos consultar OpenStreetMap.");
    } finally {
      setConsultandoSync(false);
    }
  };

  const importarSeleccionados = async () => {
    if (!preview) return;
    const elegidos: ItemPrevisualizacionSyncApi[] = preview.items.filter((it) => seleccionSync[`${it.osmTipo}:${it.osmId}`]);
    if (elegidos.length === 0) {
      setError("Seleccioná al menos un elemento para importar.");
      return;
    }
    setAplicandoSync(true);
    setError("");
    try {
      const res = await aplicarSyncServiciosAdmin(elegidos.map((it) => ({
        osmTipo: it.osmTipo,
        osmId: it.osmId,
        tipo: it.tipo,
        nombre: it.nombre,
        lat: it.lat,
        lon: it.lon,
        direccion: it.direccion,
        referenciaZona: it.referenciaZona,
        telefono: it.telefono,
        horario: it.horario,
        metadatosJson: it.metadatosJson,
      })));
      setAnuncio(`Sincronización completa: ${res.insertados} nuevos, ${res.actualizados} actualizados y ${res.omitidosProtegidos} protegidos por edición manual.`);
      setPreview(null);
      setSyncAbierto(false);
      await cargar();
    } catch (err) {
      setError(err instanceof Error && err.message ? err.message : "No pudimos aplicar la sincronización.");
    } finally {
      setAplicandoSync(false);
    }
  };

  const visibles = items.slice(0, limite);
  const seleccionadosCount = Object.values(seleccionSync).filter(Boolean).length;

  return (
    <div className="grid gap-4">
      <div className={`${ui.panel} grid gap-3 p-4`}>
        <div className="flex flex-wrap items-center justify-between gap-3">
          <div>
            <h2 className="m-0 text-base font-semibold">Servicios e infraestructura de Santa Cruz</h2>
            <p className={`m-0 text-xs ${ui.tenue}`}>
              Agregá hospitales, bomberos, hidrantes, colegios y cualquier otro punto manualmente o sincronizando desde OpenStreetMap.
            </p>
          </div>
          <div className="flex flex-wrap gap-2">
            <button type="button" className={ui.primario} onClick={abrirNuevo}>+ Agregar manual</button>
            <button
              type="button"
              className={ui.secundario}
              onClick={() => { setSyncAbierto((v) => !v); setEditorAbierto(false); setError(""); }}
            >
              {syncAbierto ? "Cerrar sincronización OSM" : "Sincronizar desde OpenStreetMap"}
            </button>
          </div>
        </div>

        <div className="grid grid-cols-2 gap-2 sm:grid-cols-4">
          <div className="rounded-lg border border-[var(--a-borde)] bg-[var(--a-control)] p-2.5 text-xs"><span className={ui.debil}>Total</span><strong className="block text-base">{resumen.total}</strong></div>
          <div className="rounded-lg border border-[var(--a-borde)] bg-[var(--a-control)] p-2.5 text-xs"><span className={ui.debil}>Activos</span><strong className="block text-base text-[var(--a-acento)]">{resumen.activos}</strong></div>
          <div className="rounded-lg border border-[var(--a-borde)] bg-[var(--a-control)] p-2.5 text-xs"><span className={ui.debil}>Con dirección</span><strong className="block text-base text-[var(--a-texto)]">{resumen.conDireccion}</strong></div>
          <div className="rounded-lg border border-[var(--a-borde)] bg-[var(--a-control)] p-2.5 text-xs"><span className={ui.debil}>Verificados manuales</span><strong className="block text-base text-[var(--a-aviso)]">{resumen.verificadosManuales}</strong></div>
        </div>

        {anuncio && <p role="status" className="m-0 rounded-lg border border-[var(--a-acento)]/40 bg-[var(--a-acento)]/10 p-2.5 text-xs text-[var(--a-acento)]">{anuncio}</p>}
        {error && <p role="alert" className={ui.error}>{error}</p>}
      </div>

      {editorAbierto && (
        <form onSubmit={(e) => void guardarManual(e)} className={`${ui.panel} grid gap-3 p-4 text-sm`}>
          <div className="flex items-center justify-between gap-2">
            <h3 className="m-0 text-sm font-semibold text-[var(--a-acento)]">
              {form.idEditando !== null ? `Editando servicio #${form.idEditando}` : "Nuevo punto en el mapa"}
            </h3>
            <button type="button" className={ui.secundario} onClick={() => setEditorAbierto(false)}>Cancelar</button>
          </div>

          <div className="grid gap-3 sm:grid-cols-2">
            <label className="grid gap-1">
              <span className={ui.etiqueta}>Categoría</span>
              <select aria-label="Categoría del servicio" className={ui.control} value={form.tipo} onChange={(e) => setForm({ ...form, tipo: e.target.value })}>
                {tipos.map((t) => <option key={t.codigo} value={t.codigo}>{t.nombre}</option>)}
              </select>
            </label>
            <label className="grid gap-1">
              <span className={ui.etiqueta}>Nombre</span>
              <input type="text" required className={ui.control} placeholder="Ej. Hospital Japonés o Hidrante 2.º Anillo" value={form.nombre} onChange={(e) => setForm({ ...form, nombre: e.target.value })} />
            </label>
            <label className="grid gap-1">
              <span className={ui.etiqueta}>Latitud</span>
              <input type="number" step="0.000001" required className={ui.control} value={form.lat} onChange={(e) => setForm({ ...form, lat: e.target.value })} />
            </label>
            <label className="grid gap-1">
              <span className={ui.etiqueta}>Longitud</span>
              <input type="number" step="0.000001" required className={ui.control} value={form.lon} onChange={(e) => setForm({ ...form, lon: e.target.value })} />
            </label>
          </div>

          <div className="flex flex-wrap gap-2">
            <button type="button" className={ui.secundario} onClick={() => setMostrarMapaPicker((v) => !v)}>
              {mostrarMapaPicker ? "Ocultar mapa" : "Elegir ubicación en el mapa"}
            </button>
            <button type="button" className={ui.secundario} disabled={geocodificando} onClick={() => void autocompletarDireccion()}>
              {geocodificando ? "Buscando dirección…" : "Autocompletar dirección (Nominatim)"}
            </button>
          </div>

          {mostrarMapaPicker && (
            <MiniMapaPicker
              lat={Number(form.lat)}
              lon={Number(form.lon)}
              onElegir={(lat, lon) => setForm((prev) => ({ ...prev, lat: String(lat), lon: String(lon) }))}
            />
          )}

          <div className="grid gap-3 sm:grid-cols-2">
            <label className="grid gap-1 sm:col-span-2">
              <span className={ui.etiqueta}>Dirección actualizada</span>
              <input type="text" className={ui.control} placeholder="Ej. Av. Japón esq. 3.º Anillo Externo" value={form.direccion} onChange={(e) => setForm({ ...form, direccion: e.target.value })} />
            </label>
            <label className="grid gap-1">
              <span className={ui.etiqueta}>Zona / Barrio / UV</span>
              <input type="text" className={ui.control} placeholder="Ej. Plan 3000, Equipetrol, UV-32" value={form.referenciaZona} onChange={(e) => setForm({ ...form, referenciaZona: e.target.value })} />
            </label>
            <label className="grid gap-1">
              <span className={ui.etiqueta}>Estado operativo</span>
              <select aria-label="Estado operativo" className={ui.control} value={form.estadoOperativo} onChange={(e) => setForm({ ...form, estadoOperativo: e.target.value as EstadoOperativoServicio })}>
                {ESTADOS.map((es) => <option key={es.valor} value={es.valor}>{es.etiqueta}</option>)}
              </select>
            </label>
            <label className="grid gap-1">
              <span className={ui.etiqueta}>Teléfono (opcional, solo confirmado)</span>
              <input type="text" className={ui.control} value={form.telefono} onChange={(e) => setForm({ ...form, telefono: e.target.value })} />
            </label>
            <label className="grid gap-1">
              <span className={ui.etiqueta}>Horario (opcional)</span>
              <input type="text" className={ui.control} placeholder="Ej. 24/7" value={form.horario} onChange={(e) => setForm({ ...form, horario: e.target.value })} />
            </label>
            <label className="grid gap-1 sm:col-span-2">
              <span className={ui.etiqueta}>Notas operativas (ej. presión de hidrante, capacidad, referencia)</span>
              <input type="text" className={ui.control} value={form.notas} onChange={(e) => setForm({ ...form, notas: e.target.value })} />
            </label>
          </div>

          <label className="flex items-center gap-2 text-xs text-[var(--a-tenue)]">
            <input type="checkbox" checked={form.verificadoManual} onChange={(e) => setForm({ ...form, verificadoManual: e.target.checked })} />
            Proteger como verificado manual (las sincronizaciones automáticas no pisarán esta ficha)
          </label>

          <div className="flex gap-2">
            <button type="submit" className={ui.primario} disabled={guardando}>
              {guardando ? "Guardando…" : form.idEditando !== null ? "Guardar cambios" : "Crear punto en el mapa"}
            </button>
          </div>
        </form>
      )}

      {syncAbierto && (
        <section aria-label="Sincronización automática con OpenStreetMap" className={`${ui.panel} grid gap-3 p-4 text-sm`}>
          <h3 className="m-0 text-sm font-semibold text-[var(--a-acento)]">Sincronizar desde OpenStreetMap (Overpass API)</h3>
          <p className={`m-0 text-xs ${ui.tenue}`}>
            Consultá en una sola llamada los puntos reales de Santa Cruz. Primero ves el resumen antes de guardar; ningún registro verificado manualmente se sobrescribe.
          </p>

          <div className="grid gap-2">
            <span className={ui.etiqueta}>Área de consulta</span>
            <div className="flex flex-wrap gap-2">
              <button type="button" className={syncPreset === "gran-santa-cruz" ? ui.primario : ui.secundario} onClick={() => setSyncPreset("gran-santa-cruz")}>Gran Santa Cruz 2026–2027</button>
              <button type="button" className={syncPreset === "santa-cruz" ? ui.primario : ui.secundario} onClick={() => setSyncPreset("santa-cruz")}>Santa Cruz central</button>
            </div>
          </div>

          <div className="grid gap-1.5">
            <span className={ui.etiqueta}>Categorías con consulta OSM</span>
            <div className="flex flex-wrap gap-1.5">
              {tipos.filter((t) => t.activo && t.tagOsmQuery).map((t) => {
                const marcado = syncTipos.includes(t.codigo);
                return (
                  <button
                    key={t.codigo}
                    type="button"
                    aria-pressed={marcado}
                    onClick={() => setSyncTipos((prev) => marcado ? prev.filter((c) => c !== t.codigo) : [...prev, t.codigo])}
                    className={`inline-flex items-center gap-1.5 rounded-full border px-2.5 py-1 text-xs ${marcado ? "border-[var(--a-acento)] bg-[var(--a-acento)]/15 text-[var(--a-texto)]" : "border-[var(--a-borde-fuerte)] text-[var(--a-tenue)]"}`}
                  >
                    <span aria-hidden="true" className="size-2 rounded-full" style={{ background: t.colorHex }} />
                    {t.nombre}
                  </button>
                );
              })}
            </div>
          </div>

          <div className="flex gap-2">
            <button type="button" className={ui.primario} disabled={consultandoSync} onClick={() => void consultarSync()}>
              {consultandoSync ? "Consultando Overpass API…" : "Consultar y previsualizar"}
            </button>
          </div>

          {preview && (
            <div className="grid gap-3 border-t border-[var(--a-borde)] pt-3">
              <div className="grid grid-cols-2 gap-2 sm:grid-cols-4 text-xs">
                <div className="rounded-lg border border-[var(--a-acento)]/40 bg-[var(--a-acento)]/10 p-2">Nuevos: <strong>{preview.resumen.nuevos}</strong></div>
                <div className="rounded-lg border border-[var(--a-borde-fuerte)] bg-[var(--a-hover)] p-2">Actualizables: <strong>{preview.resumen.actualizables}</strong></div>
                <div className="rounded-lg border border-[var(--a-aviso)]/40 bg-[var(--a-aviso)]/10 p-2">Protegidos manuales: <strong>{preview.resumen.protegidosManuales}</strong></div>
                <div className="rounded-lg border border-[var(--a-borde)] bg-[var(--a-hover)] p-2">Sin cambios: <strong>{preview.resumen.sinCambios}</strong></div>
              </div>

              <div className="max-h-64 overflow-y-auto rounded-lg border border-[var(--a-borde)]">
                <ul className="m-0 grid list-none divide-y divide-[var(--a-borde)] p-0 text-xs">
                  {preview.items.slice(0, 120).map((it) => {
                    const key = `${it.osmTipo}:${it.osmId}`;
                    const bloqueado = it.accion === "ProtegidoManual" || it.accion === "SinCambios";
                    return (
                      <li key={key} className="flex items-center gap-2.5 p-2">
                        <input
                          type="checkbox"
                          disabled={bloqueado}
                          checked={Boolean(seleccionSync[key])}
                          onChange={(e) => setSeleccionSync((prev) => ({ ...prev, [key]: e.target.checked }))}
                        />
                        <div className="min-w-0 flex-1">
                          <strong className="text-[var(--a-texto)]">{it.nombre ?? `${it.tipo} (${it.osmTipo}${it.osmId})`}</strong>
                          <span className={`ml-2 ${ui.tenue}`}>{it.tipo}</span>
                          {it.direccion && <span className={`block truncate ${ui.tenue}`}>{it.direccion}</span>}
                          {it.motivo && <span className={`block text-[11px] ${ui.debil}`}>{it.motivo}</span>}
                        </div>
                        <span className="shrink-0 rounded border border-[var(--a-borde-fuerte)] px-1.5 py-0.5 text-[10px]">{it.accion}</span>
                      </li>
                    );
                  })}
                </ul>
              </div>
              {preview.items.length > 120 && (
                <p className={`m-0 text-xs ${ui.debil}`}>Mostrando los primeros 120 de {preview.items.length} resultados; la importación incluye todos los seleccionados.</p>
              )}

              <div className="flex gap-2">
                <button type="button" className={ui.primario} disabled={aplicandoSync || seleccionadosCount === 0} onClick={() => void importarSeleccionados()}>
                  {aplicandoSync ? "Importando…" : `Importar ${seleccionadosCount} seleccionados`}
                </button>
              </div>
            </div>
          )}
        </section>
      )}

      <div className={`${ui.panel} grid gap-3 p-4`}>
        <div className="grid gap-2 sm:grid-cols-4">
          <input
            type="search"
            aria-label="Buscar servicio"
            className={ui.control}
            placeholder="Buscar nombre, dirección o barrio…"
            value={busqueda}
            onChange={(e) => { setBusqueda(e.target.value); setLimite(PAGE_SIZE); }}
          />
          <select aria-label="Filtrar por categoría" className={ui.control} value={filtroTipo} onChange={(e) => { setFiltroTipo(e.target.value); setLimite(PAGE_SIZE); }}>
            <option value="">Todas las categorías</option>
            {tipos.map((t) => <option key={t.codigo} value={t.codigo}>{t.nombre}</option>)}
          </select>
          <select aria-label="Filtrar por estado operativo" className={ui.control} value={filtroEstado} onChange={(e) => { setFiltroEstado(e.target.value); setLimite(PAGE_SIZE); }}>
            <option value="">Todos los estados</option>
            {ESTADOS.map((es) => <option key={es.valor} value={es.valor}>{es.etiqueta}</option>)}
          </select>
          <select aria-label="Filtrar por origen" className={ui.control} value={filtroOrigen} onChange={(e) => { setFiltroOrigen(e.target.value); setLimite(PAGE_SIZE); }}>
            <option value="">Todos los orígenes</option>
            <option value="Manual">Manual</option>
            <option value="Overpass">Overpass (API)</option>
            <option value="OsmPbf">OSM PBF</option>
          </select>
        </div>

        {cargando ? (
          <p role="status" className={`m-0 text-sm ${ui.tenue}`}>Cargando servicios…</p>
        ) : visibles.length === 0 ? (
          <p className={`m-0 text-sm ${ui.tenue}`}>No hay puntos cargados con estos filtros. Podés agregarlos manualmente o sincronizarlos desde OpenStreetMap.</p>
        ) : (
          <ul className="m-0 grid list-none divide-y divide-[var(--a-borde)] p-0">
            {visibles.map((s) => {
              const cat = tiposPorCodigo.get(s.tipo);
              const activo = s.activo ?? true;
              return (
                <li key={s.id} className={`flex flex-wrap items-center justify-between gap-2 py-2.5 text-xs ${activo ? "" : "opacity-55"}`}>
                  <div className="min-w-0 flex-1">
                    <div className="flex flex-wrap items-center gap-2">
                      <span aria-hidden="true" className="size-2.5 rounded-full" style={{ background: cat?.colorHex ?? "#0ea5e9" }} />
                      <strong className="text-sm text-[var(--a-texto)]">{s.nombre ?? `${s.tipo} #${s.id}`}</strong>
                      <span className="rounded border border-[var(--a-borde-fuerte)] px-1.5 py-0.5 text-[10.5px] text-[var(--a-tenue)]">{cat?.nombre ?? s.tipo}</span>
                      {s.verificadoManual && <span className="rounded border border-[var(--a-aviso)]/40 bg-[var(--a-aviso)]/10 px-1.5 py-0.5 text-[10.5px] text-[var(--a-tinta-aviso)]">Verificado</span>}
                    </div>
                    <p className="m-0 mt-0.5 text-[var(--a-tenue)]">
                      {s.direccion || "Sin dirección registrada (a verificar)"}
                      {s.referenciaZona ? ` · ${s.referenciaZona}` : ""}
                    </p>
                    <p className={`m-0 text-[11px] ${ui.debil}`}>
                      {`${s.lat.toFixed(5)}, ${s.lon.toFixed(5)} · ${s.estadoOperativo ?? "PorVerificar"} · ${s.origen ?? "OSM"}`}
                    </p>
                  </div>
                  <div className="flex shrink-0 gap-2">
                    <button type="button" className={ui.secundario} onClick={() => abrirEdicion(s)}>Editar</button>
                    <button type="button" className={ui.secundario} onClick={() => void toggleActivo(s)}>
                      {activo ? "Desactivar" : "Reactivar"}
                    </button>
                  </div>
                </li>
              );
            })}
          </ul>
        )}

        {items.length > visibles.length && (
          <button type="button" className={ui.secundario} onClick={() => setLimite((n) => n + PAGE_SIZE)}>
            {`Mostrar más (${visibles.length} de ${items.length})`}
          </button>
        )}
      </div>
    </div>
  );
}
