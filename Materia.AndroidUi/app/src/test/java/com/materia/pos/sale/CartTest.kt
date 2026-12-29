package com.materia.pos.sale

import com.materia.pos.assertAmount
import com.materia.pos.budi
import com.materia.pos.cat
import com.materia.pos.data.MateriaJson
import com.materia.pos.data.PaymentMethod
import com.materia.pos.dec
import com.materia.pos.merah
import com.materia.pos.putih
import com.materia.pos.semen
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class CartTest {
    private val cart = Cart()

    @Test
    fun `adding the same product twice tops up one line`() {
        val result = cart.add(semen).add(semen)

        assertEquals(1, result.lines.size)
        assertAmount("2", result.lines.single().quantity)
        assertAmount("130000", result.grandTotal)
    }

    @Test
    fun `different colors stay on separate lines`() {
        val result = cart.add(cat, merah).add(cat, putih)

        assertEquals(listOf("v-merah", "v-putih"), result.lines.map { it.variantId })
        assertAmount("170000", result.subtotal)
    }

    @Test
    fun `a product with colors defaults to the first color`() {
        assertEquals("v-putih", cart.add(cat).lines.single().variantId)
    }

    @Test
    fun `changing unit uses that unit's price`() {
        val line = cart.add(semen).lines.single().withUnit("kg")
        assertAmount("1400", line.unitPrice)
    }

    @Test
    fun `changing color keeps the price of a non-base unit`() {
        val line = cart.add(cat, putih).lines.single().withUnit("dus").withVariant(merah)
        assertAmount("450000", line.unitPrice)
    }

    @Test
    fun `returning to the base unit restores the color's price`() {
        val line = cart.add(cat, merah).lines.single().withUnit("dus").withUnit("kaleng")
        assertAmount("90000", line.unitPrice)
    }

    @Test
    fun `a zero quantity removes the line`() {
        val added = cart.add(semen)
        assertTrue(added.update(added.lines.single().copy(quantity = dec("0"))).isEmpty)
    }

    @Test
    fun `line ids stay unique after a removal`() {
        val two = cart.add(semen).add(cat)
        val result = two.remove(two.lines.first().id).add(semen)
        assertEquals(2, result.lines.map { it.id }.distinct().size)
    }

    @Test
    fun `tax is charged after discount and rounded half up`() {
        // (65.050 - 0) x 11% = 7.155,5 -> 7.156
        val line = cart.add(semen).lines.single().copy(unitPrice = dec("65050"))
        assertAmount("72206", Cart(lines = listOf(line), taxEnabled = true).grandTotal)

        val discounted = cart.add(semen).copy(discount = dec("5000"), taxEnabled = true)
        assertAmount("6600", discounted.tax)
        assertAmount("66600", discounted.grandTotal)
    }

    @Test
    fun `discount never exceeds the subtotal`() {
        val result = cart.add(semen).copy(discount = dec("999999"))
        assertAmount("0", result.grandTotal)
        assertAmount("65000", result.toRequest().discount)
    }

    @Test
    fun `cash above the total gives change`() {
        val result = cart.add(semen).copy(cashTendered = dec("100000"))
        assertAmount("35000", result.change)
        assertAmount("100000", result.toRequest().amountPaid)
        assertTrue(result.canFinalize)
    }

    @Test
    fun `cash below the total blocks the sale`() {
        val result = cart.add(semen).copy(cashTendered = dec("50000"))
        assertTrue(result.isCashInsufficient)
        assertFalse(result.canFinalize)
    }

    @Test
    fun `leftover cash input is ignored for other payment methods`() {
        val result = cart.add(semen)
            .copy(cashTendered = dec("50000"), paymentMethod = PaymentMethod.Qris)
        assertTrue(result.canFinalize)
        assertNull(result.toRequest().amountPaid)
        assertEquals(2, result.toRequest().paymentMethod)
    }

    @Test
    fun `credit records the down payment and leaves the rest outstanding`() {
        val result = cart.add(semen).withCustomer(budi).withCredit(true).copy(downPayment = dec("15000"))
        assertAmount("50000", result.outstanding)
        assertAmount("15000", result.toRequest().amountPaid)
    }

    @Test
    fun `credit without a down payment sends zero, not full payment`() {
        val result = cart.add(semen).withCustomer(budi).withCredit(true)
        assertAmount("0", result.toRequest().amountPaid)
        assertAmount("65000", result.outstanding)
    }

    @Test
    fun `walk-in customers cannot use credit or delivery`() {
        assertFalse(cart.withCredit(true).isCredit)
        assertFalse(cart.withDelivery(true).isDeliveryRequired)

        val result = cart.withCustomer(budi).withCredit(true).withDelivery(true).withCustomer(null)
        assertFalse(result.isCredit)
        assertFalse(result.isDeliveryRequired)
    }

    @Test
    fun `an empty cart cannot be finalized`() = assertFalse(cart.canFinalize)

    @Test
    fun `a cart survives being saved and restored`() {
        val original = cart.add(cat, merah).withCustomer(budi).withCredit(true)
            .copy(downPayment = dec("10000.50"))
        assertEquals(original, MateriaJson.decodeFromString<Cart>(MateriaJson.encodeToString(original)))
    }

    @Test
    fun `a color barcode selects that color`() {
        assertEquals(CodeMatch(cat, merah), matchCode("899102", listOf(semen, cat)))
    }

    @Test
    fun `barcode and sku select the product`() {
        assertEquals(CodeMatch(semen, null), matchCode("899001", listOf(cat, semen)))
        assertEquals(CodeMatch(semen, null), matchCode("smn-50", listOf(cat, semen)))
    }

    @Test
    fun `a partial code matches nothing`() = assertNull(matchCode("8990", listOf(cat, semen)))
}
