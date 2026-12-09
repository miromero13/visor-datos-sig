package com.visordatossig.alerta.config

import com.visordatossig.alerta.BuildConfig
import com.visordatossig.alerta.map.MapDefaults
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class AppConfigTest {

    @Test
    fun mapStyleComesOnlyFromMapsDevhooh() {
        val config = AppConfig.fromBuildConfig()
        assertEquals("https://maps.devhooh.com/styles/bright.json", config.mapStyleUrl)
        assertTrue(MapDefaults.isAllowedStyle(config.mapStyleUrl))
        assertFalse(MapDefaults.isAllowedStyle("http://maps.devhooh.com/styles/bright.json"))
        assertFalse(MapDefaults.isAllowedStyle("https://tiles.example.com/styles/bright.json"))
        assertFalse(MapDefaults.isAllowedStyle("https://maps.devhooh.com.example.com/style.json"))
    }

    @Test
    fun teamLinksUseThePlanDomains() {
        // D22: el panel del equipo y el aviso de privacidad viven en alerta.devhooh.com (Etapa 11).
        assertEquals("https://alerta.devhooh.com/panel", AppConfig.PANEL_URL)
        assertEquals("https://alerta.devhooh.com/privacidad", AppConfig.PRIVACY_URL)
    }

    @Test
    fun attributionNamesOpenStreetMapAndOpenMapTiles() {
        assertTrue(MapDefaults.ATTRIBUTION.contains("© OpenStreetMap contributors"))
        assertTrue(MapDefaults.ATTRIBUTION.contains("© OpenMapTiles"))
    }

    @Test
    fun apiBaseUrlPerBuildType() {
        val config = AppConfig.fromBuildConfig()
        assertTrue(config.apiBaseUrl.endsWith("/"))
        if (BuildConfig.DEBUG) assertTrue(config.apiBaseUrl.startsWith("http"))
        else assertEquals("https://api-alerta.devhooh.com/", config.apiBaseUrl)
    }

    @Test
    fun googleSignInIsConfiguredOnlyWithAClientId() {
        assertFalse(AppConfig("https://x/", null, "s").googleSignInConfigured)
        assertFalse(AppConfig("https://x/", " ", "s").googleSignInConfigured)
        assertTrue(AppConfig("https://x/", "123.apps.googleusercontent.com", "s").googleSignInConfigured)
    }
}
