package com.visordatossig.alerta.settings

import com.visordatossig.alerta.testing.MainDispatcherRule
import com.visordatossig.alerta.testing.MemoryStorage
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test

/** S22 (T45a): modo claro y oscuro con un botón; por defecto sigue al sistema y la elección se guarda. */
class TemaPreferenciaTest {

    @get:Rule
    val main = MainDispatcherRule()

    @Test
    fun `sin eleccion guardada sigue al sistema`() {
        val repo = TemaRepository(MemoryStorage())
        assertEquals(TemaPreferencia.Sistema, repo.tema.value)
    }

    @Test
    fun `Sistema resuelve con el modo del telefono`() {
        assertTrue(TemaPreferencia.Sistema.esOscuro(sistemaOscuro = true))
        assertFalse(TemaPreferencia.Sistema.esOscuro(sistemaOscuro = false))
    }

    @Test
    fun `Claro y Oscuro mandan sobre el sistema`() {
        assertFalse(TemaPreferencia.Claro.esOscuro(sistemaOscuro = true))
        assertFalse(TemaPreferencia.Claro.esOscuro(sistemaOscuro = false))
        assertTrue(TemaPreferencia.Oscuro.esOscuro(sistemaOscuro = false))
        assertTrue(TemaPreferencia.Oscuro.esOscuro(sistemaOscuro = true))
    }

    @Test
    fun `la eleccion se guarda y se recupera al volver a abrir`() {
        val storage = MemoryStorage()
        TemaRepository(storage).elegir(TemaPreferencia.Oscuro)
        assertEquals(TemaPreferencia.Oscuro, TemaRepository(storage).tema.value)
        TemaRepository(storage).elegir(TemaPreferencia.Claro)
        assertEquals(TemaPreferencia.Claro, TemaRepository(storage).tema.value)
    }

    @Test
    fun `un valor guardado desconocido vuelve a Sistema`() {
        val storage = MemoryStorage().apply { values[TemaRepository.KEY] = "Sepia" }
        assertEquals(TemaPreferencia.Sistema, TemaRepository(storage).tema.value)
    }

    @Test
    fun `el boton alterna segun lo que se ve y lo guarda`() {
        val storage = MemoryStorage()
        val viewModel = TemaViewModel(TemaRepository(storage))
        // Sistema oscuro: se ve oscuro, el botón pasa a claro.
        viewModel.alternar(sistemaOscuro = true)
        assertEquals(TemaPreferencia.Claro, viewModel.tema.value)
        viewModel.alternar(sistemaOscuro = true)
        assertEquals(TemaPreferencia.Oscuro, viewModel.tema.value)
        assertEquals(TemaPreferencia.Oscuro, TemaRepository(storage).tema.value)
    }
}
