package com.visordatossig.alerta.testing

import okhttp3.mockwebserver.RecordedRequest

/** Solo pruebas: una parte de un `multipart/form-data` recibido por MockWebServer. */
data class FormPart(val name: String, val filename: String?, val contentType: String?, val bytes: ByteArray) {
    val text: String get() = bytes.decodeToString()
}

/** Lee las partes de un `multipart/form-data` (por nombre). */
fun RecordedRequest.formParts(): Map<String, FormPart> {
    val contentType = getHeader("Content-Type") ?: error("sin Content-Type")
    require(contentType.startsWith("multipart/form-data")) { "no es multipart: $contentType" }
    val boundary = contentType.substringAfter("boundary=").trim('"')
    val raw = body.clone().readByteArray()
    val text = String(raw, Charsets.ISO_8859_1)
    val parts = text.split("--$boundary").drop(1).filterNot { it.startsWith("--") }
    return parts.associate { part ->
        val trimmed = part.removePrefix("\r\n").removeSuffix("\r\n")
        val headerEnd = trimmed.indexOf("\r\n\r\n")
        val headers = trimmed.substring(0, headerEnd).split("\r\n")
        val content = trimmed.substring(headerEnd + 4).toByteArray(Charsets.ISO_8859_1)
        val disposition = headers.first { it.startsWith("Content-Disposition", ignoreCase = true) }
        val name = Regex("name=\"([^\"]*)\"").find(disposition)!!.groupValues[1]
        val filename = Regex("filename=\"([^\"]*)\"").find(disposition)?.groupValues?.get(1)
        val type = headers.firstOrNull { it.startsWith("Content-Type", ignoreCase = true) }?.substringAfter(":")?.trim()
        name to FormPart(name, filename, type, content)
    }
}
