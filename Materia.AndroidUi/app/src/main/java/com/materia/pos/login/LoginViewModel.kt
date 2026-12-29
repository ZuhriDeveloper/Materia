package com.materia.pos.login

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.materia.pos.data.ApiResult
import com.materia.pos.data.MateriaApi
import com.materia.pos.data.Session
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.launch

data class LoginUiState(val isLoading: Boolean = false, val error: String? = null)

class LoginViewModel(
    private val api: MateriaApi,
    private val onSignedIn: (Session) -> Unit,
) : ViewModel() {
    private val _state = MutableStateFlow(LoginUiState())
    val state: StateFlow<LoginUiState> = _state.asStateFlow()

    fun login(email: String, password: String) {
        if (_state.value.isLoading) return
        _state.value = LoginUiState(isLoading = true)
        viewModelScope.launch {
            _state.value = when (val result = api.login(email, password)) {
                is ApiResult.Failure -> LoginUiState(error = result.message)
                is ApiResult.Success ->
                    if (result.value.canSell) {
                        onSignedIn(result.value)
                        LoginUiState()
                    } else {
                        LoginUiState(error = "Akun ini tidak punya akses kasir.")
                    }
            }
        }
    }
}
