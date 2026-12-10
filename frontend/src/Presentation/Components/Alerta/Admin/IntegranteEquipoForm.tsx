import { useState, type FormEvent } from "react";
import { ROLES_DEL_EQUIPO, crearIntegrante, nombreCuenta, type CuentaAdmin } from "@/Application/Services/alertaAdmin";
import { sala } from "@/Presentation/Components/Alerta/Sala/salaStyles";

const ROLES_INICIALES = ["Cuadrilla"];

/**
 * «Nuevo integrante del equipo» (`POST /api/admin/cuentas/equipo`, T51, S27): creates the local user with an initial
 * password and the linked Alerta account (email, name, roles; Cuadrilla by default) in one step. The person enters with
 * that user and password, or with Google using the same email (the same account). API messages are shown as returned.
 */
export function IntegranteEquipoForm({ onCreado }: { onCreado: (cuenta: CuentaAdmin, mensaje: string) => void }) {
  const [email, setEmail] = useState("");
  const [nombre, setNombre] = useState("");
  const [login, setLogin] = useState("");
  const [password, setPassword] = useState("");
  const [roles, setRoles] = useState<string[]>(ROLES_INICIALES);
  const [pending, setPending] = useState(false);
  const [error, setError] = useState("");

  async function enviar(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setPending(true);
    setError("");
    try {
      const cuenta = await crearIntegrante({ email, nombre, login, password, roles: ROLES_DEL_EQUIPO.filter((rol) => roles.includes(rol)) });
      const usuario = login.trim() || cuenta.email || email.trim().toLowerCase();
      onCreado(
        cuenta,
        `Listo: ${nombreCuenta(cuenta)} (${cuenta.roles.join(", ")}) ya puede entrar con el usuario ${usuario} y la contraseña inicial, o con Google usando ${cuenta.email ?? email.trim()}.`,
      );
      setEmail("");
      setNombre("");
      setLogin("");
      setPassword("");
      setRoles(ROLES_INICIALES);
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : "No pudimos crear el integrante del equipo.");
    } finally {
      setPending(false);
    }
  }

  return (
    <form aria-label="Nuevo integrante del equipo" className={`${sala.panel} grid gap-2 p-3 text-sm`} onSubmit={(event) => void enviar(event)}>
      <h3 className={`${sala.label} m-0`}>Nuevo integrante del equipo</h3>
      <p className={`m-0 text-xs ${sala.muted}`}>
        Crea su usuario local y su cuenta de Alerta Cruceña en un solo paso. Después entra al panel o a la app con ese usuario y contraseña,
        o con Google usando el mismo correo: es la misma cuenta, con los mismos roles. Si alguien ya entró con Google, buscalo en la lista y
        asignale el rol desde su cuenta.
      </p>
      <label className="grid gap-1" htmlFor="integrante-email">
        <span className="text-xs">Correo</span>
        <input id="integrante-email" type="email" className={sala.control} value={email} required autoComplete="off" onChange={(event) => setEmail(event.target.value)} />
      </label>
      <label className="grid gap-1" htmlFor="integrante-nombre">
        <span className="text-xs">Nombre y apellido</span>
        <input id="integrante-nombre" className={sala.control} value={nombre} required maxLength={120} autoComplete="off" aria-describedby="integrante-nombre-ayuda" onChange={(event) => setNombre(event.target.value)} />
      </label>
      <span id="integrante-nombre-ayuda" className={`-mt-1 text-xs ${sala.dim}`}>Lo ven la Sala y las cuadrillas. Si después entra con Google, se usa el nombre de su cuenta de Google.</span>
      <label className="grid gap-1" htmlFor="integrante-login">
        <span className="text-xs">Usuario local (opcional)</span>
        <input id="integrante-login" className={sala.control} value={login} maxLength={50} autoComplete="off" aria-describedby="integrante-login-ayuda" onChange={(event) => setLogin(event.target.value)} />
      </label>
      <span id="integrante-login-ayuda" className={`-mt-1 text-xs ${sala.dim}`}>Si lo dejás vacío, el usuario es el correo.</span>
      <label className="grid gap-1" htmlFor="integrante-clave">
        <span className="text-xs">Contraseña inicial</span>
        <input id="integrante-clave" type="password" className={sala.control} value={password} required autoComplete="new-password" aria-describedby="integrante-clave-ayuda" onChange={(event) => setPassword(event.target.value)} />
      </label>
      <span id="integrante-clave-ayuda" className={`-mt-1 text-xs ${sala.dim}`}>Al menos 16 caracteres, con mayúscula, minúscula, número y símbolo. Pasásela a la persona por un canal seguro.</span>
      <fieldset className="m-0 grid gap-1 border-0 p-0">
        <legend className="mb-1 text-xs">Roles del equipo (al menos uno)</legend>
        {ROLES_DEL_EQUIPO.map((rol) => (
          <label key={rol} className="flex items-center gap-2" htmlFor={`integrante-rol-${rol}`}>
            <input id={`integrante-rol-${rol}`} type="checkbox" checked={roles.includes(rol)} onChange={(event) => setRoles((previos) => (event.target.checked ? [...previos, rol] : previos.filter((r) => r !== rol)))} />
            <span>{rol}</span>
          </label>
        ))}
      </fieldset>
      {error && <p role="alert" className={sala.error}>{error}</p>}
      <button type="submit" className={`${sala.primary} w-fit`} disabled={pending}>{pending ? "Creando…" : "Crear integrante"}</button>
    </form>
  );
}
