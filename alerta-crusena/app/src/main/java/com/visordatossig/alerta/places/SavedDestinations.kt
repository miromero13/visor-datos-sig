package com.visordatossig.alerta.places

import com.visordatossig.alerta.network.LugarGuardado
import com.visordatossig.alerta.route.Place
import java.text.Normalizer
import java.util.Locale

/**
 * Lugares guardados como destinos rápidos de «¿A dónde vas?» (PT-24), en el orden del servidor. Con texto, solo los
 * que lo contienen en el nombre (sin distinguir mayúsculas ni tildes).
 */
fun savedDestinations(items: List<LugarGuardado>, query: String): List<Place> {
    val needle = fold(query.trim())
    return items
        .filter { needle.isEmpty() || fold(it.nombre).contains(needle) }
        .map { Place(id = "lugar:${it.id}", label = it.nombre, lat = it.lat, lon = it.lon) }
}

private val MARKS = Regex("\\p{M}+")

private fun fold(text: String): String = MARKS.replace(Normalizer.normalize(text, Normalizer.Form.NFD), "").lowercase(Locale.ROOT)
