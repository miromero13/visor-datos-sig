package com.visordatossig.alerta.roles

/** Modos de la app (plan §5.3, Etapa 6): cada uno aparece solo con su rol en `GET /api/cuentas/yo`. */
enum class Mode(val role: String, val label: String, val route: String) {
    Ciudadano("Ciudadano", "Ciudadano", "modo/ciudadano"),
    Validador("Validador", "Validador", "modo/validador"),
    Cuadrilla("Cuadrilla", "Cuadrilla", "modo/cuadrilla"),
    Administrador("Administrador", "Administrador", "modo/administrador"),
}

/** Modos de los roles de la cuenta, en orden fijo; los roles desconocidos se ignoran. */
fun modesFor(roles: Collection<String>): List<Mode> =
    Mode.entries.filter { mode -> roles.any { it.trim().equals(mode.role, ignoreCase = true) } }

/** S27: prioridad del modo de inicio; una cuenta del equipo entra a su sección aunque también sea Ciudadano. */
val START_PRIORITY: List<Mode> = listOf(Mode.Cuadrilla, Mode.Validador, Mode.Administrador, Mode.Ciudadano)

/**
 * Modo inicial sin elección a mano: Cuadrilla, después Validador, Administrador y Ciudadano; null sin roles. La barra
 * inferior conserva el orden fijo de [modesFor]. La elección recordada por cuenta está en [ModePreferences].
 */
fun defaultMode(modes: List<Mode>): Mode? = START_PRIORITY.firstOrNull { it in modes }
