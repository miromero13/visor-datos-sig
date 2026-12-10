package com.visordatossig.alerta.ui.modes

import com.visordatossig.alerta.network.LugarGuardado
import com.visordatossig.alerta.route.LatLon
import org.junit.Assert.assertEquals
import org.junit.Test

/** S26: marcadores de los lugares guardados (etiqueta corta) y su destino. */
class FavoritosTest {
    @Test
    fun markersKeepTheServerOrderWithShortLabels() {
        val items = listOf(
            LugarGuardado("a", "  Casa ", -17.78, -63.18),
            LugarGuardado("b", "Oficina de la Cooperativa de Agua", -17.79, -63.17),
        )
        val markers = Favoritos.markers(items)
        assertEquals(listOf("lugar:a", "lugar:b"), markers.map { it.id })
        assertEquals("Casa", markers[0].label)
        assertEquals("Oficina de la Coo…", markers[1].label)
        assertEquals(18, markers[1].label.length)
        assertEquals("Oficina de la Cooperativa de Agua", markers[1].nombre)
        assertEquals(LatLon(-17.79, -63.17), markers[1].point)
        assertEquals(Favoritos.MAX_LABEL, 18)
        // El destino es el mismo que ofrece «Tus lugares» en la búsqueda.
        assertEquals(com.visordatossig.alerta.places.savedDestinations(items, "")[1], Favoritos.place(markers[1]))
    }
}
