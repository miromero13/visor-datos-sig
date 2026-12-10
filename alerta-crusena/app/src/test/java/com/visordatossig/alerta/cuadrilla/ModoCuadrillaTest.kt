package com.visordatossig.alerta.cuadrilla

import com.visordatossig.alerta.testing.MemoryStorage
import org.junit.Assert.assertEquals
import org.junit.Test

/** S22 (T45c): la cuadrilla elige «Turno en una pantalla» o «Manos libres» y la elección queda guardada. */
class ModoCuadrillaTest {

    @Test
    fun `sin eleccion guardada arranca en Turno en una pantalla`() {
        assertEquals(ModoCuadrilla.Turno, ModoCuadrillaStore(MemoryStorage()).leer())
    }

    @Test
    fun `la eleccion se guarda y se recupera al volver a abrir`() {
        val storage = MemoryStorage()
        ModoCuadrillaStore(storage).elegir(ModoCuadrilla.ManosLibres)

        assertEquals("ManosLibres", storage.get(ModoCuadrillaStore.KEY))
        assertEquals(ModoCuadrilla.ManosLibres, ModoCuadrillaStore(storage).leer())

        ModoCuadrillaStore(storage).elegir(ModoCuadrilla.Turno)
        assertEquals(ModoCuadrilla.Turno, ModoCuadrillaStore(storage).leer())
    }

    @Test
    fun `un valor desconocido vuelve a Turno`() {
        val storage = MemoryStorage().apply { put(ModoCuadrillaStore.KEY, "Grande") }
        assertEquals(ModoCuadrilla.Turno, ModoCuadrillaStore(storage).leer())
        assertEquals(ModoCuadrilla.Turno, ModoCuadrilla.from(null))
    }

    @Test
    fun `etiquetas en la interfaz`() {
        assertEquals("Turno en una pantalla", ModoCuadrilla.Turno.etiqueta)
        assertEquals("Manos libres", ModoCuadrilla.ManosLibres.etiqueta)
    }
}
