package com.visordatossig.alerta.map

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

/** S22 (T45a): mapa base claro u oscuro, siempre de maps.devhooh.com. */
class MapDefaultsTest {

    @Test
    fun `estilo claro y oscuro de maps devhooh com`() {
        assertEquals("https://maps.devhooh.com/styles/bright.json", MapDefaults.styleUrl(oscuro = false))
        assertEquals("https://maps.devhooh.com/styles/dark.json", MapDefaults.styleUrl(oscuro = true))
    }

    @Test
    fun `ambos estilos pasan el anclaje de host y otros hosts no`() {
        assertTrue(MapDefaults.isAllowedStyle(MapDefaults.styleUrl(oscuro = false)))
        assertTrue(MapDefaults.isAllowedStyle(MapDefaults.styleUrl(oscuro = true)))
        assertFalse(MapDefaults.isAllowedStyle("https://tiles.example.com/styles/dark.json"))
        assertFalse(MapDefaults.isAllowedStyle("http://maps.devhooh.com/styles/dark.json"))
        assertFalse(MapDefaults.isAllowedStyle("https://maps.devhooh.com.example.com/styles/dark.json"))
    }

    @Test
    fun `el estilo configurado de maps devhooh com sigue al tema`() {
        val configurado = "https://maps.devhooh.com/styles/bright.json"
        assertEquals("https://maps.devhooh.com/styles/dark.json", MapDefaults.styleFor(configurado, oscuro = true))
        assertEquals("https://maps.devhooh.com/styles/bright.json", MapDefaults.styleFor(configurado, oscuro = false))
        // Un estilo que no es uno de los dos del servidor queda como está (y el mapa lo rechaza si no está permitido).
        assertEquals("https://tiles.example.com/x.json", MapDefaults.styleFor("https://tiles.example.com/x.json", oscuro = true))
    }
}
