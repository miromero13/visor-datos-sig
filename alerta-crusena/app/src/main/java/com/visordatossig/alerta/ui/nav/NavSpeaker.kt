package com.visordatossig.alerta.ui.nav

import android.content.Context
import android.media.AudioAttributes
import android.media.AudioFocusRequest
import android.media.AudioManager
import android.speech.tts.TextToSpeech
import android.speech.tts.UtteranceProgressListener
import java.util.Locale
import java.util.concurrent.atomic.AtomicLong

/**
 * Voz de la navegación (S26): TextToSpeech del teléfono en español (es-BO o, si no está, es), con los atributos de
 * audio de guía de navegación y foco de audio transitorio que baja el volumen de la música (se libera al terminar de
 * hablar). Si el teléfono no tiene voz en español, [onUnavailable] avisa y no se dice nada.
 */
class NavSpeaker(context: Context, private val onUnavailable: () -> Unit) : TextToSpeech.OnInitListener {
    private val audio: AudioManager? = context.getSystemService(AudioManager::class.java)
    private val attributes = AudioAttributes.Builder()
        .setUsage(AudioAttributes.USAGE_ASSISTANCE_NAVIGATION_GUIDANCE)
        .setContentType(AudioAttributes.CONTENT_TYPE_SPEECH)
        .build()
    private val focus = AudioFocusRequest.Builder(AudioManager.AUDIOFOCUS_GAIN_TRANSIENT_MAY_DUCK)
        .setAudioAttributes(attributes)
        .setOnAudioFocusChangeListener { change -> if (change == AudioManager.AUDIOFOCUS_LOSS) stop() }
        .build()
    private val ids = AtomicLong()
    @Volatile private var ready = false
    @Volatile private var closed = false
    private val pending = ArrayDeque<String>()
    private val tts = TextToSpeech(context.applicationContext, this)

    override fun onInit(status: Int) {
        if (closed) return
        if (status != TextToSpeech.SUCCESS) {
            onUnavailable()
            return
        }
        val bolivia = tts.setLanguage(Locale.forLanguageTag("es-BO"))
        val ok = bolivia >= TextToSpeech.LANG_AVAILABLE || tts.setLanguage(Locale.forLanguageTag("es")) >= TextToSpeech.LANG_AVAILABLE
        if (!ok) {
            onUnavailable()
            return
        }
        tts.setAudioAttributes(attributes)
        tts.setOnUtteranceProgressListener(object : UtteranceProgressListener() {
            override fun onStart(utteranceId: String?) = Unit
            override fun onDone(utteranceId: String?) = release()
            @Deprecated("Deprecated in Java")
            override fun onError(utteranceId: String?) = release()
            override fun onError(utteranceId: String?, errorCode: Int) = release()
        })
        ready = true
        synchronized(pending) {
            while (pending.isNotEmpty()) say(pending.removeFirst())
        }
    }

    fun speak(text: String) {
        if (closed) return
        if (!ready) {
            synchronized(pending) {
                pending.clear() // solo la última indicación sirve
                pending += text
            }
            return
        }
        say(text)
    }

    private fun say(text: String) {
        val granted = audio?.requestAudioFocus(focus) == AudioManager.AUDIOFOCUS_REQUEST_GRANTED
        if (!granted) return
        tts.speak(text, TextToSpeech.QUEUE_ADD, null, "alerta-nav-${ids.incrementAndGet()}")
    }

    private fun release() {
        if (!tts.isSpeaking) audio?.abandonAudioFocusRequest(focus)
    }

    /** Corta lo que se está diciendo (silencio). */
    fun stop() {
        if (ready) tts.stop()
        audio?.abandonAudioFocusRequest(focus)
    }

    fun shutdown() {
        closed = true
        stop()
        tts.shutdown()
    }
}
