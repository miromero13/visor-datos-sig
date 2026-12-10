package com.visordatossig.alerta.settings

import androidx.lifecycle.ViewModel
import dagger.hilt.android.lifecycle.HiltViewModel
import kotlinx.coroutines.flow.StateFlow
import javax.inject.Inject

@HiltViewModel
class TemaViewModel @Inject constructor(private val repository: TemaRepository) : ViewModel() {
    val tema: StateFlow<TemaPreferencia> = repository.tema

    fun elegir(tema: TemaPreferencia) = repository.elegir(tema)

    fun alternar(sistemaOscuro: Boolean) = repository.elegir(tema.value.alternado(sistemaOscuro))
}
