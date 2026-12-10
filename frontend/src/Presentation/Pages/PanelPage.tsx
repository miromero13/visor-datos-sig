import { lazy, Suspense, useEffect, useState, type FormEvent } from "react";
import { Link } from "react-router-dom";
import { Button } from "@/Presentation/Components/ui/button";
import { Card } from "@/Presentation/Components/ui/card";
import { Input } from "@/Presentation/Components/ui/input";
import { GoogleSignInButton } from "@/Presentation/Components/GoogleSignInButton";
import { useCuentaAlerta } from "@/Presentation/Hooks/useCuentaAlerta";
import { SalaDeSituacion } from "@/Presentation/Components/Alerta/Sala/SalaDeSituacion";
import { googleClientId } from "@/Infrastructure/Google/googleIdentity";
import { precargarMapa } from "@/Infrastructure/Maps/mapServer";
import { BotonTema } from "@/Presentation/Components/Alerta/BotonTema";
import { estiloMapaDe, estiloTema, ui } from "@/Presentation/Components/Alerta/temaAlerta";
import { useTemaAlerta } from "@/Presentation/Hooks/useTemaAlerta";

const rolesDelEquipo = ["Validador", "Cuadrilla", "Administrador"];
// The shadcn outline/ghost variants switch the text to the library accent on hover; keep the theme text instead.
const textoAlPasar = "hover:text-[var(--a-texto)]";
// Mesa de escenarios (PT-64): its own chunk, with alerta-core in WebAssembly loaded only there.
const MesaDeEscenarios = lazy(() => import("./MesaDeEscenarios"));
// Alerta administration (T34): its own chunk, only for the Administrador role.
const AdminAlerta = lazy(() => import("./AdminAlerta"));

/**
 * `/panel` of Alerta Cruceña: the team enters with Google or with the local account linked to it (D30); both give
 * the same roles. A team member gets the Sala de situación (PT-21) with this account box inside "Tu cuenta". The
 * water-module login at `/login` is unchanged. `vista="escenarios"` (`/panel/escenarios`) gives a team member the Mesa de
 * escenarios instead, behind the same guard. `vista="admin"` (`/panel/admin`) gives an Administrador the Alerta
 * administration; any other team role gets a clear message and no admin request is made.
 */
