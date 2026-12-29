package com.materia.pos.data

import java.math.BigDecimal
import kotlinx.serialization.KSerializer
import kotlinx.serialization.Serializable
import kotlinx.serialization.descriptors.PrimitiveKind
import kotlinx.serialization.descriptors.PrimitiveSerialDescriptor
import kotlinx.serialization.encoding.Decoder
import kotlinx.serialization.encoding.Encoder
import kotlinx.serialization.json.JsonDecoder
import kotlinx.serialization.json.JsonEncoder
import kotlinx.serialization.json.JsonUnquotedLiteral
import kotlinx.serialization.json.jsonPrimitive

/** Reads and writes .NET `decimal` values as plain JSON numbers, without going through Double. */
object DecimalSerializer : KSerializer<BigDecimal> {
    override val descriptor = PrimitiveSerialDescriptor("Decimal", PrimitiveKind.STRING)

    override fun deserialize(decoder: Decoder): BigDecimal =
        BigDecimal((decoder as JsonDecoder).decodeJsonElement().jsonPrimitive.content)

    @OptIn(kotlinx.serialization.ExperimentalSerializationApi::class)
    override fun serialize(encoder: Encoder, value: BigDecimal) =
        (encoder as JsonEncoder).encodeJsonElement(JsonUnquotedLiteral(value.toPlainString()))
}

typealias Decimal = @Serializable(with = DecimalSerializer::class) BigDecimal

// ── Auth ─────────────────────────────────────────────────────────────────────

@Serializable
data class LoginRequest(val email: String, val password: String)

@Serializable
data class Session(
    val token: String,
    val email: String,
    val fullName: String? = null,
    val roles: List<String> = emptyList(),
) {
    val displayName: String get() = fullName?.takeIf { it.isNotBlank() } ?: email

    /** Mirrors the API's `[Authorize(Roles = "Admin,Cashier")]` on the sales endpoints. */
    val canSell: Boolean get() = roles.any { it == "Admin" || it == "Cashier" }
}

// ── Products ─────────────────────────────────────────────────────────────────

@Serializable
data class Product(
    val id: String,
    val name: String,
    val sku: String,
    val baseUnit: String,
    val salePrice: Decimal,
    val barcode: String? = null,
    val units: List<UnitPrice> = emptyList(),
    val variants: List<Variant>? = null,
)

@Serializable
data class UnitPrice(val unitName: String, val salePrice: Decimal)

@Serializable
data class Variant(
    val variantId: String,
    val colorName: String,
    val barcode: String? = null,
    val effectivePrice: Decimal,
)

// ── Customers ────────────────────────────────────────────────────────────────

@Serializable
data class Customer(
    val id: String,
    val name: String,
    val phone: String = "",
    val outstandingDebt: Decimal = BigDecimal.ZERO,
    val addresses: List<CustomerAddress> = emptyList(),
) {
    val defaultAddress: String?
        get() = (addresses.firstOrNull { it.isDefault } ?: addresses.firstOrNull())
            ?.let { listOf(it.street, it.city, it.province) }
            ?.filter { it.isNotBlank() }
            ?.joinToString(", ")
            ?.ifBlank { null }
}

@Serializable
data class CustomerAddress(
    val street: String = "",
    val city: String = "",
    val province: String = "",
    val isDefault: Boolean = false,
)

@Serializable
data class CustomerPage(val items: List<Customer>)

// ── Sales ────────────────────────────────────────────────────────────────────

/** [code] is the ordinal of `Materia.Domain.Sales.PaymentMethod`, which is how the API reads it. */
enum class PaymentMethod(val code: Int, val label: String) {
    Cash(0, "Tunai"),
    BankTransfer(1, "Transfer Bank"),
    Qris(2, "QRIS"),
    Debit(3, "Kartu Debit"),
}

@Serializable
data class FinalizeSaleRequest(
    val customerId: String?,
    val customerName: String?,
    val items: List<FinalizeSaleItem>,
    val isDeliveryRequired: Boolean,
    val discount: Decimal,
    val taxEnabled: Boolean,
    /** Null means "paid in full"; the server then uses its own grand total. */
    val amountPaid: Decimal?,
    val paymentMethod: Int,
)

@Serializable
data class FinalizeSaleItem(
    val productId: String,
    val productName: String,
    val unitName: String,
    val quantity: Decimal,
    val unitPrice: Decimal,
    val variantId: String?,
    val colorName: String?,
)

@Serializable
data class FinalizeSaleResult(
    val saleId: String,
    val referenceNo: String,
    val grandTotal: Decimal,
    val amountPaid: Decimal,
    val change: Decimal,
    val outstandingAmount: Decimal,
    val isCredit: Boolean,
)

// ── Voice order ──────────────────────────────────────────────────────────────

@Serializable
data class TranscribeRequest(val audioBase64: String, val mediaType: String)

@Serializable
data class MatchRequest(val transcript: String)

@Serializable
data class LearnAliasRequest(val productId: String, val phrase: String)

@Serializable
data class VoiceOrder(val transcript: String, val items: List<VoiceOrderItem>)

@Serializable
data class VoiceOrderItem(
    val spokenName: String,
    val quantity: Decimal,
    val unit: String? = null,
    val candidates: List<VoiceCandidate> = emptyList(),
    val isConfident: Boolean = false,
)

@Serializable
data class VoiceCandidate(val productId: String, val name: String, val sku: String)

// ── Store ────────────────────────────────────────────────────────────────────

@Serializable
data class StoreProfile(
    val name: String,
    val address: String? = null,
    val phone: String? = null,
    val hasLogo: Boolean = false,
)
