package com.materia.pos.sale

import com.materia.pos.data.Customer
import com.materia.pos.data.Decimal
import com.materia.pos.data.FinalizeSaleItem
import com.materia.pos.data.FinalizeSaleRequest
import com.materia.pos.data.PaymentMethod
import com.materia.pos.data.Product
import com.materia.pos.data.UnitPrice
import com.materia.pos.data.Variant
import java.math.BigDecimal
import java.math.RoundingMode
import kotlinx.serialization.Serializable

/** Units the product can be sold in. The first one is always the base unit. */
val Product.sellableUnits: List<UnitPrice>
    get() = units.ifEmpty { listOf(UnitPrice(baseUnit, salePrice)) }

/** A color variant's price applies to the base unit only; other units keep their own price. */
fun Product.priceFor(unitName: String, variant: Variant?): BigDecimal {
    val base = sellableUnits.first()
    if (unitName == base.unitName && variant != null) return variant.effectivePrice
    return sellableUnits.firstOrNull { it.unitName == unitName }?.salePrice ?: base.salePrice
}

@Serializable
data class CartLine(
    val id: Long,
    val product: Product,
    val variantId: String?,
    val unitName: String,
    val quantity: Decimal,
    val unitPrice: Decimal,
) {
    val variant: Variant? get() = product.variants?.firstOrNull { it.variantId == variantId }

    /** Rounded per line exactly like `Money` on the server (2 decimals, half to even). */
    val total: BigDecimal get() = (quantity * unitPrice).setScale(2, RoundingMode.HALF_EVEN)

    fun withUnit(unitName: String) =
        copy(unitName = unitName, unitPrice = product.priceFor(unitName, variant))

    fun withVariant(variant: Variant) =
        copy(variantId = variant.variantId, unitPrice = product.priceFor(unitName, variant))
}

/**
 * The sale being built. Totals mirror `Materia.Domain.Sales.Sale`, so what the cashier sees
 * is what the server records.
 */
@Serializable
data class Cart(
    val lines: List<CartLine> = emptyList(),
    val customer: Customer? = null,
    val isDeliveryRequired: Boolean = false,
    val discount: Decimal = BigDecimal.ZERO,
    val taxEnabled: Boolean = false,
    val paymentMethod: PaymentMethod = PaymentMethod.Cash,
    val isCredit: Boolean = false,
    val downPayment: Decimal = BigDecimal.ZERO,
    /** Cash handed over, or null when the exact amount was paid. */
    val cashTendered: Decimal? = null,
) {
    val isEmpty: Boolean get() = lines.isEmpty()

    val subtotal: BigDecimal get() = lines.fold(BigDecimal.ZERO) { sum, line -> sum + line.total }

    val appliedDiscount: BigDecimal get() = discount.coerceIn(BigDecimal.ZERO, subtotal)

    val tax: BigDecimal
        get() = if (taxEnabled) {
            ((subtotal - appliedDiscount) * TAX_RATE).setScale(0, RoundingMode.HALF_UP)
        } else {
            BigDecimal.ZERO
        }

    val grandTotal: BigDecimal get() = subtotal - appliedDiscount + tax

    private val tendered: BigDecimal?
        get() = cashTendered?.takeIf {
            !isCredit && paymentMethod == PaymentMethod.Cash && it.signum() > 0
        }

    val appliedDownPayment: BigDecimal get() = downPayment.coerceIn(BigDecimal.ZERO, grandTotal)

    val outstanding: BigDecimal
        get() = if (isCredit) grandTotal - appliedDownPayment else BigDecimal.ZERO

    val isCashInsufficient: Boolean get() = tendered?.let { it < grandTotal } ?: false

    val change: BigDecimal
        get() = tendered?.let { (it - grandTotal).max(BigDecimal.ZERO) } ?: BigDecimal.ZERO

    val canFinalize: Boolean get() = !isEmpty && !isCashInsufficient

    // ── Lines ────────────────────────────────────────────────────────────────

    /** Adds [quantity] in the base unit, topping up a matching line when there is one. */
    fun add(
        product: Product,
        variant: Variant? = null,
        quantity: BigDecimal = BigDecimal.ONE,
    ): Cart {
        // A product with color variants is always sold as a specific color.
        val color = variant ?: product.variants?.firstOrNull()
        val unitName = product.sellableUnits.first().unitName
        val existing = lines.firstOrNull {
            it.product.id == product.id && it.variantId == color?.variantId && it.unitName == unitName
        }
        if (existing != null) return update(existing.copy(quantity = existing.quantity + quantity))

        return copy(
            lines = lines + CartLine(
                id = (lines.maxOfOrNull { it.id } ?: 0) + 1,
                product = product,
                variantId = color?.variantId,
                unitName = unitName,
                quantity = quantity,
                unitPrice = product.priceFor(unitName, color),
            ),
        )
    }

    /** Replaces the line with the same id; a quantity of zero or less removes it. */
    fun update(line: CartLine): Cart =
        if (line.quantity.signum() <= 0) {
            remove(line.id)
        } else {
            copy(lines = lines.map { if (it.id == line.id) line else it })
        }

    fun remove(lineId: Long): Cart = copy(lines = lines.filterNot { it.id == lineId })

    // ── Header ───────────────────────────────────────────────────────────────

    /** Delivery and credit are only for registered customers, so walk-in drops both. */
    fun withCustomer(customer: Customer?): Cart =
        if (customer == null) {
            copy(
                customer = null,
                isDeliveryRequired = false,
                isCredit = false,
                downPayment = BigDecimal.ZERO,
            )
        } else {
            copy(customer = customer)
        }

    fun withDelivery(required: Boolean): Cart = copy(isDeliveryRequired = required && customer != null)

    fun withCredit(credit: Boolean): Cart = copy(
        isCredit = credit && customer != null,
        downPayment = if (credit) downPayment else BigDecimal.ZERO,
    )

    fun toRequest() = FinalizeSaleRequest(
        customerId = customer?.id,
        customerName = customer?.name,
        items = lines.map {
            FinalizeSaleItem(
                productId = it.product.id,
                productName = it.product.name,
                unitName = it.unitName,
                quantity = it.quantity,
                unitPrice = it.unitPrice,
                variantId = it.variantId,
                colorName = it.variant?.colorName,
            )
        },
        isDeliveryRequired = isDeliveryRequired,
        discount = appliedDiscount,
        taxEnabled = taxEnabled,
        amountPaid = if (isCredit) appliedDownPayment else tendered,
        paymentMethod = paymentMethod.code,
    )

    companion object {
        /** Mirrors `Sale.TaxRate` (PPN). */
        val TAX_RATE = BigDecimal("0.11")
    }
}

/** What a scanned or typed code refers to. */
data class CodeMatch(val product: Product, val variant: Variant?)

/** A color's own barcode wins over the product's barcode or SKU. Null when nothing is exact. */
fun matchCode(code: String, products: List<Product>): CodeMatch? {
    for (product in products) {
        val variant = product.variants?.firstOrNull { it.barcode.equals(code, ignoreCase = true) }
        if (variant != null) return CodeMatch(product, variant)
    }
    return products
        .firstOrNull { it.sku.equals(code, ignoreCase = true) || it.barcode.equals(code, ignoreCase = true) }
        ?.let { CodeMatch(it, null) }
}
