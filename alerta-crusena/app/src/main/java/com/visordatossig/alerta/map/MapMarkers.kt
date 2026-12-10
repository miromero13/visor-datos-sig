package com.visordatossig.alerta.map

import com.visordatossig.alerta.route.LatLon

/** Un lugar guardado dibujado en el mapa (S26): [label] es la etiqueta corta; [nombre], el nombre completo. */
data class FavoriteMarker(val id: String, val label: String, val nombre: String, val point: LatLon)

/** El vehículo durante el viaje: flecha girada según el rumbo. */
data class VehicleMarker(val point: LatLon, val bearing: Double)