export function PanelPage({ googleClientId: clientId = googleClientId(), vista = "sala" }: { googleClientId?: string; vista?: "sala" | "escenarios" | "admin" }) {
  const { cuenta, loading, error, setError, signInGoogle, signInLocal, vincularLocal, logout, eliminar } = useCuentaAlerta();
  const [login, setLogin] = useState("");
  const [password, setPassword] = useState("");
  const [pending, setPending] = useState(false);
  const [confirmDelete, setConfirmDelete] = useState(false);
  const [deleted, setDeleted] = useState(false);
  const { tema } = useTemaAlerta();
  // The Sala uses the map-server style of the theme (dark.json or bright.json): warm it up while the session check runs
  // (T41d, T43d).
  useEffect(() => { void precargarMapa(estiloMapaDe(tema)); }, [tema]);
  // Screens owned by this page (session check, login, «sin rol del equipo») carry the theme root; the Sala, the Mesa and
  // the administration set their own.
  const raiz = estiloTema(tema);

  async function submit(event: FormEvent<HTMLFormElement>, action: (login: string, password: string) => Promise<boolean>) {
    event.preventDefault();
    setPending(true);
    if (await action(login, password)) setPassword("");
    setPending(false);
  }

  async function deleteAccount() {
    setPending(true);
    if (await eliminar()) setDeleted(true);
    setPending(false);
    setConfirmDelete(false);
  }

  if (loading) {
    return (
      <div style={raiz} className={`min-h-[100dvh] ${ui.pagina}`}>
        <p role="status" className={`m-0 p-8 text-center text-sm ${ui.tenue}`}>Verificando sesión…</p>
      </div>
    );
  }
  const equipo = cuenta?.roles.some((rol) => rolesDelEquipo.includes(rol)) ?? false;
  const tarjeta = (
    <Card className="block w-full max-w-[470px] rounded-[18px] border border-[var(--a-borde)] bg-[var(--a-panel)] p-7 text-[var(--a-texto)] shadow-none sm:p-10">
        <p className={`mb-2 text-xs font-semibold tracking-wide ${ui.acento}`}>Alerta Cruceña</p>
        <h1 className={`text-2xl font-semibold tracking-tight ${ui.texto}`}>Panel del equipo</h1>
        {deleted && <p role="status" className={`mt-4 text-sm ${ui.tenue}`}>Tu cuenta fue eliminada.</p>}
        {cuenta ? (
          <div className={`mt-6 grid gap-4 text-sm ${ui.texto}`}>
            <p>Sesión iniciada como {cuenta.nombre ?? cuenta.email}</p>
            <p>Roles: {cuenta.roles.join(", ")}</p>
            {!equipo && <p className={ui.tenue}>Tu cuenta todavía no tiene un rol del equipo. Pedíselo a una persona administradora.</p>}
            {equipo && cuenta.vinculadaLocal && <p className={ui.tenue}>Tu cuenta local está vinculada: entrás con Google o con tu usuario local y tenés los mismos roles.</p>}
            {equipo && !cuenta.vinculadaLocal && (
              <form className={`grid gap-2 border-t ${ui.borde} pt-4`} onSubmit={(event) => void submit(event, vincularLocal)}>
                <p className="font-medium">Vinculá tu cuenta local</p>
                <label htmlFor="link-login">Usuario local</label>
                <Input id="link-login" className={ui.control} autoComplete="username" value={login} onChange={(event) => setLogin(event.target.value)} required />
                <label htmlFor="link-password">Contraseña local</label>
                <Input id="link-password" className={ui.control} type="password" autoComplete="current-password" value={password} onChange={(event) => setPassword(event.target.value)} required />
                <Button type="submit" variant="outline" className={`${ui.secundario} ${textoAlPasar}`} disabled={pending}>Vincular cuenta local</Button>
              </form>
            )}
            {error && <p role="alert" className={ui.error}>{error}</p>}
            <div className={`flex flex-wrap gap-2 border-t ${ui.borde} pt-4`}>
              <Button type="button" variant="outline" className={`${ui.secundario} ${textoAlPasar}`} onClick={() => void logout()}>Cerrar sesión</Button>
              {!confirmDelete && <Button type="button" variant="ghost" className={`text-[var(--a-tinta-peligro)] ${ui.hover} hover:text-[var(--a-tinta-peligro)]`} onClick={() => setConfirmDelete(true)}>Eliminar mi cuenta</Button>}
            </div>
            {confirmDelete && (
              <div className="grid gap-2 rounded-md border border-[var(--a-peligro)] bg-[var(--a-hover)] p-3">
                <p>Se borran tus lugares guardados y tus dispositivos, y se quitan tus roles. Tus reportes se conservan sin tu nombre ni tu cuenta. No se puede deshacer.</p>
                <div className="flex gap-2">
                  <Button type="button" variant="destructive" disabled={pending} onClick={() => void deleteAccount()}>Sí, eliminar mi cuenta</Button>
                  <Button type="button" variant="ghost" className={`${ui.texto} ${ui.hover} ${textoAlPasar}`} onClick={() => setConfirmDelete(false)}>Cancelar</Button>
                </div>
              </div>
            )}
          </div>
        ) : (
          <div className="mt-6 grid gap-5">
            {clientId && <GoogleSignInButton clientId={clientId} onCredential={(credential) => void signInGoogle(credential)} onError={setError} />}
            <form className={`grid gap-2 border-t ${ui.borde} pt-5`} onSubmit={(event) => void submit(event, signInLocal)}>
              <p className={`text-sm font-medium ${ui.texto}`}>Ingresá con tu cuenta local del equipo</p>
              <p className={`text-xs ${ui.tenue}`}>¿No tenés cuenta de Google? Pedile a una persona administradora que vincule tu usuario local; después entrás acá con tu usuario y contraseña.</p>
              <label className={`text-sm ${ui.texto}`} htmlFor="panel-login">Usuario</label>
              <Input id="panel-login" className={ui.control} autoComplete="username" value={login} onChange={(event) => setLogin(event.target.value)} required />
              <label className={`text-sm ${ui.texto}`} htmlFor="panel-password">Contraseña</label>
              <Input id="panel-password" className={ui.control} type="password" autoComplete="current-password" value={password} onChange={(event) => setPassword(event.target.value)} required />
              <Button className={`mt-2 ${ui.primario}`} type="submit" disabled={pending}>Ingresar con cuenta local</Button>
            </form>
            {error && <p role="alert" className={ui.error}>{error}</p>}
          </div>
        )}
      </Card>
  );
  if (cuenta && equipo && vista === "escenarios") {
    return (
      <Suspense fallback={<p role="status" style={raiz} className={`m-0 min-h-[100dvh] p-8 text-center text-sm ${ui.pagina} ${ui.tenue}`}>Abriendo la Mesa de escenarios…</p>}>
        <MesaDeEscenarios cuenta={cuenta}>{tarjeta}</MesaDeEscenarios>
      </Suspense>
    );
  }
  if (cuenta && equipo && vista === "admin") {
    if (!cuenta.roles.includes("Administrador")) {
      return (
        <main style={raiz} className={`relative flex min-h-[100dvh] items-center justify-center px-5 py-10 ${ui.pagina}`}>
          <BotonTema className="absolute right-4 top-4" />
          <Card className="block w-full max-w-[470px] rounded-[18px] border border-[var(--a-borde)] bg-[var(--a-panel)] p-7 text-[var(--a-texto)] shadow-none sm:p-10">
            <p className={`mb-2 text-xs font-semibold tracking-wide ${ui.acento}`}>Alerta Cruceña</p>
            <h1 className={`text-2xl font-semibold tracking-tight ${ui.texto}`}>Administración</h1>
            <p role="alert" className={`mt-4 text-sm ${ui.texto}`}>La administración de Alerta Cruceña es solo para personas con rol Administrador. Si la necesitás, pedile el rol a una persona administradora.</p>
            <Link to="/panel" className={`mt-4 inline-block text-sm font-medium underline ${ui.acento}`}>Volver a la Sala</Link>
          </Card>
        </main>
      );
    }
    return (
      <Suspense fallback={<p role="status" style={raiz} className={`m-0 min-h-[100dvh] p-8 text-center text-sm ${ui.pagina} ${ui.tenue}`}>Abriendo la administración…</p>}>
        <AdminAlerta cuenta={cuenta}>{tarjeta}</AdminAlerta>
      </Suspense>
    );
  }
  if (cuenta && equipo) return <SalaDeSituacion cuenta={cuenta}>{tarjeta}</SalaDeSituacion>;
  return (
    <main style={raiz} className={`relative flex min-h-[100dvh] items-center justify-center px-5 py-10 ${ui.pagina}`}>
      <BotonTema className="absolute right-4 top-4" />
      {tarjeta}
    </main>
  );
}
