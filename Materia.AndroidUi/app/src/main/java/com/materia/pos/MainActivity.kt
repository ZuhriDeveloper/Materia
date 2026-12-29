package com.materia.pos

import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.viewModels
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.material3.Surface
import androidx.compose.runtime.getValue
import androidx.compose.ui.Modifier
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.lifecycle.createSavedStateHandle
import androidx.lifecycle.viewmodel.initializer
import androidx.lifecycle.viewmodel.viewModelFactory
import com.materia.pos.login.LoginScreen
import com.materia.pos.login.LoginViewModel
import com.materia.pos.sale.MediaVoiceRecorder
import com.materia.pos.sale.SaleRoute
import com.materia.pos.sale.SaleViewModel
import com.materia.pos.ui.MateriaTheme

class MainActivity : ComponentActivity() {
    private val app get() = application as MateriaApp

    private val loginViewModel: LoginViewModel by viewModels {
        viewModelFactory { initializer { LoginViewModel(app.api, app.sessions::signIn) } }
    }

    // Scoped to the activity, so a cart survives an expired session and signing in again.
    private val saleViewModel: SaleViewModel by viewModels {
        viewModelFactory {
            initializer {
                val app = app
                SaleViewModel(
                    api = app.api,
                    recorder = MediaVoiceRecorder(app),
                    savedState = createSavedStateHandle(),
                    servedBy = { app.sessions.session.value?.displayName.orEmpty() },
                )
            }
        }
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        enableEdgeToEdge()
        super.onCreate(savedInstanceState)
        setContent {
            MateriaTheme {
                Surface(Modifier.fillMaxSize()) {
                    val session by app.sessions.session.collectAsStateWithLifecycle()
                    val current = session
                    if (current == null) {
                        val expired by app.sessions.expired.collectAsStateWithLifecycle()
                        val login by loginViewModel.state.collectAsStateWithLifecycle()
                        LoginScreen(login, expired, loginViewModel::login)
                    } else {
                        SaleRoute(
                            viewModel = saleViewModel,
                            cashierName = current.displayName,
                            onSignOut = {
                                saleViewModel.reset()
                                app.sessions.signOut()
                            },
                        )
                    }
                }
            }
        }
    }
}
