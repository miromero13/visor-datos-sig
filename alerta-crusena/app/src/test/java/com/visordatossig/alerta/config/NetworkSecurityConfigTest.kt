package com.visordatossig.alerta.config

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import org.w3c.dom.Element
import java.io.File
import javax.xml.parsers.DocumentBuilderFactory

/**
 * Release solo HTTPS; únicamente el source set debug permite HTTP (API local). Gradle corre las pruebas unitarias con
 * el directorio del módulo (alerta-crusena/app) como directorio de trabajo.
 */
class NetworkSecurityConfigTest {

    private val androidNs = "http://schemas.android.com/apk/res/android"

    private fun parse(path: String): Element {
        val file = File(path)
        assertTrue("$path tiene que existir", file.isFile)
        val factory = DocumentBuilderFactory.newInstance().apply { isNamespaceAware = true }
        return factory.newDocumentBuilder().parse(file).documentElement
    }

    private fun Element.children(tag: String): List<Element> {
        val nodes = getElementsByTagName(tag)
        return (0 until nodes.length).map { nodes.item(it) as Element }
    }

    @Test
    fun manifestPointsToTheNetworkSecurityConfigAndNeverEnablesCleartext() {
        val application = parse("src/main/AndroidManifest.xml").children("application").single()
        assertFalse(application.hasAttributeNS(androidNs, "usesCleartextTraffic"))
        assertEquals("@xml/network_security_config", application.getAttributeNS(androidNs, "networkSecurityConfig"))
    }

    @Test
    fun mainConfigRejectsCleartextEverywhere() {
        val config = parse("src/main/res/xml/network_security_config.xml")
        assertEquals("false", config.children("base-config").single().getAttribute("cleartextTrafficPermitted"))
        config.children("domain-config").forEach { domain ->
            assertFalse(domain.getAttribute("cleartextTrafficPermitted") == "true")
        }
    }

    @Test
    fun cleartextIsAllowedOnlyByTheDebugSourceSet() {
        val debug = parse("src/debug/res/xml/network_security_config.xml")
        assertEquals("true", debug.children("base-config").single().getAttribute("cleartextTrafficPermitted"))
        assertFalse(File("src/release/res/xml/network_security_config.xml").exists())
    }
}
