package com.materia.pos.data

import com.materia.pos.assertAmount
import com.materia.pos.dec
import com.materia.pos.sale.Cart
import com.materia.pos.semen
import kotlinx.coroutines.runBlocking
import mockwebserver3.MockResponse
import mockwebserver3.MockWebServer
import mockwebserver3.SocketEffect
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test

class HttpMateriaApiTest {
    private val server = MockWebServer()
    private val rejectedTokens = mutableListOf<String>()
    private lateinit var api: HttpMateriaApi

    @Before
    fun setUp() {
        server.start()
        api = HttpMateriaApi(server.url("/"), { "token-1" }, { rejectedTokens += it })
    }

    @After
    fun tearDown() = server.close()

    private fun respond(code: Int, body: String = "") =
        server.enqueue(MockResponse(code = code, body = body))

    @Test
    fun `finalize sends numbers and enum ordinals the way the API expects`() = runBlocking {
        respond(
            201,
            """{"saleId":"s1","referenceNo":"TRX-1","grandTotal":65000.00,"amountPaid":65000.00,
               "change":0,"outstandingAmount":0,"isCredit":false}""",
        )

        val result = api.finalizeSale(Cart().add(semen, quantity = dec("2.5")).toRequest())

        val request = server.takeRequest()
        assertEquals("POST /api/sales/finalize HTTP/1.1", request.requestLine)
        assertEquals("Bearer token-1", request.headers["Authorization"])
        assertEquals(
            """{"items":[{"productId":"p-semen","productName":"Semen 50kg","unitName":"sak",""" +
                """"quantity":2.5,"unitPrice":65000}],"isDeliveryRequired":false,"discount":0,""" +
                """"taxEnabled":false,"paymentMethod":0}""",
            request.body?.utf8(),
        )
        assertAmount("65000", (result as ApiResult.Success).value.grandTotal)
    }

    @Test
    fun `search encodes the term and reads products`() = runBlocking {
        respond(
            200,
            """[{"id":"p1","name":"Pipa","sku":"P-1","baseUnit":"btg","salePrice":12500.50,"barcode":null,
               "units":[{"unitName":"btg","salePrice":12500.50}],"variants":[],"extra":1}]""",
        )

        val result = api.searchProducts("pipa 1/2 & lem") as ApiResult.Success

        assertEquals("pipa 1/2 & lem", server.takeRequest().url.queryParameter("term"))
        assertAmount("12500.50", result.value.single().salePrice)
    }

    @Test
    fun `validation errors show the server's message and are certain`() = runBlocking {
        respond(400, """{"errors":["Diskon tidak boleh negatif."]}""")
        val failure = api.finalizeSale(Cart().toRequest()) as ApiResult.Failure
        assertEquals("Diskon tidak boleh negatif.", failure.message)
        assertFalse(failure.outcomeUnknown)
    }

    @Test
    fun `voice errors use the error field`() = runBlocking {
        respond(400, """{"error":"Rekaman suara kosong."}""")
        assertEquals("Rekaman suara kosong.", (api.matchTranscript("x") as ApiResult.Failure).message)
    }

    @Test
    fun `a server error leaves the outcome unknown`() = runBlocking {
        respond(500)
        assertTrue((api.finalizeSale(Cart().toRequest()) as ApiResult.Failure).outcomeUnknown)
    }

    @Test
    fun `a connection dropped after sending leaves the outcome unknown and is not retried`() = runBlocking {
        server.enqueue(MockResponse.Builder().onResponseStart(SocketEffect.CloseSocket()).build())
        assertTrue((api.finalizeSale(Cart().toRequest()) as ApiResult.Failure).outcomeUnknown)
        assertEquals(1, server.requestCount)
    }

    /** The server closes idle connections, so the next search can land on a dead one. */
    @Test
    fun `a search survives an idle connection closed by the server`() = runBlocking {
        respond(200, "[]")
        server.enqueue(MockResponse.Builder().onResponseStart(SocketEffect.CloseSocket()).build())
        respond(200, "[]")

        assertTrue(api.searchProducts("a") is ApiResult.Success)
        assertTrue(api.searchProducts("b") is ApiResult.Success)
    }

    @Test
    fun `an unreachable server is a certain failure`() = runBlocking {
        server.close()
        assertFalse((api.finalizeSale(Cart().toRequest()) as ApiResult.Failure).outcomeUnknown)
    }

    @Test
    fun `a rejected token ends the session`() = runBlocking {
        respond(401)
        api.searchProducts("x")
        assertEquals(listOf("token-1"), rejectedTokens)
    }

    @Test
    fun `a wrong password shows the server's message without ending a session`() = runBlocking {
        respond(401, """{"message":"Email atau kata sandi salah."}""")
        val failure = api.login("a@b.c", "x") as ApiResult.Failure
        assertEquals("Email atau kata sandi salah.", failure.message)
        assertNull(server.takeRequest().headers["Authorization"])
        assertTrue(rejectedTokens.isEmpty())
    }

    @Test
    fun `an empty success body is fine for learning an alias`() = runBlocking {
        respond(204)
        assertTrue(api.learnAlias("p1", "semen") is ApiResult.Success)
    }
}
