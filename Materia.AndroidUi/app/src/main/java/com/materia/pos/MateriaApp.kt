package com.materia.pos

import android.app.Application
import com.materia.pos.data.HttpMateriaApi
import com.materia.pos.data.MateriaApi
import com.materia.pos.data.SessionStore
import okhttp3.HttpUrl.Companion.toHttpUrl

class MateriaApp : Application() {
    val sessions by lazy { SessionStore(this) }

    val api: MateriaApi by lazy {
        HttpMateriaApi(
            baseUrl = BuildConfig.API_BASE_URL.toHttpUrl(),
            token = { sessions.session.value?.token },
            onUnauthorized = sessions::expire,
        )
    }
}
