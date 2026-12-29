package com.materia.pos.sale

import androidx.lifecycle.SavedStateHandle
import com.materia.pos.assertAmount
import com.materia.pos.budi
import com.materia.pos.cat
import com.materia.pos.data.ApiResult
import com.materia.pos.data.Customer
import com.materia.pos.data.FinalizeSaleRequest
import com.materia.pos.data.FinalizeSaleResult
import com.materia.pos.data.MateriaApi
import com.materia.pos.data.Product
import com.materia.pos.data.Session
import com.materia.pos.data.StoreLogo
import com.materia.pos.data.StoreProfile
import com.materia.pos.data.TranscribeRequest
import com.materia.pos.data.VoiceCandidate
import com.materia.pos.data.VoiceOrder
import com.materia.pos.data.VoiceOrderItem
import com.materia.pos.dec
import com.materia.pos.semen
import java.time.LocalDateTime
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.test.StandardTestDispatcher
import kotlinx.coroutines.test.advanceUntilIdle
import kotlinx.coroutines.test.resetMain
import kotlinx.coroutines.test.runCurrent
import kotlinx.coroutines.test.runTest
import kotlinx.coroutines.test.setMain
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test

@OptIn(ExperimentalCoroutinesApi::class)
class SaleViewModelTest {
    private val api = FakeApi()
    private val savedState = SavedStateHandle()

    private fun viewModel(handle: SavedStateHandle = savedState) =
        SaleViewModel(api, FakeRecorder, handle, { "Siti" }, { LocalDateTime.of(2026, 1, 2, 3, 4) })

    @Before
    fun setUp() = Dispatchers.setMain(StandardTestDispatcher())

    @After
    fun tearDown() = Dispatchers.resetMain()

    @Test
    fun `typing quickly only searches for the last text`() = runTest {
        val vm = viewModel()
        vm.search("s"); vm.search("se"); vm.search("sem")
        advanceUntilIdle()
        assertEquals(listOf("sem"), api.searches)
        assertEquals(listOf(semen), vm.state.value.search.results)
    }

    @Test
    fun `scanning an exact code adds it to the cart`() = runTest {
        val vm = viewModel()
        vm.submitCode("899102", fromCamera = true)
        advanceUntilIdle()
        assertEquals("v-merah", vm.state.value.cart.lines.single().variantId)
    }

    @Test
    fun `an unknown scan never guesses a product`() = runTest {
        val vm = viewModel()
        vm.submitCode("semen", fromCamera = true)
        advanceUntilIdle()
        assertTrue(vm.state.value.cart.isEmpty)
        assertNotNull(vm.state.value.notice)
    }

    @Test
    fun `a second scan typed during the first lookup is kept`() = runTest {
        val vm = viewModel()
        vm.submitCode("899001", fromCamera = false)
        vm.search("8991")
        advanceUntilIdle()
        assertEquals(1, vm.state.value.cart.lines.size)
        assertEquals("8991", vm.state.value.search.query)
    }

    @Test
    fun `a saved sale shows the receipt and clears the cart`() = runTest {
        val vm = viewModel()
        vm.addProduct(semen)
        vm.finalizeSale()
        advanceUntilIdle()

        val completed = vm.state.value.completed!!
        assertEquals("TRX-1", completed.result.referenceNo)
        assertEquals("Siti", completed.servedBy)
        assertTrue(vm.state.value.cart.isEmpty)
        assertTrue(viewModel().state.value.cart.isEmpty)
    }

    @Test
    fun `tapping finish twice sends one sale`() = runTest {
        val vm = viewModel()
        vm.addProduct(semen)
        vm.finalizeSale()
        vm.finalizeSale()
        advanceUntilIdle()
        assertEquals(1, api.finalized.size)
    }

    @Test
    fun `the cart cannot change while a sale is being sent`() = runTest {
        api.finalizeGate = CompletableDeferred()
        val vm = viewModel()
        vm.addProduct(semen)
        vm.finalizeSale()
        runCurrent()
        vm.updateCart { it.add(cat) }
        assertEquals(1, vm.state.value.cart.lines.size)
        api.finalizeGate!!.complete(Unit)
        advanceUntilIdle()
    }

    @Test
    fun `an unknown outcome blocks another attempt until the cashier has checked`() = runTest {
        api.finalizeResult = ApiResult.Failure("putus", outcomeUnknown = true)
        val vm = viewModel()
        vm.addProduct(semen)
        vm.finalizeSale()
        advanceUntilIdle()
        assertTrue(vm.state.value.isOutcomeUnknown)

        vm.finalizeSale()
        advanceUntilIdle()
        assertEquals(1, api.finalized.size)

        vm.confirmNotRecorded()
        vm.finalizeSale()
        advanceUntilIdle()
        assertEquals(2, api.finalized.size)
    }

    @Test
    fun `a rejected sale keeps the cart and can be corrected`() = runTest {
        api.finalizeResult = ApiResult.Failure("Diskon tidak valid.")
        val vm = viewModel()
        vm.addProduct(semen)
        vm.finalizeSale()
        advanceUntilIdle()
        assertEquals("Diskon tidak valid.", vm.state.value.finalizeError)
        assertFalse(vm.state.value.isOutcomeUnknown)
        assertEquals(1, vm.state.value.cart.lines.size)
    }

