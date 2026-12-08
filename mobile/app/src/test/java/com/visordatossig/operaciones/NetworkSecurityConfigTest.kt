package com.visordatossig.operaciones

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import org.w3c.dom.Element
import java.io.File
import javax.xml.parsers.DocumentBuilderFactory

/**
 * Release builds must reject cleartext HTTP; only the debug source set may allow it for local servers.
 * Gradle runs unit tests with the module directory (mobile/app) as working directory.
 */
class NetworkSecurityConfigTest {

    private val androidNs = "http://schemas.android.com/apk/res/android"

    private fun parse(path: String): Element {
        val file = File(path)
        assertTrue("$path must exist", file.isFile)
        val factory = DocumentBuilderFactory.newInstance().apply { isNamespaceAware = true }
        return factory.newDocumentBuilder().parse(file).documentElement
    }

    private fun Element.children(tag: String): List<Element> {
        val nodes = getElementsByTagName(tag)
        return (0 until nodes.length).map { nodes.item(it) as Element }
    }

    @Test
    fun `main manifest no longer enables cleartext and points to the network security config`() {
        val application = parse("src/main/AndroidManifest.xml").children("application").single()
        assertFalse(
            "usesCleartextTraffic must not be set in main",
            application.hasAttributeNS(androidNs, "usesCleartextTraffic")
        )
        assertEquals("@xml/network_security_config", application.getAttributeNS(androidNs, "networkSecurityConfig"))
    }

    @Test
    fun `main network security config rejects cleartext everywhere`() {
        val config = parse("src/main/res/xml/network_security_config.xml")
        val base = config.children("base-config").single()
        assertEquals("false", base.getAttribute("cleartextTrafficPermitted"))
        config.children("domain-config").forEach { domain ->
            assertFalse(
                "no domain may re-enable cleartext in release",
                domain.getAttribute("cleartextTrafficPermitted") == "true"
            )
        }
    }

    @Test
    fun `cleartext is allowed only by the debug source set`() {
        val debug = parse("src/debug/res/xml/network_security_config.xml")
        assertEquals("true", debug.children("base-config").single().getAttribute("cleartextTrafficPermitted"))
        assertFalse(File("src/release/res/xml/network_security_config.xml").exists())
    }
}
