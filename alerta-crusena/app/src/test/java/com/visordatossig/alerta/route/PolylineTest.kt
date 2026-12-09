package com.visordatossig.alerta.route

import org.junit.Assert.assertEquals
import org.junit.Test

class PolylineTest {

    private fun assertPoints(expected: List<LatLon>, actual: List<LatLon>) {
        assertEquals(expected.size, actual.size)
        expected.zip(actual).forEach { (e, a) ->
            assertEquals(e.lat, a.lat, 1e-9)
            assertEquals(e.lon, a.lon, 1e-9)
        }
    }

    @Test
    fun decodesTheReferencePolylineWithFiveDecimals() {
        // Ejemplo de la documentación del formato de polilíneas codificadas.
        assertPoints(
            listOf(LatLon(38.5, -120.2), LatLon(40.7, -120.95), LatLon(43.252, -126.453)),
            Polyline.decode("_p~iF~ps|U_ulLnnqC_mqNvxq`@", precision = 5),
        )
    }

    @Test
    fun decodesSixDecimalsAsOsrmPolyline6() {
        val points = listOf(LatLon(-17.783412, -63.182145), LatLon(-17.790001, -63.17), LatLon(-17.832, -63.126))
        assertPoints(points, Polyline.decode(RouteRepositoryTest.encode(points), precision = 6))
    }

    @Test
    fun emptyInputHasNoPoints() {
        assertEquals(emptyList<LatLon>(), Polyline.decode(""))
    }

    @Test(expected = IllegalArgumentException::class)
    fun truncatedInputIsRejected() {
        Polyline.decode("_p~iF~ps|U_", precision = 5)
    }
}
