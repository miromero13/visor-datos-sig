package com.visordatossig.alerta.settings

/**
 * Modo claro u oscuro de toda la app (S22, T45a). [Sistema] (por defecto) sigue al teléfono; [Claro] es el estilo
 * «Turno en una pantalla» y [Oscuro] el de «Radar de calle» / «Manos libres».
 */
enum class TemaPreferencia {
    Sistema,
    Claro,
    Oscuro;

    fun esOscuro(sistemaOscuro: Boolean): Boolean = when (this) {
        Sistema -> sistemaOscuro
        Claro -> false
        Oscuro -> true
    }

    /** Lo que elige el botón: lo contrario de lo que se ve ahora. */
    fun alternado(sistemaOscuro: Boolean): TemaPreferencia = if (esOscuro(sistemaOscuro)) Claro else Oscuro

    companion object {
        fun from(value: String?): TemaPreferencia = entries.firstOrNull { it.name == value } ?: Sistema
    }
}
