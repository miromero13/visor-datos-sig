import { useEffect, useState, type FormEvent } from "react";
import type { CuentaAlerta } from "@/Application/Services/alertaAuth";
import { CUENTAS_PAGE_SIZE, listarCuentas, nombreCuenta, type CuentaAdmin, type PaginaCuentas } from "@/Application/Services/alertaAdmin";
import { ui } from "@/Presentation/Components/Alerta/temaAlerta";
import { CuentaDetalle } from "./CuentaDetalle";
import { CuentaLocalForm } from "./CuentaLocalForm";

/**
 * «Cuentas y roles» of the administration (T34): search and page the accounts (`GET /api/admin/cuentas`), open one to
 * change its roles, read its history and link a local user, and create a local team account.
 */
export function CuentasAdmin({ yo }: { yo: CuentaAlerta }) {
  const [texto, setTexto] = useState("");
  const [consulta, setConsulta] = useState({ q: "", page: 1, n: 0 });
  const [pagina, setPagina] = useState<PaginaCuentas | null>(null);
  const [error, setError] = useState("");
  const [aviso, setAviso] = useState("");
  const [seleccionada, setSeleccionada] = useState<CuentaAdmin | null>(null);

  useEffect(() => {
    let activo = true;
    setError("");
    listarCuentas({ q: consulta.q, page: consulta.page })
      .then((resultado) => { if (activo) setPagina(resultado); })
      .catch((cause) => { if (activo) setError(cause instanceof Error ? cause.message : "No pudimos cargar las cuentas."); });
    return () => { activo = false; };
  }, [consulta]);

  function buscar(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setConsulta((c) => ({ q: texto.trim(), page: 1, n: c.n + 1 }));
  }

  const actualizada = (cuenta: CuentaAdmin) => {
    setSeleccionada(cuenta);
    setPagina((p) => p && { ...p, items: p.items.map((c) => (c.id === cuenta.id ? cuenta : c)) });
  };

  const paginas = pagina ? Math.max(1, Math.ceil(pagina.total / (pagina.pageSize || CUENTAS_PAGE_SIZE))) : 1;
  const items = pagina?.items ?? [];

  return (
    <div className="grid gap-3">
      <h2 className="m-0 text-lg font-semibold">Cuentas y roles</h2>
      <form role="search" aria-label="Buscar cuentas" className="flex flex-wrap items-end gap-2" onSubmit={buscar}>
        <label className="grid min-w-[220px] flex-1 gap-1" htmlFor="buscar-cuentas">
          <span className="text-xs">Buscar por nombre o correo</span>
          <input id="buscar-cuentas" type="search" className={ui.control} value={texto} onChange={(event) => setTexto(event.target.value)} />
        </label>
        <button type="submit" className={ui.secundario}>Buscar</button>
      </form>
      <p role="status" aria-live="polite" className="m-0 text-sm text-[var(--a-acento)] empty:hidden">{aviso}</p>
      {error && <p role="alert" className={ui.error}>{error}</p>}
      {!pagina && !error && <p role="status" className={`m-0 text-sm ${ui.tenue}`}>Cargando cuentas…</p>}
      {pagina && items.length === 0 && <p className={`m-0 text-sm ${ui.tenue}`}>{consulta.q ? "No hay cuentas que coincidan con la búsqueda." : "Todavía no hay cuentas."}</p>}
      {items.length > 0 && (
        <ul aria-label="Cuentas" className="m-0 grid list-none gap-1.5 p-0">
          {items.map((c) => (
            <li key={c.id}>
              <button
                type="button"
                aria-pressed={seleccionada?.id === c.id}
                className={`grid w-full gap-0.5 rounded-lg border p-2.5 text-left text-sm ${seleccionada?.id === c.id ? "border-[var(--a-acento)] bg-[var(--a-control)]" : "border-[var(--a-borde)] bg-[var(--a-panel)] hover:bg-[var(--a-hover)]"}`}
                onClick={() => { setAviso(""); setSeleccionada(c); }}
              >
                <strong>{nombreCuenta(c)}</strong>
                <span className={`text-xs ${ui.tenue}`}>{`${c.roles.join(", ") || "Sin roles"} · ${c.estado}${c.vinculadaLocal ? " · cuenta local vinculada" : ""}`}</span>
              </button>
            </li>
          ))}
        </ul>
      )}
      {pagina && pagina.total > 0 && (
        <div className="flex flex-wrap items-center gap-2 text-xs">
          <button type="button" className={ui.secundario} disabled={consulta.page <= 1} onClick={() => setConsulta((c) => ({ ...c, page: c.page - 1, n: c.n + 1 }))}>Anterior</button>
          <span className={ui.tenue}>{`Página ${consulta.page} de ${paginas} · ${pagina.total === 1 ? "1 cuenta" : `${pagina.total} cuentas`}`}</span>
          <button type="button" className={ui.secundario} disabled={consulta.page >= paginas} onClick={() => setConsulta((c) => ({ ...c, page: c.page + 1, n: c.n + 1 }))}>Siguiente</button>
        </div>
      )}
      {seleccionada && <CuentaDetalle key={seleccionada.id} cuenta={seleccionada} yo={yo} conocidas={items} onActualizada={actualizada} />}
      <CuentaLocalForm onCreada={(_cuenta, mensaje) => { setAviso(mensaje); setConsulta((c) => ({ ...c, n: c.n + 1 })); }} />
    </div>
  );
}
