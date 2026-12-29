package com.materia.pos.sale

import androidx.lifecycle.SavedStateHandle
import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.materia.pos.data.ApiResult
import com.materia.pos.data.Customer
import com.materia.pos.data.FinalizeSaleResult
import com.materia.pos.data.MateriaApi
import com.materia.pos.data.MateriaJson
import com.materia.pos.data.Product
import com.materia.pos.data.StoreProfile
import com.materia.pos.data.Variant
import com.materia.pos.data.VoiceCandidate
import com.materia.pos.data.VoiceOrder
import java.math.BigDecimal
import java.time.LocalDateTime
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch

enum class SaleStep { Cart, Payment }

data class ProductSearch(
    val query: String = "",
    val results: List<Product> = emptyList(),
    val isLoading: Boolean = false,
    val error: String? = null,
)

data class CustomerSearch(
    val query: String = "",
    val results: List<Customer> = emptyList(),
    val isLoading: Boolean = false,
    val error: String? = null,
)

/** One spoken order line awaiting the cashier's confirmation. */
data class VoiceLine(
    val id: Int,
    val spokenName: String,
    val unit: String?,
    val quantity: BigDecimal,
    val candidates: List<VoiceCandidate>,
    val isConfident: Boolean,
    val product: Product?,
) {
    /** Picking something other than the matcher's best guess is worth teaching it. */
    val wasCorrected: Boolean
        get() = product != null && product.id != candidates.firstOrNull()?.productId
}

data class VoiceReview(val transcript: String, val lines: List<VoiceLine>) {
    val readyLines: List<VoiceLine> get() = lines.filter { it.product != null }
}

/** Everything the success screen and the printed receipt need, frozen when the sale is saved. */
data class CompletedSale(
    val result: FinalizeSaleResult,
    val cart: Cart,
    val servedBy: String,
    val issuedAt: LocalDateTime,
)

data class SaleUiState(
    val step: SaleStep = SaleStep.Cart,
    val cart: Cart = Cart(),
    val search: ProductSearch = ProductSearch(),
    val customers: CustomerSearch = CustomerSearch(),
    val notice: String? = null,
    val isRecording: Boolean = false,
    val isVoiceBusy: Boolean = false,
    val voiceReview: VoiceReview? = null,
    val isFinalizing: Boolean = false,
    val finalizeError: String? = null,
    /** The sale was sent but its outcome is unknown; the cashier has to decide what happened. */
    val isOutcomeUnknown: Boolean = false,
    val completed: CompletedSale? = null,
)

