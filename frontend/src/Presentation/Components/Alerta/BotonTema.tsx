import { Moon, Sun } from "lucide-react";
import { useTemaAlerta } from "@/Presentation/Hooks/useTemaAlerta";

/** Light/dark switch shared by every Alerta page; the icon shows the mode you switch to. */
export function BotonTema({ className = "" }: { className?: string }) {
  const { tema, alternar } = useTemaAlerta();
  const oscuro = tema === "dark";
  return (
    <button
      type="button"
      onClick={alternar}
      aria-pressed={oscuro}
      aria-label={oscuro ? "Cambiar a modo claro" : "Cambiar a modo oscuro"}
      title={oscuro ? "Modo claro" : "Modo oscuro"}
      className={`inline-grid size-9 shrink-0 place-items-center rounded-lg border border-[var(--a-borde-fuerte)] text-[var(--a-texto)] hover:bg-[var(--a-hover)] ${className}`}
    >
      {oscuro ? <Sun size={17} aria-hidden="true" /> : <Moon size={17} aria-hidden="true" />}
    </button>
  );
}
