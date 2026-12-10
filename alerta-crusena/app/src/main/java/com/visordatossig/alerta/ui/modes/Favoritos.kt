package com.visordatossig.alerta.ui.modes

import com.visordatossig.alerta.map.FavoriteMarker
import com.visordatossig.alerta.network.LugarGuardado
import com.visordatossig.alerta.places.savedDestinations
import com.visordatossig.alerta.route.LatLon
import com.visordatossig.alerta.route.Place

/** Lugares guardados en el mapa (S26): marcador con etiqueta corta; tocarlo lo pone como destino. */
object Favoritos {
    const val MAX_LABEL = 18

    /** En el orden del servidor, con el mismo id y punto que «Tus lugares» de la búsqueda ([savedDestinations]). */
    fun markers(items: List<LugarGuardado>): List<FavoriteMarker> =
        savedDestinations(items, "").map { p -> FavoriteMarker(p.id, label(p.label), p.label, LatLon(p.lat, p.lon)) }

    fun place(marker: FavoriteMarker): Place = Place(marker.id, marker.nombre, marker.point.lat, marker.point.lon)

    private fun label(nombre: String): String {
        val t = nombre.trim()
        return if (t.length <= MAX_LABEL) t else t.take(MAX_LABEL - 1).trimEnd() + "…"
    }
}
