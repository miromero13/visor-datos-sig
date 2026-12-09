import { useEffect, useState } from "react";
import { obtenerFoto } from "@/Application/Services/alertaEquipo";
import { RESULTADO_TEXTO, type EjecucionOrden } from "@/Application/Services/alertaCuadrillas";
import { sala } from "./salaStyles";

/** Execution photo: private, fetched with the session and shown as a `blob:` URL (never a public URL). */
export function FotoEjecucion({ ejecucion }: { ejecucion: EjecucionOrden }) {
  const [foto, setFoto] = useState<{ url: string } | { error: string } | null>(null);
  useEffect(() => {
    if (!ejecucion.fotoUrl) return;
    let activo = true;
    let objectUrl: string | null = null;
    obtenerFoto(ejecucion.fotoUrl)
      .then((blob) => {
        if (!activo) return;
        objectUrl = URL.createObjectURL(blob);
        setFoto({ url: objectUrl });
      })
      .catch((cause) => { if (activo) setFoto({ error: cause instanceof Error ? cause.message : "No pudimos cargar la foto." }); });
    return () => {
      activo = false;
      if (objectUrl) URL.revokeObjectURL(objectUrl);
    };
  }, [ejecucion.fotoUrl]);
  if (!ejecucion.tieneFoto) return <span className={sala.dim}>Sin foto</span>;
  if (foto && "url" in foto) return <img src={foto.url} alt={`Foto de la ejecución (${RESULTADO_TEXTO[ejecucion.resultado] ?? ejecucion.resultado})`} className="max-h-60 w-full rounded-lg object-cover" />;
  if (foto && "error" in foto) return <span className={sala.error}>{foto.error}</span>;
  return <span role="status" className={sala.muted}>Cargando foto…</span>;
}
