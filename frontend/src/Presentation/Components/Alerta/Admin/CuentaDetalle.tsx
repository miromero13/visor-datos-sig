import { useEffect, useState, type FormEvent } from "react";
import type { CuentaAlerta } from "@/Application/Services/alertaAuth";
import { ROLES_ALERTA, actualizarCodigoCuadrilla, asignarRoles, nombreCuenta, historialRoles, vincularUsuarioLocal, type CambioRol, type CuentaAdmin } from "@/Application/Services/alertaAdmin";
import { fechaHora } from "@/Application/Services/alertaRutas";
import { ui } from "@/Presentation/Components/Alerta/temaAlerta";

interface CuentaDetalleProps {
  cuenta: CuentaAdmin;
  /** The signed-in administrator, to name their own changes in the history. */
  yo: CuentaAlerta;
  /** Accounts of the current page, to name who assigned a role. */
  conocidas: CuentaAdmin[];
  onActualizada: (cuenta: CuentaAdmin) => void;
}

/**
 * One account in the administration (T34, `backend/docs/cuentas.md`): roles (`PUT …/roles`, which keeps the
 * last-administrator guard), role history and the link to a local user (`PUT …/usuario-local`). API messages are shown
 * as returned.
 */
export function CuentaDetalle({ cuenta, yo, conocidas, onActualizada }: CuentaDetalleProps) {
  const [roles, setRoles] = useState<string[]>(cuenta.roles);
  const [historial, setHistorial] = useState<CambioRol[] | null>(null);
  const [errorHistorial, setErrorHistorial] = useState("");
  const [version, setVersion] = useState(0);
  const [login, setLogin] = useState("");
  const [codigoCuadrilla, setCodigoCuadrilla] = useState(cuenta.codigoCuadrilla ?? "");
  const [pending, setPending] = useState<"roles" | "codigo" | "local" | null>(null);
  const [errorRoles, setErrorRoles] = useState("");
  const [errorCodigo, setErrorCodigo] = useState("");
  const [errorLocal, setErrorLocal] = useState("");
  const [aviso, setAviso] = useState("");
  const nombre = nombreCuenta(cuenta);
  const id = `cuenta-${cuenta.id}`;
  const muestraCodigo = cuenta.roles.includes("Cuadrilla") || Boolean(cuenta.codigoCuadrilla);

  useEffect(() => {
    let activo = true;
    historialRoles(cuenta.id)
      .then((items) => { if (activo) { setHistorial(items); setErrorHistorial(""); } })
      .catch((cause) => { if (activo) setErrorHistorial(cause instanceof Error ? cause.message : "No pudimos cargar el historial de roles."); });
    return () => { activo = false; };
  }, [cuenta.id, version]);

  const quien = (asignadoPor: string) => {
    if (asignadoPor === "configuracion") return "por la configuración inicial";
    if (asignadoPor === "sistema") return "por el sistema";
    if (asignadoPor === yo.id) return `por ${nombreCuenta(yo)} (vos)`;
    const conocida = conocidas.find((c) => c.id === asignadoPor);
    return conocida ? `por ${nombreCuenta(conocida)}` : "por otra persona administradora";
  };

  async function guardarRoles(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setPending("roles");
    setErrorRoles("");
    setAviso("");
    try {
      const actualizada = await asignarRoles(cuenta.id, ROLES_ALERTA.filter((rol) => roles.includes(rol)));
      setRoles(actualizada.roles);
      onActualizada({ ...cuenta, ...actualizada });
      setAviso(`Roles de ${nombre} guardados: ${actualizada.roles.join(", ")}.`);
      setVersion((v) => v + 1);
    } catch (cause) {
      setErrorRoles(cause instanceof Error ? cause.message : "No pudimos guardar los roles.");
    } finally {
      setPending(null);
    }
  }

  async function guardarCodigo(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setPending("codigo");
    setErrorCodigo("");
    setAviso("");
    const limpio = codigoCuadrilla.trim();
    try {
      const actualizada = await actualizarCodigoCuadrilla(cuenta.id, limpio ? limpio : null);
      setCodigoCuadrilla(actualizada.codigoCuadrilla ?? "");
      onActualizada({ ...cuenta, ...actualizada });
      setAviso(actualizada.codigoCuadrilla
        ? `Código de cuadrilla de ${nombre} guardado: ${actualizada.codigoCuadrilla}.`
        : `Código de cuadrilla de ${nombre} quitado.`);
    } catch (cause) {
      setErrorCodigo(cause instanceof Error ? cause.message : "No pudimos guardar el código de cuadrilla.");
    } finally {
      setPending(null);
    }
  }

  async function vincular(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setPending("local");
    setErrorLocal("");
    try {
      const actualizada = await vincularUsuarioLocal(cuenta.id, login);
      onActualizada({ ...cuenta, ...actualizada });
      setLogin("");
    } catch (cause) {
      setErrorLocal(cause instanceof Error ? cause.message : "No pudimos vincular el usuario local.");
    } finally {
      setPending(null);
    }
  }

  return (
    <section aria-label={`Cuenta ${nombre}`} className={`${ui.panel} grid gap-3 p-3 text-sm`}>
      <div className="grid gap-0.5">
        <h3 className="m-0 text-base font-semibold">{nombre}</h3>
        {cuenta.email && cuenta.email !== nombre && <span className={`text-xs ${ui.tenue}`}>{cuenta.email}</span>}
        <span className={`text-xs ${ui.tenue}`}>{`Estado: ${cuenta.estado} · alta ${fechaHora(cuenta.fechaAlta) ?? "sin fecha"}`}</span>
      </div>
      <p role="status" aria-live="polite" className="m-0 text-sm text-[var(--a-acento)] empty:hidden">{aviso}</p>

      <form aria-label={`Roles de ${nombre}`} className="grid gap-2" onSubmit={(event) => void guardarRoles(event)}>
        <fieldset className="m-0 grid gap-1 border-0 p-0">
          <legend className={`${ui.etiqueta} mb-1`}>Roles</legend>
          {ROLES_ALERTA.map((rol) => (
            <label key={rol} className="flex items-center gap-2" htmlFor={`${id}-rol-${rol}`}>
              <input id={`${id}-rol-${rol}`} type="checkbox" checked={roles.includes(rol)} onChange={(event) => setRoles((previos) => (event.target.checked ? [...previos, rol] : previos.filter((r) => r !== rol)))} />
              <span>{rol}</span>
            </label>
          ))}
        </fieldset>
        <p className={`m-0 text-xs ${ui.debil}`}>Siempre tiene que quedar al menos una persona administradora activa; no podés quitarte tu propio rol Administrador.</p>
        {errorRoles && <p role="alert" className={ui.error}>{errorRoles}</p>}
        <button type="submit" className={`${ui.primario} w-fit`} disabled={pending !== null}>{pending === "roles" ? "Guardando…" : "Guardar roles"}</button>
      </form>

      {muestraCodigo && (
        <form aria-label={`Código de cuadrilla de ${nombre}`} className="grid gap-2" onSubmit={(event) => void guardarCodigo(event)}>
          <label className="grid gap-1" htmlFor={`${id}-codigo-cuadrilla`}>
            <span className="text-xs">Código de cuadrilla</span>
            <input
              id={`${id}-codigo-cuadrilla`}
              className={`${ui.control} max-w-[160px] font-mono uppercase`}
              value={codigoCuadrilla}
              maxLength={8}
              placeholder="C-02"
              autoComplete="off"
              aria-describedby={`${id}-codigo-ayuda`}
              onChange={(event) => setCodigoCuadrilla(event.target.value)}
            />
          </label>
          <span id={`${id}-codigo-ayuda`} className={`-mt-1 text-xs ${ui.debil}`}>
            Etiqueta corta en el mapa de la Sala (1 a 8 letras sin tilde, números o guion, p. ej. C-02). Dejalo vacío para quitarlo y usar las iniciales.
          </span>
          {errorCodigo && <p role="alert" className={ui.error}>{errorCodigo}</p>}
          <button type="submit" className={`${ui.secundario} w-fit`} disabled={pending !== null}>
            {pending === "codigo" ? "Guardando…" : "Guardar código"}
          </button>
        </form>
      )}

      <div className="grid gap-1">
        <h4 className={`${ui.etiqueta} m-0`}>Historial de roles</h4>
        {errorHistorial && <p role="alert" className={ui.error}>{errorHistorial}</p>}
        {!historial && !errorHistorial && <p role="status" className={`m-0 text-xs ${ui.tenue}`}>Cargando historial…</p>}
        {historial && historial.length === 0 && <p className={`m-0 text-xs ${ui.tenue}`}>Sin cambios de rol registrados.</p>}
        {historial && historial.length > 0 && (
          <ul aria-label="Historial de roles" className="m-0 grid list-none gap-0.5 p-0 text-xs">
            {historial.map((cambio, i) => <li key={`${cambio.fecha}-${cambio.rol}-${i}`}>{`${fechaHora(cambio.fecha) ?? cambio.fecha} · ${cambio.accion} ${cambio.rol} · ${quien(cambio.asignadoPor)}`}</li>)}
          </ul>
        )}
      </div>

      {cuenta.vinculadaLocal ? (
        <p className="m-0 text-sm">Cuenta local vinculada: entra con Google o con su usuario local.</p>
      ) : (
        <form aria-label="Vincular usuario local" className="grid gap-2" onSubmit={(event) => void vincular(event)}>
          <label className="grid gap-1" htmlFor={`${id}-login`}>
            <span className="text-xs">Usuario local</span>
            <input id={`${id}-login`} className={ui.control} value={login} required autoComplete="off" aria-describedby={`${id}-login-ayuda`} onChange={(event) => setLogin(event.target.value)} />
          </label>
          <span id={`${id}-login-ayuda`} className={`-mt-1 text-xs ${ui.debil}`}>Un usuario activo del módulo de agua. La cuenta necesita un rol del equipo para vincularlo.</span>
          {errorLocal && <p role="alert" className={ui.error}>{errorLocal}</p>}
          <button type="submit" className={`${ui.secundario} w-fit`} disabled={pending !== null}>{pending === "local" ? "Vinculando…" : "Vincular usuario local"}</button>
        </form>
      )}
    </section>
  );
}
