package com.visordatossig.alerta.network

import kotlinx.serialization.Serializable

/** Cuenta propia (`GET /api/cuentas/yo`, backend/docs/cuentas.md). Nunca incluye el `sub` de Google. */
@Serializable
data class Cuenta(
    val id: String,
    val email: String? = null,
    val nombre: String? = null,
    val roles: List<String> = emptyList(),
    val estado: String? = null,
    val vinculadaLocal: Boolean = false,
    val fechaAlta: String? = null,
    val ultimoAcceso: String? = null,
)

@Serializable
data class Envelope<T>(val data: T)

@Serializable
data class CuentaData(val cuenta: Cuenta)

/** Respuesta de `POST /api/auth/google` y `POST /api/auth/alerta/refresh`. */
@Serializable
data class SesionData(
    val cuenta: Cuenta,
    val accessToken: String,
    val refreshToken: String,
    val expiresAt: String? = null,
)

@Serializable
data class GoogleLoginRequest(val idToken: String, val rememberMe: Boolean)

@Serializable
data class RefreshRequest(val refreshToken: String)

/**
 * Cuerpo de `POST /api/auth/alerta/logout`. [idDispositivo] (opcional, se omite si es null) es el dispositivo push que
 * la API da de baja con la sesión; la app igual lo borra antes con `DELETE /api/push/dispositivos/{id}`.
 */
@Serializable
data class LogoutRequest(val refreshToken: String, val idDispositivo: String? = null)

/** RFC 7807 que devuelve la API; `detail` ya viene en voseo. */
@Serializable
data class ProblemDetails(
    val title: String? = null,
    val status: Int? = null,
    val detail: String? = null,
    /** Código propio de la API (por ejemplo `SinRutaSegura` en `POST /api/rutas`, contrato C8). */
    val codigo: String? = null,
)
