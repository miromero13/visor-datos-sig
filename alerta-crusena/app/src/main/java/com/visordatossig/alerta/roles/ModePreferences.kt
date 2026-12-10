package com.visordatossig.alerta.roles

import com.visordatossig.alerta.session.KeyValueStorage

/**
 * S27: el modo con que abre la app para cada cuenta. Sin elección a mano manda la prioridad por rol ([defaultMode]); si
 * la persona cambió de modo, se recuerda el último por id de cuenta y se restaura solo si la cuenta todavía tiene ese rol
 * (los roles se vuelven a leer de `GET /api/cuentas/yo` en cada arranque). No son datos sensibles: van en
 * `alerta_preferencias`, como el tema.
 */
class ModePreferences(private val storage: KeyValueStorage) {

    /** Último modo elegido a mano por la cuenta, o null. */
    fun remembered(accountId: String): Mode? {
        val stored = storage.get(modeKey(accountId)) ?: return null
        return Mode.entries.firstOrNull { it.name == stored }
    }

    /** Solo para cambios hechos a mano (no para los que abre un aviso tocado). */
    fun rememberManualChoice(accountId: String, mode: Mode) = storage.put(modeKey(accountId), mode.name)

    /** Modo de inicio: el recordado si la cuenta todavía tiene ese rol; si no, se olvida y manda la prioridad por rol. */
    fun startMode(accountId: String, modes: List<Mode>): Mode? {
        val remembered = remembered(accountId)
        if (remembered != null && remembered in modes) return remembered
        if (storage.get(modeKey(accountId)) != null) storage.remove(modeKey(accountId))
        return defaultMode(modes)
    }

    /**
     * True una sola vez por cuenta, al entrar a Cuadrilla con Ciudadano disponible para cambiar (si no, el aviso diría
     * algo que no se puede hacer). Al devolver true queda marcado como mostrado.
     */
    fun takeCuadrillaHint(accountId: String, start: Mode, modes: List<Mode>): Boolean {
        if (start != Mode.Cuadrilla || Mode.Ciudadano !in modes) return false
        if (storage.get(hintKey(accountId)) != null) return false
        storage.put(hintKey(accountId), "1")
        return true
    }

    companion object {
        /** El mismo archivo de preferencias que el tema (`TemaRepository.PREFS`). */
        const val PREFS = "alerta_preferencias"
        const val CUADRILLA_HINT = "Entraste a tu sección de cuadrilla. Podés cambiar a Ciudadano desde el menú."

        fun modeKey(accountId: String) = "modo_inicio_$accountId"
        fun hintKey(accountId: String) = "aviso_cuadrilla_$accountId"
    }
}