class SaleViewModel(
    private val api: MateriaApi,
    private val recorder: VoiceRecorder,
    private val savedState: SavedStateHandle,
    private val servedBy: () -> String,
    private val now: () -> LocalDateTime = LocalDateTime::now,
) : ViewModel() {

    private val _state = MutableStateFlow(restoreState())
    val state: StateFlow<SaleUiState> = _state.asStateFlow()

    private var searchJob: Job? = null
    private var customerJob: Job? = null

    // ── Cart ─────────────────────────────────────────────────────────────────

    fun updateCart(change: (Cart) -> Cart) {
        // The cart in flight must stay exactly what was sent.
        if (_state.value.isFinalizing) return
        _state.update { it.copy(cart = change(it.cart), finalizeError = null) }
        savedState[CART_KEY] = MateriaJson.encodeToString(_state.value.cart)
    }

    /** Also used on sign-out, so the next cashier never inherits a half-finished sale. */
    fun reset() {
        searchJob?.cancel()
        customerJob?.cancel()
        recorder.cancel()
        clearSaved()
        _state.value = SaleUiState()
    }

    fun openPayment() = _state.update { if (it.cart.isEmpty) it else it.copy(step = SaleStep.Payment) }

    fun closePayment() = _state.update {
        if (it.isFinalizing) it else it.copy(step = SaleStep.Cart, finalizeError = null)
    }

    fun dismissNotice() = _state.update { it.copy(notice = null) }

    fun showNotice(message: String) = _state.update { it.copy(notice = message) }

    // ── Product search ───────────────────────────────────────────────────────

    fun search(query: String) {
        searchJob?.cancel()
        if (query.isBlank()) {
            _state.update { it.copy(search = ProductSearch(query)) }
            return
        }
        _state.update { it.copy(search = it.search.copy(query = query, isLoading = true, error = null)) }
        searchJob = viewModelScope.launch {
            delay(DEBOUNCE_MS)
            val result = api.searchProducts(query.trim())
            _state.update {
                it.copy(
                    search = when (result) {
                        is ApiResult.Success -> ProductSearch(query, result.value)
                        is ApiResult.Failure -> ProductSearch(query, error = result.message)
                    },
                )
            }
        }
    }

    fun addProduct(product: Product, variant: Variant? = null) {
        searchJob?.cancel()
        updateCart { it.add(product, variant) }
        _state.update { it.copy(search = ProductSearch(), notice = null) }
    }

    /** Handles a camera scan, and Enter in the search field (which is what USB/Bluetooth scanners send). */
    fun submitCode(rawCode: String, fromCamera: Boolean) {
        val code = rawCode.trim()
        if (code.isEmpty()) return
        searchJob?.cancel()
        // Hardware scanners type the next code right away: free the field now, and leave
        // whatever has been typed since alone once the lookup returns.
        _state.update { it.copy(search = ProductSearch(isLoading = true), notice = null) }
        viewModelScope.launch {
            val result = api.searchProducts(code)
            val products = (result as? ApiResult.Success)?.value.orEmpty()
            val match = matchCode(code, products)
            if (match != null) updateCart { it.add(match.product, match.variant) }
            _state.update {
                val untouched = it.search.query.isEmpty()
                it.copy(
                    search = when {
                        !untouched -> it.search
                        match == null && !fromCamera && products.isNotEmpty() -> ProductSearch(code, products)
                        else -> ProductSearch()
                    },
                    notice = when {
                        result is ApiResult.Failure -> result.message
                        match == null && (fromCamera || products.isEmpty()) ->
                            "Produk \"$code\" tidak ditemukan."

                        else -> it.notice
                    },
                )
            }
        }
    }

    // ── Customers ────────────────────────────────────────────────────────────

    fun searchCustomers(query: String) {
        customerJob?.cancel()
        _state.update { it.copy(customers = it.customers.copy(query = query, isLoading = true, error = null)) }
        customerJob = viewModelScope.launch {
            if (query.isNotEmpty()) delay(DEBOUNCE_MS)
            val result = api.searchCustomers(query)
            _state.update {
                it.copy(
                    customers = when (result) {
                        is ApiResult.Success -> CustomerSearch(query, result.value)
                        is ApiResult.Failure -> CustomerSearch(query, error = result.message)
                    },
                )
            }
        }
    }

    // ── Voice order ──────────────────────────────────────────────────────────

    fun startRecording() {
        val started = recorder.start(onLimit = ::stopRecording)
        _state.update {
            it.copy(isRecording = started, notice = if (started) null else "Mikrofon tidak bisa dipakai.")
        }
    }

    fun stopRecording() {
        if (!_state.value.isRecording) return
        val audio = recorder.stop()
        _state.update { it.copy(isRecording = false) }
        if (audio == null) {
            showNotice("Tidak ada suara yang terekam.")
            return
        }
        runVoice { api.transcribe(audio) }
    }

    fun cancelRecording() {
        recorder.cancel()
        _state.update { it.copy(isRecording = false) }
    }

    fun rematch(transcript: String) {
        if (transcript.isNotBlank()) runVoice { api.matchTranscript(transcript.trim()) }
    }

    private fun runVoice(call: suspend () -> ApiResult<VoiceOrder>) {
        _state.update { it.copy(isVoiceBusy = true, notice = null) }
        viewModelScope.launch {
            when (val result = call()) {
                is ApiResult.Failure -> _state.update { it.copy(isVoiceBusy = false, notice = result.message) }
                is ApiResult.Success -> {
                    val review = toReview(result.value)
                    _state.update { it.copy(isVoiceBusy = false, voiceReview = review) }
                }
            }
        }
    }

    private suspend fun toReview(order: VoiceOrder) = VoiceReview(
        transcript = order.transcript,
        lines = order.items.mapIndexed { index, item ->
            VoiceLine(
                id = index,
                spokenName = item.spokenName,
                unit = item.unit,
                quantity = item.quantity.takeIf { it.signum() > 0 } ?: BigDecimal.ONE,
                candidates = item.candidates,
                isConfident = item.isConfident,
                // A weak guess is worse than a blank: a blank is obviously unfinished.
                product = item.candidates.firstOrNull()?.takeIf { item.isConfident }?.let { resolve(it) },
            )
        },
    )

    /** Candidates carry no units or colors, so the full product is looked up by its unique SKU. */
    private suspend fun resolve(candidate: VoiceCandidate): Product? =
        (api.searchProducts(candidate.sku, limit = 5) as? ApiResult.Success)
            ?.value?.firstOrNull { it.id == candidate.productId }

    fun pickCandidate(lineId: Int, candidate: VoiceCandidate) {
        viewModelScope.launch {
            val product = resolve(candidate)
            if (product == null) {
                showNotice("Produk \"${candidate.name}\" gagal dimuat.")
            } else {
                updateVoiceLine(lineId) { it.copy(product = product) }
            }
        }
    }

    fun updateVoiceLine(lineId: Int, change: (VoiceLine) -> VoiceLine) = updateReview { review ->
        review.copy(lines = review.lines.map { if (it.id == lineId) change(it) else it })
    }

    fun removeVoiceLine(lineId: Int) = updateReview { review ->
        review.copy(lines = review.lines.filterNot { it.id == lineId })
    }

    private fun updateReview(change: (VoiceReview) -> VoiceReview) =
        _state.update { it.copy(voiceReview = it.voiceReview?.let(change)) }

    fun confirmVoice() {
        val lines = _state.value.voiceReview?.readyLines ?: return
        updateCart { cart -> lines.fold(cart) { acc, line -> acc.add(line.product!!, quantity = line.quantity) } }
        dismissVoice()
        // Best effort: failing to learn must never get in the way of the sale.
        viewModelScope.launch {
            lines.filter { it.wasCorrected }.forEach { api.learnAlias(it.product!!.id, it.spokenName) }
        }
    }

    fun dismissVoice() = _state.update { it.copy(voiceReview = null) }

    // ── Finalize ─────────────────────────────────────────────────────────────

    fun finalizeSale() {
        val current = _state.value
        if (!current.cart.canFinalize || current.isFinalizing || current.isOutcomeUnknown) return
        val cart = current.cart
        savedState[SENDING_KEY] = true
        _state.update { it.copy(isFinalizing = true, finalizeError = null) }
        viewModelScope.launch {
            when (val result = api.finalizeSale(cart.toRequest())) {
                is ApiResult.Success -> {
                    clearSaved()
                    _state.value = SaleUiState(
                        completed = CompletedSale(result.value, cart, servedBy(), now()),
                    )
                }

                is ApiResult.Failure -> {
                    savedState[SENDING_KEY] = result.outcomeUnknown
                    _state.update {
                        it.copy(
                            isFinalizing = false,
                            finalizeError = result.message,
                            isOutcomeUnknown = result.outcomeUnknown,
                        )
                    }
                }
            }
        }
    }

    /** The cashier checked, and the sale was not recorded. The cart is kept for another attempt. */
    fun confirmNotRecorded() {
        savedState[SENDING_KEY] = false
        _state.update { it.copy(isOutcomeUnknown = false) }
    }

    // ── Printing ─────────────────────────────────────────────────────────────

    /** Builds the document even when the store details cannot be loaded, just without them. */
    suspend fun printDocument(sale: CompletedSale): PrintDocument {
        val store: StoreProfile? = (api.storeProfile() as? ApiResult.Success)?.value
        val logo = if (store?.hasLogo == true) (api.storeLogo() as? ApiResult.Success)?.value else null
        return PrintDocument.of(sale, store, logo)
    }

    override fun onCleared() = recorder.cancel()

    private fun clearSaved() {
        savedState.remove<String>(CART_KEY)
        savedState.remove<Boolean>(SENDING_KEY)
    }

    /**
     * Android may kill the app in the background. If that happened while a sale was being
     * sent, its outcome is unknown and the cashier must check before trying again.
     */
    private fun restoreState(): SaleUiState {
        val cart = savedState.get<String>(CART_KEY)
            ?.let { runCatching { MateriaJson.decodeFromString<Cart>(it) }.getOrNull() }
            ?: return SaleUiState()
        val wasSending = savedState.get<Boolean>(SENDING_KEY) == true && !cart.isEmpty
        return SaleUiState(
            step = if (wasSending) SaleStep.Payment else SaleStep.Cart,
            cart = cart,
            isOutcomeUnknown = wasSending,
        )
    }

    private companion object {
        const val CART_KEY = "cart"
        const val SENDING_KEY = "sending"
        const val DEBOUNCE_MS = 180L
    }
}
