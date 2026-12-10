package com.visordatossig.alerta.settings

import com.visordatossig.alerta.session.KeyValueStorage
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow

/** Guarda la elección de tema en las preferencias de la app (no es un dato sensible). */
class TemaRepository(private val storage: KeyValueStorage) {
    private val state = MutableStateFlow(TemaPreferencia.from(storage.get(KEY)))
    val tema: StateFlow<TemaPreferencia> = state.asStateFlow()

    fun elegir(tema: TemaPreferencia) {
        storage.put(KEY, tema.name)
        state.value = tema
    }

    companion object {
        const val KEY = "tema"
        const val PREFS = "alerta_preferencias"
    }
}
