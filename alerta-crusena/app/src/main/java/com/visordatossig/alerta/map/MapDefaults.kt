package com.visordatossig.alerta.map

/**
 * Mapa base (plan §5.1, Etapa 2; S22): estilo claro (`bright`) u oscuro (`dark`) según el tema, servido por maps.devhooh.com (no se modifica, D11). La atribución
 * siempre visible es la que exigen los datos de OpenStreetMap y el esquema OpenMapTiles.
 */
object MapDefaults {
    const val STYLE_HOST = "maps.devhooh.com"
    /** Photon (`/photon/`) y OSRM (`/osrm/`) del mismo servidor. */
    const val MAP_SERVER_URL = "https://maps.devhooh.com/"
    const val ATTRIBUTION = "© OpenStreetMap contributors · © OpenMapTiles"

    /** Centro inicial de la cámara: Plaza 24 de Septiembre, Santa Cruz de la Sierra. */
    const val START_LATITUDE = -17.7834
    const val START_LONGITUDE = -63.1821
    const val START_ZOOM = 12.5

    const val STYLE_BRIGHT = MAP_SERVER_URL + "styles/bright.json"
    const val STYLE_DARK = MAP_SERVER_URL + "styles/dark.json"

    /** Estilo de maps.devhooh.com para el tema claro u oscuro. */
    fun styleUrl(oscuro: Boolean): String = if (oscuro) STYLE_DARK else STYLE_BRIGHT

    /** El estilo configurado, si es uno de los dos del servidor, sigue al tema; cualquier otro queda igual. */
    fun styleFor(configured: String, oscuro: Boolean): String =
        if (configured == STYLE_BRIGHT || configured == STYLE_DARK) styleUrl(oscuro) else configured

    /** Solo se aceptan estilos HTTPS de [STYLE_HOST]. */
    fun isAllowedStyle(url: String): Boolean =
        runCatching { java.net.URI(url) }.getOrNull()?.let { it.scheme == "https" && it.host == STYLE_HOST } ?: false
}
