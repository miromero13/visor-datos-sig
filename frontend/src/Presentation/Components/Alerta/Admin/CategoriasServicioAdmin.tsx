import { useCallback, useEffect, useState } from "react";
import {
  actualizarTipoServicioAdmin,
  crearTipoServicioAdmin,
  getTiposServicioAdmin,
  type TipoServicioCatalogoApi,
} from "@/Application/Services/alertaAnalisis";
import { sala } from "../Sala/salaStyles";

interface FormTipo {
  editando: boolean;
  codigo: string;
  nombre: string;
  descripcion: string;
  icono: string;
  colorHex: string;
  enAccesibilidad: boolean;
  tagOsmQuery: string;
  orden: string;
  activo: boolean;
}

const inicial = (): FormTipo => ({
  editando: false,
  codigo: "",
  nombre: "",
  descripcion: "",
  icono: "map-pin",
  colorHex: "#0ea5e9",
  enAccesibilidad: false,
  tagOsmQuery: "",
  orden: "120",
  activo: true,
});

/**
 * Administration of extensible service categories (`dbo.TiposServicio`).
 */
export function CategoriasServicioAdmin() {
  const [tipos, setTipos] = useState<TipoServicioCatalogoApi[]>([]);
  const [cargando, setCargando] = useState(true);
  const [error, setError] = useState("");
  const [anuncio, setAnuncio] = useState("");
  const [abierto, setAbierto] = useState(false);
  const [guardando, setGuardando] = useState(false);
  const [form, setForm] = useState<FormTipo>(inicial);

  const cargar = useCallback(async () => {
    setCargando(true);
    setError("");
    try {
      setTipos(await getTiposServicioAdmin());
    } catch (err) {
      setError(err instanceof Error && err.message ? err.message : "No pudimos cargar las categorías de servicio.");
    } finally {
      setCargando(false);
    }
  }, []);

  useEffect(() => {
    void cargar();
  }, [cargar]);

  const abrirNuevo = () => {
    setForm(inicial());
    setAbierto(true);
    setError("");
    setAnuncio("");
  };

  const abrirEdicion = (t: TipoServicioCatalogoApi) => {
    setForm({
      editando: true,
      codigo: t.codigo,
      nombre: t.nombre,
      descripcion: t.descripcion ?? "",
      icono: t.icono,
      colorHex: t.colorHex,
      enAccesibilidad: t.enAccesibilidad,
      tagOsmQuery: t.tagOsmQuery ?? "",
      orden: String(t.orden),
      activo: t.activo,
    });
    setAbierto(true);
    setError("");
    setAnuncio("");
  };

  const guardar = async (e: React.FormEvent) => {
    e.preventDefault();
    setGuardando(true);
    setError("");
    setAnuncio("");
    const payload = {
      codigo: form.codigo.trim(),
      nombre: form.nombre.trim(),
      descripcion: form.descripcion.trim() || null,
      icono: form.icono.trim() || "map-pin",
      colorHex: form.colorHex.trim(),
      enAccesibilidad: form.enAccesibilidad,
      tagOsmQuery: form.tagOsmQuery.trim() || null,
      orden: Number(form.orden) || 100,
      activo: form.activo,
    };
    try {
      if (form.editando) {
        await actualizarTipoServicioAdmin(form.codigo, payload);
        setAnuncio(`Actualizamos la categoría «${payload.nombre}».`);
      } else {
        await crearTipoServicioAdmin(payload);
        setAnuncio(`Creamos la categoría «${payload.nombre}». Ya podés cargar puntos o sincronizarla en el mapa.`);
      }
      setAbierto(false);
      await cargar();
    } catch (err) {
      setError(err instanceof Error && err.message ? err.message : "No pudimos guardar la categoría.");
    } finally {
      setGuardando(false);
    }
  };

  return (
    <div className="grid gap-4">
      <div className={`${sala.panel} grid gap-3 p-4`}>
        <div className="flex flex-wrap items-center justify-between gap-3">
          <div>
            <h2 className="m-0 text-base font-semibold">Categorías de servicio en el mapa</h2>
            <p className={`m-0 text-xs ${sala.muted}`}>
              Agregá nuevas categorías para Santa Cruz (ej. helipuertos, mercados críticos, puentes) y configurá su consulta OSM y accesibilidad vial.
            </p>
          </div>
          <button type="button" className={sala.primary} onClick={abrirNuevo}>+ Nueva categoría</button>
        </div>
        {anuncio && <p role="status" className="m-0 rounded-lg border border-[#5fd4e6]/30 bg-[#5fd4e6]/10 p-2.5 text-xs text-[#9decf7]">{anuncio}</p>}
        {error && <p role="alert" className={sala.error}>{error}</p>}
      </div>

      {abierto && (
        <form onSubmit={(e) => void guardar(e)} className={`${sala.panel} grid gap-3 p-4 text-sm`}>
          <div className="flex items-center justify-between gap-2">
            <h3 className="m-0 text-sm font-semibold text-[#5fd4e6]">
              {form.editando ? `Editando categoría ${form.codigo}` : "Nueva categoría de servicio"}
            </h3>
            <button type="button" className={sala.secondary} onClick={() => setAbierto(false)}>Cancelar</button>
          </div>
          <div className="grid gap-3 sm:grid-cols-2">
            <label className="grid gap-1">
              <span className={sala.label}>Código (sin espacios)</span>
              <input type="text" required disabled={form.editando} className={sala.control} placeholder="Ej. Helipuerto" value={form.codigo} onChange={(e) => setForm({ ...form, codigo: e.target.value })} />
            </label>
            <label className="grid gap-1">
              <span className={sala.label}>Nombre visible</span>
              <input type="text" required className={sala.control} placeholder="Ej. Helipuertos de emergencia" value={form.nombre} onChange={(e) => setForm({ ...form, nombre: e.target.value })} />
            </label>
            <label className="grid gap-1 sm:col-span-2">
              <span className={sala.label}>Descripción</span>
              <input type="text" className={sala.control} value={form.descripcion} onChange={(e) => setForm({ ...form, descripcion: e.target.value })} />
            </label>
            <label className="grid gap-1">
              <span className={sala.label}>Color en el mapa (hex)</span>
              <input type="text" required className={sala.control} value={form.colorHex} onChange={(e) => setForm({ ...form, colorHex: e.target.value })} />
            </label>
            <label className="grid gap-1">
              <span className={sala.label}>Orden</span>
              <input type="number" className={sala.control} value={form.orden} onChange={(e) => setForm({ ...form, orden: e.target.value })} />
            </label>
            <label className="grid gap-1 sm:col-span-2">
              <span className={sala.label}>Consulta OSM / Overpass (opcional, separada por ;)</span>
              <input type="text" className={sala.control} placeholder='Ej. ["aeroway"="helipad"]' value={form.tagOsmQuery} onChange={(e) => setForm({ ...form, tagOsmQuery: e.target.value })} />
            </label>
          </div>
          <label className="flex items-center gap-2 text-xs text-[#cbd5e1]">
            <input type="checkbox" checked={form.enAccesibilidad} onChange={(e) => setForm({ ...form, enAccesibilidad: e.target.checked })} />
            Calcular tiempos de accesibilidad vial en hexágonos H3 para esta categoría
          </label>
          <label className="flex items-center gap-2 text-xs text-[#cbd5e1]">
            <input type="checkbox" checked={form.activo} onChange={(e) => setForm({ ...form, activo: e.target.checked })} />
            Categoría activa
          </label>
          <div>
            <button type="submit" className={sala.primary} disabled={guardando}>
              {guardando ? "Guardando…" : form.editando ? "Guardar cambios" : "Crear categoría"}
            </button>
          </div>
        </form>
      )}

      <div className={`${sala.panel} p-4`}>
        {cargando ? (
          <p role="status" className={`m-0 text-sm ${sala.muted}`}>Cargando categorías…</p>
        ) : (
          <ul className="m-0 grid list-none divide-y divide-white/10 p-0">
            {tipos.map((t) => (
              <li key={t.codigo} className={`flex flex-wrap items-center justify-between gap-2 py-2.5 text-xs ${t.activo ? "" : "opacity-55"}`}>
                <div className="min-w-0 flex-1">
                  <div className="flex flex-wrap items-center gap-2">
                    <span aria-hidden="true" className="size-3 rounded-full border border-white/30" style={{ background: t.colorHex }} />
                    <strong className="text-sm text-[#e7edf3]">{t.nombre}</strong>
                    <code className="rounded bg-white/5 px-1.5 py-0.5 text-[11px] text-[#a2afbc]">{t.codigo}</code>
                    {t.enAccesibilidad && <span className="rounded border border-[#5fd4e6]/30 bg-[#5fd4e6]/10 px-1.5 py-0.5 text-[10.5px] text-[#5fd4e6]">Accesibilidad H3</span>}
                    {typeof t.cantidad === "number" && <span className={sala.dim}>{`${t.cantidad} puntos`}</span>}
                  </div>
                  {t.descripcion && <p className={`m-0 mt-0.5 ${sala.muted}`}>{t.descripcion}</p>}
                  {t.tagOsmQuery && <p className={`m-0 font-mono text-[11px] ${sala.dim}`}>OSM: {t.tagOsmQuery}</p>}
                </div>
                <button type="button" className={sala.secondary} onClick={() => abrirEdicion(t)}>Editar</button>
              </li>
            ))}
          </ul>
        )}
      </div>
    </div>
  );
}
