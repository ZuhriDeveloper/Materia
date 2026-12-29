package com.materia.pos.data

import android.content.Context
import androidx.core.content.edit
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow

/** Keeps the signed-in session in app-private storage so the cashier stays signed in. */
class SessionStore(context: Context) {
    private val preferences = context.getSharedPreferences("session", Context.MODE_PRIVATE)

    private val _session = MutableStateFlow(load())
    val session: StateFlow<Session?> = _session.asStateFlow()

    /** True when the last session ended because the API rejected it, not by signing out. */
    private val _expired = MutableStateFlow(false)
    val expired: StateFlow<Boolean> = _expired.asStateFlow()

    fun signIn(session: Session) {
        preferences.edit { putString(KEY, MateriaJson.encodeToString(session)) }
        _expired.value = false
        _session.value = session
    }

    fun signOut() {
        clear()
        _expired.value = false
    }

    /** Ignores a late rejection of an older token after a new sign-in. */
    fun expire(rejectedToken: String) {
        if (_session.value?.token != rejectedToken) return
        _expired.value = true
        clear()
    }

    private fun clear() {
        preferences.edit { remove(KEY) }
        _session.value = null
    }

    private fun load(): Session? = preferences.getString(KEY, null)?.let {
        runCatching { MateriaJson.decodeFromString<Session>(it) }.getOrNull()
    }

    private companion object {
        const val KEY = "session"
    }
}
