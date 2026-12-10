package com.visordatossig.alerta.cuadrilla

import com.visordatossig.alerta.session.KeyValueStorage

/** Los dos modos de la cuadrilla (S22, T45c): mismo diseño y mismos datos, distinto tamaño y ritmo. */
enum class ModoCuadrilla(val etiqueta: String) {
    Turno("Turno en una pantalla"),
    ManosLibres("Manos libres");

    companion object {
        fun from(value: String?): ModoCuadrilla = entries.firstOrNull { it.name == value } ?: Turno
    }
}

/** Guarda el modo elegido en las preferencias de la app (no es un dato sensible). */
class ModoCuadrillaStore(private val storage: KeyValueStorage) {
    fun leer(): ModoCuadrilla = ModoCuadrilla.from(storage.get(KEY))

    fun elegir(modo: ModoCuadrilla) = storage.put(KEY, modo.name)

    companion object {
        const val KEY = "cuadrilla_modo"
        /** Mismo archivo de preferencias que el tema (TemaRepository.PREFS). */
        const val PREFS = "alerta_preferencias"
    }
}
