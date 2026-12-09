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

/** Modo inicial: Ciudadano si la cuenta lo tiene, si no el primero del equipo; null sin roles. */
fun defaultMode(modes: List<Mode>): Mode? = modes.firstOrNull()