    @Test
    fun `the cart is restored after the app was killed`() = runTest {
        viewModel().addProduct(semen)
        val restored = viewModel()
        assertEquals(semen, restored.state.value.cart.lines.single().product)
        assertFalse(restored.state.value.isOutcomeUnknown)
    }

    @Test
    fun `being killed while sending asks the cashier to check`() = runTest {
        api.finalizeGate = CompletableDeferred()
        val vm = viewModel()
        vm.addProduct(semen)
        vm.finalizeSale()
        runCurrent()
        val restored = viewModel(SavedStateHandle(savedState.keys().associateWith { savedState.get<Any>(it) }))
        assertTrue(restored.state.value.isOutcomeUnknown)
        api.finalizeGate!!.complete(Unit)
        advanceUntilIdle()
    }

    @Test
    fun `voice pre-selects confident matches only and learns corrections`() = runTest {
        api.voice = VoiceOrder(
            "semen tiga cat dua",
            listOf(
                VoiceOrderItem("semen", dec("3"), "sak", listOf(VoiceCandidate(semen.id, semen.name, semen.sku)), true),
                VoiceOrderItem("cet", dec("2"), null, listOf(VoiceCandidate(semen.id, semen.name, semen.sku)), false),
            ),
        )
        val vm = viewModel()
        vm.addProduct(semen)
        vm.startRecording()
        vm.stopRecording()
        advanceUntilIdle()
        assertEquals(listOf(semen, null), vm.state.value.voiceReview!!.lines.map { it.product })

        vm.updateVoiceLine(1) { it.copy(product = cat) }
        vm.confirmVoice()
        advanceUntilIdle()

        val lines = vm.state.value.cart.lines
        assertAmount("4", lines.first { it.product == semen }.quantity)
        assertAmount("2", lines.first { it.product == cat }.quantity)
        assertEquals(listOf(cat.id to "cet"), api.learned)
        assertNull(vm.state.value.voiceReview)
    }

    @Test
    fun `receipt escapes text and shows credit details`() = runTest {
        val cart = Cart().add(semen.copy(name = "Pipa <3\" & lem>")).withCustomer(budi).withCredit(true)
        val sale = CompletedSale(
            api.success.copy(isCredit = true, amountPaid = dec("0"), outstandingAmount = dec("65000")),
            cart, "Siti", LocalDateTime.of(2026, 1, 2, 3, 4),
        )
        val receipt = PrintDocument.of(sale, StoreProfile("Toko A & B"), null)
        assertTrue(receipt.html.contains("Pipa &lt;3&quot; &amp; lem&gt;"))
        assertTrue(receipt.html.contains("Toko A &amp; B"))
        assertTrue(receipt.html.contains("Sisa Piutang"))
        assertTrue(receipt.title.startsWith("Bon"))

        val delivery = PrintDocument.of(sale.copy(cart = cart.withDelivery(true)), null, null)
        assertTrue(delivery.html.contains("SURAT JALAN"))
    }

    private object FakeRecorder : VoiceRecorder {
        override fun start(onLimit: () -> Unit) = true
        override fun stop() = TranscribeRequest("AAAA", "audio/mp4")
        override fun cancel() = Unit
    }

    private class FakeApi : MateriaApi {
        val searches = mutableListOf<String>()
        val finalized = mutableListOf<FinalizeSaleRequest>()
        val learned = mutableListOf<Pair<String, String>>()
        val success = FinalizeSaleResult("s1", "TRX-1", dec("65000"), dec("65000"), dec("0"), dec("0"), false)
        var finalizeResult: ApiResult<FinalizeSaleResult> = ApiResult.Success(success)
        var finalizeGate: CompletableDeferred<Unit>? = null
        var voice = VoiceOrder("", emptyList())

        override suspend fun login(email: String, password: String): ApiResult<Session> = error("unused")

        override suspend fun searchProducts(term: String, limit: Int): ApiResult<List<Product>> {
            searches += term
            return ApiResult.Success(
                listOf(semen, cat).filter { product ->
                    listOfNotNull(product.name, product.sku, product.barcode)
                        .plus(product.variants.orEmpty().mapNotNull { it.barcode })
                        .any { it.contains(term, ignoreCase = true) }
                },
            )
        }

        override suspend fun searchCustomers(term: String): ApiResult<List<Customer>> =
            ApiResult.Success(listOf(budi))

        override suspend fun finalizeSale(request: FinalizeSaleRequest): ApiResult<FinalizeSaleResult> {
            finalized += request
            finalizeGate?.await()
            return finalizeResult
        }

        override suspend fun transcribe(request: TranscribeRequest) = ApiResult.Success(voice)
        override suspend fun matchTranscript(transcript: String) = ApiResult.Success(voice)

        override suspend fun learnAlias(productId: String, phrase: String): ApiResult<Unit> {
            learned += productId to phrase
            return ApiResult.Success(Unit)
        }

        override suspend fun storeProfile(): ApiResult<StoreProfile> = ApiResult.Failure("-")
        override suspend fun storeLogo(): ApiResult<StoreLogo> = ApiResult.Failure("-")
    }
}
