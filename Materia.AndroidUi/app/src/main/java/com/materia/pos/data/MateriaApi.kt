package com.materia.pos.data

import java.io.IOException
import java.net.ConnectException
import java.net.NoRouteToHostException
import java.net.UnknownHostException
import java.util.concurrent.TimeUnit
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import kotlinx.serialization.ExperimentalSerializationApi
import kotlinx.serialization.Serializable
import kotlinx.serialization.SerializationException
import kotlinx.serialization.json.Json
import okhttp3.HttpUrl
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.RequestBody.Companion.toRequestBody
import okhttp3.Response
import okhttp3.coroutines.executeAsync

sealed interface ApiResult<out T> {
    data class Success<T>(val value: T) : ApiResult<T>

    /**
     * @param outcomeUnknown the request may have been processed even though no usable answer
     * came back. Repeating a sale after such a failure could record it twice.
     */
    data class Failure(val message: String, val outcomeUnknown: Boolean = false) : ApiResult<Nothing>
}

interface MateriaApi {
    suspend fun login(email: String, password: String): ApiResult<Session>
    suspend fun searchProducts(term: String, limit: Int = 20): ApiResult<List<Product>>
    suspend fun searchCustomers(term: String): ApiResult<List<Customer>>
    suspend fun finalizeSale(request: FinalizeSaleRequest): ApiResult<FinalizeSaleResult>
    suspend fun transcribe(request: TranscribeRequest): ApiResult<VoiceOrder>
    suspend fun matchTranscript(transcript: String): ApiResult<VoiceOrder>
    suspend fun learnAlias(productId: String, phrase: String): ApiResult<Unit>
    suspend fun storeProfile(): ApiResult<StoreProfile>
    suspend fun storeLogo(): ApiResult<StoreLogo>
}

class StoreLogo(val mediaType: String, val bytes: ByteArray)

@OptIn(ExperimentalSerializationApi::class)
val MateriaJson = Json {
    ignoreUnknownKeys = true
    explicitNulls = false
    encodeDefaults = true
}

/**
 * @param token supplies the current access token, or null when signed out.
 * @param onUnauthorized called with the rejected token when the API no longer accepts it.
 */
class HttpMateriaApi(
    private val baseUrl: HttpUrl,
    private val token: () -> String?,
    private val onUnauthorized: (rejectedToken: String) -> Unit,
    client: OkHttpClient = OkHttpClient(),
) : MateriaApi {

    private val client = client.newBuilder()
        // Transcription plus parsing can take a while on the server.
        .readTimeout(60, TimeUnit.SECONDS)
        .build()

    /** OkHttp must never silently resend a sale. Other calls may recover from a dead idle connection. */
    private val saleClient = this.client.newBuilder().retryOnConnectionFailure(false).build()

    override suspend fun login(email: String, password: String) =
        post<LoginRequest, Session>("api/auth/login", LoginRequest(email, password), authorized = false)

    override suspend fun searchProducts(term: String, limit: Int) =
        get<List<Product>>("api/products/search", "term" to term, "limit" to "$limit")

    override suspend fun searchCustomers(term: String) =
        when (
            val page = get<CustomerPage>(
                "api/customers", "isActive" to "true", "pageSize" to "30", "search" to term.trim(),
            )
        ) {
            is ApiResult.Success -> ApiResult.Success(page.value.items)
            is ApiResult.Failure -> page
        }

    override suspend fun finalizeSale(request: FinalizeSaleRequest) =
        send(postRequest("api/sales/finalize", request), saleClient) {
            MateriaJson.decodeFromString<FinalizeSaleResult>(it.body.string())
        }

    override suspend fun transcribe(request: TranscribeRequest) =
        post<TranscribeRequest, VoiceOrder>("api/voice-order/transcribe", request)

    override suspend fun matchTranscript(transcript: String) =
        post<MatchRequest, VoiceOrder>("api/voice-order/match", MatchRequest(transcript))

    override suspend fun learnAlias(productId: String, phrase: String) =
        send(postRequest("api/voice-order/aliases", LearnAliasRequest(productId, phrase))) { }

    override suspend fun storeProfile() = get<StoreProfile>("api/store/profile")

    override suspend fun storeLogo() = send(request("api/store/profile/logo").build()) { response ->
        StoreLogo(response.header("Content-Type") ?: "image/png", response.body.bytes())
    }

    // ── Plumbing ─────────────────────────────────────────────────────────────

    private suspend inline fun <reified T> get(path: String, vararg query: Pair<String, String>) =
        send(request(path, *query).build()) { MateriaJson.decodeFromString<T>(it.body.string()) }

    private suspend inline fun <reified B, reified T> post(path: String, body: B, authorized: Boolean = true) =
        send(postRequest(path, body, authorized)) { MateriaJson.decodeFromString<T>(it.body.string()) }

    private inline fun <reified B> postRequest(path: String, body: B, authorized: Boolean = true) =
        request(path, authorized = authorized)
            .post(MateriaJson.encodeToString(body).toRequestBody(JSON_MEDIA_TYPE))
            .build()

    private fun request(
        path: String,
        vararg query: Pair<String, String>,
        authorized: Boolean = true,
    ): Request.Builder {
        val url = baseUrl.newBuilder().addPathSegments(path)
        query.forEach { (name, value) -> url.addQueryParameter(name, value) }
        val builder = Request.Builder().url(url.build())
        if (authorized) token()?.let { builder.header("Authorization", "Bearer $it") }
        return builder
    }

    private suspend fun <T> send(
        request: Request,
        client: OkHttpClient = this.client,
        read: (Response) -> T,
    ): ApiResult<T> = try {
        client.newCall(request).executeAsync().use { response ->
            withContext(Dispatchers.IO) {
                if (response.isSuccessful) ApiResult.Success(read(response)) else failure(request, response)
            }
        }
    } catch (e: IOException) {
        val neverSent = e is ConnectException || e is UnknownHostException || e is NoRouteToHostException
        ApiResult.Failure(CONNECTION_ERROR, outcomeUnknown = !neverSent)
    } catch (_: SerializationException) {
        ApiResult.Failure("Jawaban server tidak dikenali.", outcomeUnknown = true)
    }

    private fun failure(request: Request, response: Response): ApiResult.Failure {
        val sentToken = request.header("Authorization")?.removePrefix("Bearer ")
        if (response.code == 401 && sentToken != null) {
            onUnauthorized(sentToken)
            return ApiResult.Failure("Sesi berakhir. Silakan masuk kembali.")
        }
        val message = runCatching {
            MateriaJson.decodeFromString<ErrorBody>(response.body.string()).firstMessage()
        }.getOrNull()
        return ApiResult.Failure(
            message ?: defaultMessage(response.code),
            outcomeUnknown = response.code >= 500,
        )
    }

    private fun defaultMessage(code: Int) = when (code) {
        403 -> "Akun ini tidak punya akses ke fitur tersebut."
        429 -> "Terlalu banyak percobaan. Tunggu sebentar lalu coba lagi."
        else -> "Terjadi kesalahan di server ($code)."
    }

    /** The API reports errors under one of three names, depending on the controller. */
    @Serializable
    private data class ErrorBody(
        val message: String? = null,
        val error: String? = null,
        val errors: List<String> = emptyList(),
    ) {
        fun firstMessage() = message ?: error ?: errors.firstOrNull()
    }

    private companion object {
        val JSON_MEDIA_TYPE = "application/json; charset=utf-8".toMediaType()
        const val CONNECTION_ERROR = "Tidak bisa menghubungi server. Periksa koneksi."
    }
}
