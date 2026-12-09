package com.visordatossig.alerta.offline

import com.visordatossig.alerta.route.RouteFormat
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

/** Estados de «Copia sin conexión» y la hora de la copia de restricciones (voseo, hora de Santa Cruz). */
class OfflineCopyTextsTest {

    private val copy = OfflineCopy(
        grafo = GrafoVigente(
            idArchivoGrafo = 12,
            idInstantanea = 4,
            versionFormato = 1,
            versionMotor = "alerta-core 0.1.0",
            sha256 = "ab".repeat(32),
            tamanoBytes = 2_781_234,
            fechaInstantaneaOsm = "2026-12-07T21:21:35+00:00",
        ),
        grafoDescargadoEn = "2026-12-09T12:00:00Z",
        restricciones = listOf(
            RestriccionVigente(60, "Bloqueo", null, "2026-12-09T14:00:00+00:00", null),
            RestriccionVigente(61, "Penalizacion", 2500, "2026-12-09T14:00:00+00:00", null),
        ),
        restriccionesAl = "2026-12-09T15:04:59.987+00:00",
        restriccionesDescargadasEn = "2026-12-09T15:05:00Z",
    )

    @Test
    fun restrictionsTimeIsShownInSantaCruzTime() {
        assertEquals("Restricciones al 09/12/2026 11:04", RouteFormat.restrictionsAt("2026-12-09T15:04:59.987+00:00"))
        assertNull(RouteFormat.restrictionsAt(null))
        assertNull(RouteFormat.restrictionsAt("no es fecha"))
    }

    @Test
    fun withoutACopyItSaysHowToGetOne() {
        assertEquals(
            OfflineCopyStatusText(
                "Todavía no hay copia sin conexión en este teléfono",
                listOf("Con conexión se descarga sola. También podés tocar «Actualizar ahora»."),
            ),
            OfflineCopyTexts.status(OfflineCopyState()),
        )
    }

    @Test
    fun aCopyShowsVersionOsmDateRestrictionsTimeAndSize() {
        assertEquals(
            OfflineCopyStatusText(
                "Copia sin conexión lista",
                listOf(
                    "Red vial: archivo 12, instantánea 4 (formato 1, alerta-core 0.1.0)",
                    "Red vial de OpenStreetMap del 07/12/2026",
                    "Restricciones al 09/12/2026 11:04 (2 restricciones)",
                    "Tamaño: 2,8 MB",
                    "Red vial descargada el 09/12/2026 08:00",
                    "Restricciones descargadas el 09/12/2026 11:05",
                ),
            ),
            OfflineCopyTexts.status(OfflineCopyState(copy = copy)),
        )
    }

    @Test
    fun runningAndErrorsAreShownBelowTheCopy() {
        val running = OfflineCopyTexts.status(OfflineCopyState(copy = copy.copy(restricciones = listOf(copy.restricciones[0])), running = true))
        assertEquals("Restricciones al 09/12/2026 11:04 (1 restricción)", running.lines[2])
        assertEquals("Actualizando…", running.lines.last())

        val failed = OfflineCopyTexts.status(OfflineCopyState(copy = copy.copy(restricciones = emptyList()), lastError = OfflineCopyMessages.NETWORK))
        assertEquals("Restricciones al 09/12/2026 11:04 (sin restricciones)", failed.lines[2])
        assertEquals("No se actualizó: ${OfflineCopyMessages.NETWORK}", failed.lines.last())
    }

    @Test
    fun sizes() {
        assertEquals("644 B", OfflineCopyTexts.size(644))
        assertEquals("12,3 KB", OfflineCopyTexts.size(12_345))
        assertEquals("2,8 MB", OfflineCopyTexts.size(2_781_234))
    }
}
