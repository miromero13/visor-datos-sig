/**
 * Hostname routing (T12c): the same bundle answers on several domains. A landing host keeps the VisorDatosSIG landing
 * at `/` (and for unknown paths); any other host (alerta.devhooh.com, localhost, …) gets the Alerta Cruceña public map
 * at `/`. `/sig` shows the landing on every host.
 *
 * `VITE_SIG_LANDING_HOSTS`: comma-separated list; each entry is an exact hostname or a prefix wildcard ending in `.*`
 * (`sig.*` = any host starting with `sig.`). Default: `sig.devhooh.com,sig.*`.
 */
export const HOSTS_DE_PORTADA_POR_DEFECTO = ["sig.devhooh.com", "sig.*"];

export function hostsDePortada(valor: string | undefined = import.meta.env.VITE_SIG_LANDING_HOSTS): string[] {
  const hosts = (valor ?? "").split(",").map((host) => host.trim().toLowerCase()).filter(Boolean);
  return hosts.length > 0 ? hosts : HOSTS_DE_PORTADA_POR_DEFECTO;
}

export function esHostDePortada(hostname: string, hosts: string[] = hostsDePortada()): boolean {
  const host = hostname.toLowerCase();
  return hosts.some((entrada) => (entrada.endsWith(".*") ? host.startsWith(entrada.slice(0, -1)) && host.length > entrada.length - 1 : host === entrada));
}
