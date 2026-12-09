import { useState, type FormEvent } from "react";
import { ROLES_DEL_EQUIPO, crearCuentaLocal, type CuentaAdmin } from "@/Application/Services/alertaAdmin";
import { sala } from "@/Presentation/Components/Alerta/Sala/salaStyles";

/**
 * «Crear cuenta local del equipo» (`POST /api/admin/cuentas/local`, D30; T34): for a team member without Google, from an
 * active local user of the water module, with at least one team role. API messages are shown as returned.
 */
export function CuentaLocalForm({ onCreada }: { onCreada: (cuenta: CuentaAdmin, mensaje: string) => void }) {
  const [login, setLogin] = useState("");
  const [roles, setRoles] = useState<string[]>([]);
  const [pending, setPending] = useState(false);
  const [error, setError] = useState("");

  async function enviar(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setPending(true);
    setError("");
    try {
      const elegidos = ROLES_DEL_EQUIPO.filter((rol) => roles.includes(rol));
      const cuenta = await crearCuentaLocal(login, elegidos);
      onCreada(cuenta, `Cuenta local de ${login.trim()} creada con los roles ${cuenta.roles.join(", ")}.`);
      setLogin("");
      setRoles([]);
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : "No pudimos crear la cuenta local.");
    } finally {
      setPending(false);
    }
  }

  return (
    <form aria-label="Crear cuenta local del equipo" className={`${sala.panel} grid gap-2 p-3 text-sm`} onSubmit={(event) => void enviar(event)}>
      <h3 className={`${sala.label} m-0`}>Crear cuenta local del equipo</h3>
      <p className={`m-0 text-xs ${sala.muted}`}>
        Para alguien del equipo sin Google: usá su usuario activo del módulo de agua. Entra al panel con ese usuario y su contraseña;
        si después entra con Google, tiene otra cuenta (ciudadana) y no se juntan.
      </p>
      <label className="grid gap-1" htmlFor="cuenta-local-login">
        <span className="text-xs">Usuario local</span>
        <input id="cuenta-local-login" className={sala.control} value={login} required autoComplete="off" onChange={(event) => setLogin(event.target.value)} />
      </label>
      <fieldset className="m-0 grid gap-1 border-0 p-0">
        <legend className="mb-1 text-xs">Roles del equipo (al menos uno)</legend>
        {ROLES_DEL_EQUIPO.map((rol) => (
          <label key={rol} className="flex items-center gap-2" htmlFor={`cuenta-local-rol-${rol}`}>
            <input id={`cuenta-local-rol-${rol}`} type="checkbox" checked={roles.includes(rol)} onChange={(event) => setRoles((previos) => (event.target.checked ? [...previos, rol] : previos.filter((r) => r !== rol)))} />
            <span>{rol}</span>
          </label>
        ))}
      </fieldset>
      {error && <p role="alert" className={sala.error}>{error}</p>}
      <button type="submit" className={`${sala.primary} w-fit`} disabled={pending}>{pending ? "Creando…" : "Crear cuenta local"}</button>
    </form>
  );
}
